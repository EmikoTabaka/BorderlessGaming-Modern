// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using BorderlessGaming.Logic.Core;

namespace BorderlessGaming.Logic.Windows
{
    public sealed class DisplaySleepService : IDisplaySleepService
    {
        private const uint POWER_REQUEST_CONTEXT_VERSION = 0;
        private const uint POWER_REQUEST_CONTEXT_SIMPLE_STRING = 0x1;

        private enum PowerRequestType
        {
            PowerRequestDisplayRequired = 0,
            PowerRequestSystemRequired = 1,
            PowerRequestAwayModeRequired = 2,
            PowerRequestExecutionRequired = 3
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct REASON_CONTEXT
        {
            public uint Version;
            public uint Flags;
            [MarshalAs(UnmanagedType.LPWStr)]
            public string SimpleReasonString;
        }

        private sealed class FallbackWorkItem
        {
            public ExecutionState Flags { get; set; }
            public ManualResetEventSlim Done { get; } = new ManualResetEventSlim(false);
        }

        private static readonly IntPtr InvalidHandleValue = new IntPtr(-1);
        private static int _failSafeRegistered;

        private readonly WinEventHookService _hookService;
        private readonly Action<ExecutionState> _setExecutionState;
        private readonly bool _usePowerRequests;
        private readonly Func<IntPtr> _getForegroundWindow;
        private readonly ConcurrentDictionary<IntPtr, byte> _targets = new ConcurrentDictionary<IntPtr, byte>();
        private readonly object _stateLock = new object();

        private BlockingCollection<FallbackWorkItem> _fallbackQueue;
        private Thread _fallbackThread;
        private IntPtr _powerRequestHandle = IntPtr.Zero;
        private bool _displayRequestActive;
        private bool _systemRequestActive;
        private bool _usedThreadExecutionFallback;
        private volatile bool _isPreventingSleep;
        private volatile bool _isPaused;
        private volatile bool _disposed;

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern ExecutionState SetThreadExecutionState(ExecutionState esFlags);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr PowerCreateRequest(ref REASON_CONTEXT Context);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PowerSetRequest(IntPtr PowerRequest, PowerRequestType RequestType);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PowerClearRequest(IntPtr PowerRequest, PowerRequestType RequestType);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr hObject);

        public DisplaySleepService(
            WinEventHookService hookService = null,
            Action<ExecutionState> setExecutionStateOverride = null,
            Func<IntPtr> getForegroundWindowOverride = null)
        {
            RegisterProcessFailSafe();
            _hookService = hookService;
            _usePowerRequests = setExecutionStateOverride == null;
            _setExecutionState = setExecutionStateOverride ?? DefaultSetExecutionState;
            _getForegroundWindow = getForegroundWindowOverride ?? Native.GetForegroundWindow;

            if (_hookService != null)
            {
                _hookService.ForegroundWindowChanged += OnForegroundWindowChanged;
                _hookService.WindowDestroyed += OnWindowDestroyed;
            }
        }

        public bool IsPreventingSleep => _isPreventingSleep;

        public bool IsPaused
        {
            get => _isPaused;
            set
            {
                if (_isPaused == value)
                {
                    return;
                }
                _isPaused = value;
                if (value)
                {
                    ResetExecutionState();
                }
                else if (!_disposed)
                {
                    ReevaluateFocus(SafeGetForegroundWindow());
                }
            }
        }

        public static void RegisterProcessFailSafe()
        {
            if (Interlocked.Exchange(ref _failSafeRegistered, 1) != 0)
            {
                return;
            }

            AppDomain.CurrentDomain.ProcessExit += (_, __) => ForceResetGlobalExecutionState();
            AppDomain.CurrentDomain.UnhandledException += (_, __) => ForceResetGlobalExecutionState();
            Application.ThreadException += (_, __) => ForceResetGlobalExecutionState();
        }

        public static void ForceResetGlobalExecutionState()
        {
            try
            {
                SetThreadExecutionState(ExecutionState.ES_CONTINUOUS);
            }
            catch
            {
                // Ignored during process teardown
            }
        }

        public void RegisterTarget(IntPtr hwnd)
        {
            if (_disposed || hwnd == IntPtr.Zero)
            {
                return;
            }

            _targets[hwnd] = 1;
            ReevaluateFocus(SafeGetForegroundWindow());
        }

        public void UnregisterTarget(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero)
            {
                return;
            }

            _targets.TryRemove(hwnd, out _);
            ReevaluateFocus(SafeGetForegroundWindow());
        }

        public void UnregisterAllTargets()
        {
            _targets.Clear();
            ResetExecutionState();
        }

        public void ReevaluateFocus(IntPtr foregroundHwnd)
        {
            lock (_stateLock)
            {
                if (_disposed || _isPaused)
                {
                    SetContinuousLocked();
                    return;
                }

                bool shouldPrevent = foregroundHwnd != IntPtr.Zero && _targets.ContainsKey(foregroundHwnd);
                if (shouldPrevent)
                {
                    ApplyKeepAwakeLocked();
                }
                else if (_isPreventingSleep)
                {
                    SetContinuousLocked();
                }
            }
        }

        public void ResetExecutionState()
        {
            lock (_stateLock)
            {
                SetContinuousLocked();
            }
        }

        private void ApplyKeepAwakeLocked()
        {
            if (_isPreventingSleep)
            {
                return;
            }

            try
            {
                if (_usePowerRequests && TryApplyPowerRequestsLocked())
                {
                    _isPreventingSleep = true;
                    return;
                }

                ExecutionState flags = ExecutionState.ES_CONTINUOUS |
                                     ExecutionState.ES_DISPLAY_REQUIRED |
                                     ExecutionState.ES_SYSTEM_REQUIRED;

                if (_usePowerRequests)
                {
                    InvokeThreadExecutionFallbackLocked(flags);
                    _usedThreadExecutionFallback = true;
                }
                else
                {
                    _setExecutionState(flags);
                }

                _isPreventingSleep = true;
            }
            catch
            {
                // Ignored
            }
        }

        private void SetContinuousLocked()
        {
            if (!_isPreventingSleep)
            {
                return;
            }

            try
            {
                if (_usePowerRequests)
                {
                    ClearPowerRequestsLocked();
                }

                if (!_usePowerRequests)
                {
                    _setExecutionState(ExecutionState.ES_CONTINUOUS);
                }
                else if (_usedThreadExecutionFallback)
                {
                    InvokeThreadExecutionFallbackLocked(ExecutionState.ES_CONTINUOUS);
                    _usedThreadExecutionFallback = false;
                }
            }
            catch
            {
                // Ignored
            }
            finally
            {
                _isPreventingSleep = false;
            }
        }

        private void InvokeThreadExecutionFallbackLocked(ExecutionState flags)
        {
            if (_fallbackThread == null || !_fallbackThread.IsAlive || _fallbackQueue == null || _fallbackQueue.IsAddingCompleted)
            {
                _fallbackQueue?.Dispose();
                _fallbackQueue = new BlockingCollection<FallbackWorkItem>();
                _fallbackThread = new Thread(RunFallbackThread)
                {
                    IsBackground = true,
                    Name = "BG_ExecutionStateWorker"
                };
                _fallbackThread.Start(_fallbackQueue);
            }

            if (Thread.CurrentThread == _fallbackThread)
            {
                _setExecutionState(flags);
                return;
            }

            var item = new FallbackWorkItem { Flags = flags };
            try
            {
                _fallbackQueue.Add(item);
                item.Done.Wait(TimeSpan.FromSeconds(1));
            }
            catch
            {
                // Ignored during teardown
            }
            finally
            {
                item.Done.Dispose();
            }
        }

        private void RunFallbackThread(object state)
        {
            var queue = (BlockingCollection<FallbackWorkItem>)state;
            try
            {
                foreach (FallbackWorkItem item in queue.GetConsumingEnumerable())
                {
                    try
                    {
                        _setExecutionState(item.Flags);
                    }
                    catch
                    {
                        // Ignored
                    }
                    finally
                    {
                        try
                        {
                            item.Done.Set();
                        }
                        catch (ObjectDisposedException)
                        {
                            // Caller timed out
                        }
                    }
                }
            }
            catch
            {
                // Exiting fallback worker
            }
            finally
            {
                try
                {
                    _setExecutionState(ExecutionState.ES_CONTINUOUS);
                }
                catch
                {
                    // Ignored
                }
            }
        }

        private bool TryApplyPowerRequestsLocked()
        {
            try
            {
                if (!IsValidPowerHandle(_powerRequestHandle))
                {
                    var context = new REASON_CONTEXT
                    {
                        Version = POWER_REQUEST_CONTEXT_VERSION,
                        Flags = POWER_REQUEST_CONTEXT_SIMPLE_STRING,
                        SimpleReasonString = "Borderless Gaming Modern active game profile"
                    };
                    IntPtr handle = PowerCreateRequest(ref context);
                    if (!IsValidPowerHandle(handle))
                    {
                        return false;
                    }
                    _powerRequestHandle = handle;
                }

                _displayRequestActive = PowerSetRequest(_powerRequestHandle, PowerRequestType.PowerRequestDisplayRequired);
                _systemRequestActive = PowerSetRequest(_powerRequestHandle, PowerRequestType.PowerRequestSystemRequired);
                return _displayRequestActive || _systemRequestActive;
            }
            catch
            {
                return false;
            }
        }

        private void ClearPowerRequestsLocked()
        {
            if (!IsValidPowerHandle(_powerRequestHandle))
            {
                _displayRequestActive = false;
                _systemRequestActive = false;
                return;
            }

            try
            {
                if (_displayRequestActive)
                {
                    PowerClearRequest(_powerRequestHandle, PowerRequestType.PowerRequestDisplayRequired);
                    _displayRequestActive = false;
                }

                if (_systemRequestActive)
                {
                    PowerClearRequest(_powerRequestHandle, PowerRequestType.PowerRequestSystemRequired);
                    _systemRequestActive = false;
                }
            }
            catch
            {
                // Ignored
            }
        }

        private static bool IsValidPowerHandle(IntPtr handle)
        {
            return handle != IntPtr.Zero && handle != InvalidHandleValue;
        }

        private IntPtr SafeGetForegroundWindow()
        {
            try
            {
                return _getForegroundWindow != null ? _getForegroundWindow() : IntPtr.Zero;
            }
            catch
            {
                return IntPtr.Zero;
            }
        }

        private void OnForegroundWindowChanged(IntPtr foregroundHwnd)
        {
            ReevaluateFocus(foregroundHwnd);
        }

        private void OnWindowDestroyed(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero)
            {
                return;
            }

            if (_targets.TryRemove(hwnd, out _))
            {
                ReevaluateFocus(SafeGetForegroundWindow());
            }
        }

        private static void DefaultSetExecutionState(ExecutionState flags)
        {
            SetThreadExecutionState(flags);
        }

        public void Dispose()
        {
            lock (_stateLock)
            {
                if (_disposed)
                {
                    return;
                }
                _disposed = true;
            }

            if (_hookService != null)
            {
                _hookService.ForegroundWindowChanged -= OnForegroundWindowChanged;
                _hookService.WindowDestroyed -= OnWindowDestroyed;
            }

            _targets.Clear();
            BlockingCollection<FallbackWorkItem> queueToClose;
            Thread threadToJoin;

            lock (_stateLock)
            {
                SetContinuousLocked();
                if (IsValidPowerHandle(_powerRequestHandle))
                {
                    try
                    {
                        CloseHandle(_powerRequestHandle);
                    }
                    catch
                    {
                        // Ignored
                    }
                    _powerRequestHandle = IntPtr.Zero;
                }

                queueToClose = _fallbackQueue;
                threadToJoin = _fallbackThread;
                _fallbackQueue = null;
                _fallbackThread = null;
            }

            if (queueToClose != null)
            {
                try
                {
                    queueToClose.CompleteAdding();
                }
                catch
                {
                    // Ignored
                }
            }

            if (threadToJoin != null && Thread.CurrentThread != threadToJoin)
            {
                try
                {
                    threadToJoin.Join(TimeSpan.FromSeconds(1));
                }
                catch
                {
                    // Ignored
                }
            }

            queueToClose?.Dispose();
        }
    }
}
