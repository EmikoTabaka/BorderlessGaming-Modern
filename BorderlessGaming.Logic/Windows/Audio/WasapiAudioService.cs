// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using BorderlessGaming.Logic.Core;

namespace BorderlessGaming.Logic.Windows.Audio
{
    public sealed class WasapiAudioService : IDisposable
    {
        public sealed class ProcessSnapshot
        {
            public ProcessSnapshot(
                IReadOnlyDictionary<int, int> parentByPid,
                IReadOnlyDictionary<int, string> processNameByPid)
            {
                ParentByPid = parentByPid ?? new Dictionary<int, int>();
                ProcessNameByPid = processNameByPid ?? new Dictionary<int, string>();
            }

            public IReadOnlyDictionary<int, int> ParentByPid { get; }
            public IReadOnlyDictionary<int, string> ProcessNameByPid { get; }
        }

        private sealed class TrackedAudioTarget
        {
            public int Pid { get; set; }
            public string NormalizedProcessName { get; set; }
        }

        private sealed class MtaWorkItem
        {
            public Action Action { get; set; }
            public ManualResetEventSlim Done { get; } = new ManualResetEventSlim(false);
            public Exception Error { get; set; }
        }

        [ComVisible(true)]
        private sealed class EndpointNotificationClient : IMMNotificationClient
        {
            private readonly WeakReference<WasapiAudioService> _owner;

            public EndpointNotificationClient(WasapiAudioService owner)
            {
                _owner = new WeakReference<WasapiAudioService>(owner);
            }

            public int OnDeviceStateChanged(string deviceId, uint newState) => 0;

            public int OnDeviceAdded(string pwstrDeviceId) => 0;

            public int OnDeviceRemoved(string deviceId) => 0;

            public int OnDefaultDeviceChanged(EDataFlow flow, ERole role, string defaultDeviceId)
            {
                if (_owner.TryGetTarget(out var service))
                {
                    service.OnDefaultAudioEndpointChanged(flow, role, defaultDeviceId);
                }
                return 0;
            }

            public int OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) => 0;
        }

        [ComVisible(true)]
        private sealed class SessionNotificationClient : IAudioSessionNotification
        {
            private readonly WeakReference<WasapiAudioService> _owner;

            public SessionNotificationClient(WasapiAudioService owner)
            {
                _owner = new WeakReference<WasapiAudioService>(owner);
            }

            public int OnSessionCreated(IntPtr newSession)
            {
                if (_owner.TryGetTarget(out var service))
                {
                    ThreadPool.QueueUserWorkItem(_ => service.OnAudioSessionCreated());
                }
                return 0;
            }
        }

        private const uint TH32CS_SNAPPROCESS = 0x00000002;
        private static readonly IntPtr InvalidHandleValue = new IntPtr(-1);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct PROCESSENTRY32W
        {
            public uint dwSize;
            public uint cntUsage;
            public uint th32ProcessID;
            public IntPtr th32DefaultHeapID;
            public uint th32ModuleID;
            public uint cntThreads;
            public uint th32ParentProcessID;
            public int pcPriClassBase;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szExeFile;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool Process32FirstW(IntPtr hSnapshot, ref PROCESSENTRY32W lppe);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool Process32NextW(IntPtr hSnapshot, ref PROCESSENTRY32W lppe);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr hObject);

        private readonly WinEventHookService _hookService;
        private readonly Func<int, bool, bool> _sessionMuteOverride;
        private readonly Func<ProcessSnapshot> _snapshotProvider;
        private readonly EventHandler _processExitHandler;
        private readonly UnhandledExceptionEventHandler _unhandledExceptionHandler;
        private readonly ConcurrentDictionary<IntPtr, TrackedAudioTarget> _trackedWindows =
            new ConcurrentDictionary<IntPtr, TrackedAudioTarget>();
        private readonly ConcurrentDictionary<int, byte> _mutedPids = new ConcurrentDictionary<int, byte>();
        private readonly ConcurrentDictionary<int, int> _mutedSessionToTargetPid =
            new ConcurrentDictionary<int, int>();
        private readonly object _audioLock = new object();

        private BlockingCollection<MtaWorkItem> _mtaQueue;
        private Thread _mtaThread;
        private IMmDeviceEnumerator _deviceEnumerator;
        private EndpointNotificationClient _notificationClient;
        private SessionNotificationClient _sessionNotificationClient;
        private IMmDevice _activeRenderDevice;
        private IAudioSessionManager2 _activeSessionManager;
        private int _endpointRefreshCount;
        private volatile bool _disposed;

        public WasapiAudioService(
            WinEventHookService hookService = null,
            Func<int, bool, bool> sessionMuteOverride = null,
            Func<ProcessSnapshot> snapshotProvider = null)
        {
            _sessionMuteOverride = sessionMuteOverride;
            _snapshotProvider = snapshotProvider;
            _processExitHandler = (_, __) => UnmuteAllFailSafe();
            _unhandledExceptionHandler = (_, __) => UnmuteAllFailSafe();
            AppDomain.CurrentDomain.ProcessExit += _processExitHandler;
            AppDomain.CurrentDomain.UnhandledException += _unhandledExceptionHandler;

            _hookService = hookService;
            if (_hookService != null)
            {
                _hookService.ForegroundWindowChanged += OnForegroundWindowChanged;
                _hookService.WindowDestroyed += OnWindowDestroyed;
            }

            if (_sessionMuteOverride == null)
            {
                _mtaQueue = new BlockingCollection<MtaWorkItem>();
                _mtaThread = new Thread(RunMtaLoop)
                {
                    IsBackground = true,
                    Name = "BG_WasapiMtaWorker"
                };
                _mtaThread.SetApartmentState(ApartmentState.MTA);
                _mtaThread.Start();

                ExecuteAudioLocked(InitializeEndpointNotificationsLocked);
            }
        }

        public int MutedProcessCount
        {
            get
            {
                lock (_audioLock)
                {
                    return _mutedPids.Count;
                }
            }
        }

        public int MutedSessionCount
        {
            get
            {
                lock (_audioLock)
                {
                    return _mutedSessionToTargetPid.Count;
                }
            }
        }

        public int TrackedWindowCount => _trackedWindows.Count;
        public bool IsNotificationClientRegistered { get; private set; }
        public bool IsSessionNotificationRegistered { get; private set; }
        public int EndpointRefreshCount => Volatile.Read(ref _endpointRefreshCount);

        public bool IsProcessMuted(int pid)
        {
            if (pid <= 0)
            {
                return false;
            }

            lock (_audioLock)
            {
                return _mutedPids.ContainsKey(pid);
            }
        }

        private void RunMtaLoop()
        {
            try
            {
                foreach (MtaWorkItem item in _mtaQueue.GetConsumingEnumerable())
                {
                    try
                    {
                        item.Action();
                    }
                    catch (Exception ex)
                    {
                        item.Error = ex;
                    }
                    finally
                    {
                        try
                        {
                            item.Done.Set();
                        }
                        catch (ObjectDisposedException)
                        {
                            // Caller timed out on fail-safe teardown
                        }
                    }
                }
            }
            catch
            {
                // Exiting MTA worker loop on shutdown
            }
        }

        private void ExecuteOnComApartment(Action action, int waitTimeoutMs = Timeout.Infinite)
        {
            if (action == null)
            {
                return;
            }

            BlockingCollection<MtaWorkItem> queue = _mtaQueue;
            if (_sessionMuteOverride != null ||
                queue == null ||
                Thread.CurrentThread == _mtaThread ||
                Thread.CurrentThread.GetApartmentState() == ApartmentState.MTA)
            {
                action();
                return;
            }

            var item = new MtaWorkItem { Action = action };
            try
            {
                queue.Add(item);
            }
            catch (Exception ex) when (ex is ObjectDisposedException || ex is InvalidOperationException)
            {
                // Queue completed or disposed during Dispose; run directly as best-effort fallback
                item.Done.Dispose();
                action();
                return;
            }

            try
            {
                if (!item.Done.Wait(waitTimeoutMs))
                {
                    return;
                }
            }
            finally
            {
                item.Done.Dispose();
            }

            if (item.Error != null)
            {
                throw item.Error;
            }
        }

        private void ExecuteAudioLocked(Action action, bool ignoreDisposed = false)
        {
            if (!ignoreDisposed && _disposed)
            {
                return;
            }

            ExecuteOnComApartment(() =>
            {
                lock (_audioLock)
                {
                    if (!ignoreDisposed && _disposed)
                    {
                        return;
                    }

                    action();
                }
            });
        }

        private T ExecuteAudioLocked<T>(Func<T> func)
        {
            if (_disposed)
            {
                return default;
            }

            T result = default;
            ExecuteOnComApartment(() =>
            {
                lock (_audioLock)
                {
                    if (_disposed)
                    {
                        return;
                    }

                    result = func();
                }
            });
            return result;
        }

        public static string NormalizeExecutableName(string rawName)
        {
            if (string.IsNullOrWhiteSpace(rawName))
            {
                return string.Empty;
            }

            string trimmed = rawName.Trim();
            try
            {
                string fileNameOnly = Path.GetFileNameWithoutExtension(trimmed);
                if (!string.IsNullOrWhiteSpace(fileNameOnly))
                {
                    return fileNameOnly.Trim().ToLowerInvariant();
                }
            }
            catch
            {
                // Fallback below
            }

            if (trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                trimmed = trimmed.Substring(0, trimmed.Length - 4);
            }

            return trimmed.Trim().ToLowerInvariant();
        }

        public static ProcessSnapshot CaptureProcessSnapshot()
        {
            var parentByPid = new Dictionary<int, int>();
            var processNameByPid = new Dictionary<int, string>();

            IntPtr snapshotHandle = IntPtr.Zero;
            try
            {
                snapshotHandle = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
                if (snapshotHandle == IntPtr.Zero || snapshotHandle == InvalidHandleValue)
                {
                    return new ProcessSnapshot(parentByPid, processNameByPid);
                }

                var entry = new PROCESSENTRY32W
                {
                    dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32W>()
                };

                if (Process32FirstW(snapshotHandle, ref entry))
                {
                    do
                    {
                        int pid = unchecked((int)entry.th32ProcessID);
                        int parentPid = unchecked((int)entry.th32ParentProcessID);
                        if (pid > 0)
                        {
                            parentByPid[pid] = parentPid;
                            string normalized = NormalizeExecutableName(entry.szExeFile);
                            if (!string.IsNullOrEmpty(normalized))
                            {
                                processNameByPid[pid] = normalized;
                            }
                        }
                    }
                    while (Process32NextW(snapshotHandle, ref entry));
                }
            }
            catch
            {
                // Return partial/empty snapshot safely
            }
            finally
            {
                if (snapshotHandle != IntPtr.Zero && snapshotHandle != InvalidHandleValue)
                {
                    CloseHandle(snapshotHandle);
                }
            }

            return new ProcessSnapshot(parentByPid, processNameByPid);
        }

        public static bool DoesSessionMatchTarget(
            int sessionPid,
            int targetPid,
            string targetNormalizedProcessName,
            IReadOnlyDictionary<int, int> parentByPid,
            IReadOnlyDictionary<int, string> processNameByPid)
        {
            if (sessionPid <= 0 || targetPid <= 0)
            {
                return false;
            }

            if (sessionPid == targetPid)
            {
                return true;
            }

            if (parentByPid != null)
            {
                int current = sessionPid;
                var visited = new HashSet<int> { current };
                for (int depth = 0; depth < 32; depth++)
                {
                    if (!parentByPid.TryGetValue(current, out int parentPid) || parentPid <= 0)
                    {
                        break;
                    }

                    if (parentPid == targetPid)
                    {
                        return true;
                    }

                    if (!visited.Add(parentPid))
                    {
                        break;
                    }

                    current = parentPid;
                }
            }

            string normalizedTarget = NormalizeExecutableName(targetNormalizedProcessName);
            if (!string.IsNullOrEmpty(normalizedTarget) &&
                processNameByPid != null &&
                processNameByPid.TryGetValue(sessionPid, out string sessionExe))
            {
                return string.Equals(
                    NormalizeExecutableName(sessionExe),
                    normalizedTarget,
                    StringComparison.OrdinalIgnoreCase);
            }

            return false;
        }

        private ProcessSnapshot GetProcessSnapshot()
        {
            if (_snapshotProvider != null)
            {
                return _snapshotProvider() ?? new ProcessSnapshot(
                    new Dictionary<int, int>(),
                    new Dictionary<int, string>());
            }

            return CaptureProcessSnapshot();
        }

        private string ResolveTargetNormalizedProcessName(int pid, string processName)
        {
            string normalized = NormalizeExecutableName(processName);
            if (!string.IsNullOrEmpty(normalized) || pid <= 0)
            {
                return normalized;
            }

            if (_snapshotProvider != null)
            {
                var snap = GetProcessSnapshot();
                if (snap.ProcessNameByPid.TryGetValue(pid, out string fromSnap))
                {
                    return NormalizeExecutableName(fromSnap);
                }
                return string.Empty;
            }

            try
            {
                using (var proc = Process.GetProcessById(pid))
                {
                    return NormalizeExecutableName(proc.ProcessName);
                }
            }
            catch
            {
                return string.Empty;
            }
        }

        private void InitializeEndpointNotificationsLocked()
        {
            try
            {
                _deviceEnumerator = (IMmDeviceEnumerator)new MMDeviceEnumerator();
                _notificationClient = new EndpointNotificationClient(this);
                int hr = _deviceEnumerator.RegisterEndpointNotificationCallback(_notificationClient);
                IsNotificationClientRegistered = hr == 0;
                RefreshActiveEndpointLocked(unmuteOldEndpoint: false);
            }
            catch
            {
                IsNotificationClientRegistered = false;
            }
        }

        public void RegisterTarget(IntPtr hwnd, int pid, string processName = null)
        {
            if (_disposed || hwnd == IntPtr.Zero || pid <= 0)
            {
                return;
            }

            string normalizedName = ResolveTargetNormalizedProcessName(pid, processName);
            int fgPid = 0;
            ProcessSnapshot snapshot = null;
            if (_sessionMuteOverride == null)
            {
                IntPtr fgHwnd = Native.GetForegroundWindow();
                if (fgHwnd != IntPtr.Zero)
                {
                    Native.GetWindowThreadProcessId(fgHwnd, out uint rawFgPid);
                    fgPid = unchecked((int)rawFgPid);
                }
                snapshot = GetProcessSnapshot();
            }

            ExecuteAudioLocked(() =>
            {
                if (_disposed)
                {
                    return;
                }

                _trackedWindows[hwnd] = new TrackedAudioTarget
                {
                    Pid = pid,
                    NormalizedProcessName = normalizedName
                };

                if (_sessionMuteOverride == null)
                {
                    EvaluateFocusWithPidLocked(fgPid, snapshot);
                }
            });
        }

        public void UnregisterTarget(IntPtr hwnd)
        {
            if (_disposed || hwnd == IntPtr.Zero || !_trackedWindows.ContainsKey(hwnd))
            {
                return;
            }

            ProcessSnapshot snapshot = GetProcessSnapshot();
            ExecuteAudioLocked(() =>
            {
                if (_disposed)
                {
                    return;
                }

                if (_trackedWindows.TryRemove(hwnd, out TrackedAudioTarget removed))
                {
                    if (!_trackedWindows.Values.Any(t => t.Pid == removed.Pid))
                    {
                        UnmuteTargetLocked(removed.Pid, removed.NormalizedProcessName, snapshot);
                    }
                }
            });
        }

        public void UnregisterProcess(int pid)
        {
            if (_disposed || pid <= 0)
            {
                return;
            }

            ProcessSnapshot snapshot = GetProcessSnapshot();
            ExecuteAudioLocked(() =>
            {
                if (_disposed)
                {
                    return;
                }

                string removedName = null;
                foreach (var kvp in _trackedWindows.Where(x => x.Value.Pid == pid).ToList())
                {
                    if (_trackedWindows.TryRemove(kvp.Key, out var removed) && string.IsNullOrEmpty(removedName))
                    {
                        removedName = removed.NormalizedProcessName;
                    }
                }

                UnmuteTargetLocked(pid, removedName, snapshot);
            });
        }

        public void UnmuteAll()
        {
            UnmuteAllInternal(ignoreDisposed: false);
        }

        private void UnmuteAllFailSafe()
        {
            if (_disposed)
            {
                return;
            }

            if (_mutedPids.IsEmpty && _mutedSessionToTargetPid.IsEmpty)
            {
                return;
            }

            try
            {
                ProcessSnapshot snapshot = GetProcessSnapshot();
                ExecuteOnComApartment(() =>
                {
                    bool lockTaken = false;
                    try
                    {
                        Monitor.TryEnter(_audioLock, TimeSpan.FromMilliseconds(400), ref lockTaken);
                        if (lockTaken)
                        {
                            UnmuteAllLocked(ignoreDisposed: true, snapshot);
                        }
                    }
                    finally
                    {
                        if (lockTaken)
                        {
                            Monitor.Exit(_audioLock);
                        }
                    }
                }, waitTimeoutMs: 500);
            }
            catch
            {
                // Ignored during process teardown or crash handling
            }
        }

        private void UnmuteAllInternal(bool ignoreDisposed)
        {
            if (!ignoreDisposed && _disposed)
            {
                return;
            }

            ProcessSnapshot snapshot = GetProcessSnapshot();
            ExecuteAudioLocked(() => UnmuteAllLocked(ignoreDisposed, snapshot), ignoreDisposed);
        }

        private void UnmuteAllLocked(bool ignoreDisposed, ProcessSnapshot snapshot)
        {
            if (!ignoreDisposed && _disposed)
            {
                return;
            }

            Dictionary<int, string> targets = CollectMutedTargetsSnapshotLocked();
            List<int> extraSessionPids = _mutedSessionToTargetPid.Keys.ToList();

            if (_sessionMuteOverride != null)
            {
                var unmutedPids = new HashSet<int>();
                foreach (var kvp in targets)
                {
                    foreach (int candidate in CollectTestCandidatePids(kvp.Key, kvp.Value, snapshot, extraSessionPids))
                    {
                        if (unmutedPids.Add(candidate))
                        {
                            _sessionMuteOverride(candidate, false);
                        }
                    }
                }

                foreach (int sessionPid in extraSessionPids)
                {
                    if (sessionPid > 0 && unmutedPids.Add(sessionPid))
                    {
                        _sessionMuteOverride(sessionPid, false);
                    }
                }
            }
            else
            {
                if (_activeSessionManager == null)
                {
                    RefreshActiveEndpointLocked(unmuteOldEndpoint: false);
                }

                if (_activeSessionManager != null)
                {
                    UnmuteTrackedSessionsOnManagerLocked(
                        _activeSessionManager,
                        targets,
                        extraSessionPids,
                        snapshot,
                        allowEndpointRefreshRetry: true);
                }
            }

            _mutedSessionToTargetPid.Clear();
            _mutedPids.Clear();
        }

        private Dictionary<int, string> CollectMutedTargetsSnapshotLocked()
        {
            var targets = new Dictionary<int, string>();
            foreach (int pid in _mutedPids.Keys)
            {
                targets[pid] = string.Empty;
            }
            foreach (var target in _trackedWindows.Values)
            {
                if (target.Pid > 0 && targets.ContainsKey(target.Pid) && !string.IsNullOrEmpty(target.NormalizedProcessName))
                {
                    targets[target.Pid] = target.NormalizedProcessName;
                }
            }
            return targets;
        }

        private void UnmuteTrackedSessionsOnManagerLocked(
            IAudioSessionManager2 manager,
            Dictionary<int, string> targets,
            List<int> extraSessionPids,
            ProcessSnapshot snapshot,
            bool allowEndpointRefreshRetry)
        {
            if (manager == null)
            {
                return;
            }

            bool retried = false;
            foreach (var kvp in targets)
            {
                if (!TrySetMuteOnManager(
                    manager,
                    kvp.Key,
                    kvp.Value,
                    snapshot,
                    extraSessionPids,
                    mute: false,
                    out bool invalidated) && invalidated && allowEndpointRefreshRetry && !retried)
                {
                    retried = true;
                    if (RefreshActiveEndpointLocked(unmuteOldEndpoint: false) && _activeSessionManager != null)
                    {
                        manager = _activeSessionManager;
                        TrySetMuteOnManager(
                            manager,
                            kvp.Key,
                            kvp.Value,
                            snapshot,
                            extraSessionPids,
                            mute: false,
                            out _);
                    }
                }
            }

            if (extraSessionPids.Count > 0)
            {
                TryUnmuteExactSessionPidsOnManager(manager, extraSessionPids, out _);
            }
        }

        public void EvaluateFocus(IntPtr foregroundHwnd)
        {
            if (_disposed)
            {
                return;
            }

            uint fgPid = 0;
            if (foregroundHwnd != IntPtr.Zero)
            {
                Native.GetWindowThreadProcessId(foregroundHwnd, out fgPid);
            }

            EvaluateFocusWithPid(unchecked((int)fgPid));
        }

        public void EvaluateFocusWithPid(int foregroundPid)
        {
            if (_disposed || _trackedWindows.IsEmpty)
            {
                return;
            }

            ProcessSnapshot snapshot = GetProcessSnapshot();
            ExecuteAudioLocked(() =>
            {
                if (_disposed)
                {
                    return;
                }

                EvaluateFocusWithPidLocked(foregroundPid, snapshot);
            });
        }

        private void EvaluateFocusWithPidLocked(int foregroundPid, ProcessSnapshot snapshot)
        {
            List<TrackedAudioTarget> distinctTargets = GetDistinctTrackedTargets();
            if (distinctTargets.Count == 0)
            {
                return;
            }

            foreach (var target in distinctTargets)
            {
                if (target.Pid <= 0)
                {
                    continue;
                }

                bool isTargetFocused = foregroundPid > 0 &&
                    DoesSessionMatchTarget(
                        foregroundPid,
                        target.Pid,
                        target.NormalizedProcessName,
                        snapshot.ParentByPid,
                        snapshot.ProcessNameByPid);

                if (isTargetFocused)
                {
                    if (_mutedPids.ContainsKey(target.Pid))
                    {
                        UnmuteTargetLocked(target.Pid, target.NormalizedProcessName, snapshot);
                    }
                }
                else
                {
                    if (!_mutedPids.ContainsKey(target.Pid))
                    {
                        MuteTargetLocked(target.Pid, target.NormalizedProcessName, snapshot);
                    }
                }
            }
        }

        public void RefreshDefaultDeviceAndReapplyMute()
        {
            if (_disposed)
            {
                return;
            }

            int fgPid = 0;
            if (_sessionMuteOverride == null)
            {
                IntPtr foregroundHwnd = Native.GetForegroundWindow();
                if (foregroundHwnd != IntPtr.Zero)
                {
                    Native.GetWindowThreadProcessId(foregroundHwnd, out uint rawFgPid);
                    fgPid = unchecked((int)rawFgPid);
                }
            }

            ProcessSnapshot snapshot = GetProcessSnapshot();
            ExecuteAudioLocked(() =>
            {
                if (_disposed)
                {
                    return;
                }

                if (_sessionMuteOverride == null)
                {
                    RefreshActiveEndpointLocked(unmuteOldEndpoint: true);
                }

                Interlocked.Increment(ref _endpointRefreshCount);
                ReapplyCurrentMuteStateLocked(fgPid, snapshot);
            });
        }

        private void ReapplyCurrentMuteState()
        {
            if (_disposed || _trackedWindows.IsEmpty)
            {
                return;
            }

            int fgPid = 0;
            if (_sessionMuteOverride == null)
            {
                IntPtr foregroundHwnd = Native.GetForegroundWindow();
                if (foregroundHwnd != IntPtr.Zero)
                {
                    Native.GetWindowThreadProcessId(foregroundHwnd, out uint rawFgPid);
                    fgPid = unchecked((int)rawFgPid);
                }
            }

            ProcessSnapshot snapshot = GetProcessSnapshot();
            ExecuteAudioLocked(() =>
            {
                if (_disposed)
                {
                    return;
                }

                ReapplyCurrentMuteStateLocked(fgPid, snapshot);
            });
        }

        private void ReapplyCurrentMuteStateLocked(int fgPid, ProcessSnapshot snapshot)
        {
            List<TrackedAudioTarget> distinctTargets = GetDistinctTrackedTargets();
            if (distinctTargets.Count == 0)
            {
                return;
            }

            foreach (var target in distinctTargets)
            {
                if (target.Pid <= 0)
                {
                    continue;
                }

                bool isFocused = fgPid > 0 &&
                    DoesSessionMatchTarget(
                        fgPid,
                        target.Pid,
                        target.NormalizedProcessName,
                        snapshot.ParentByPid,
                        snapshot.ProcessNameByPid);

                bool shouldMute = !isFocused;
                if (SetTargetMuteLocked(target.Pid, target.NormalizedProcessName, snapshot, shouldMute))
                {
                    if (shouldMute)
                    {
                        _mutedPids[target.Pid] = 1;
                    }
                    else
                    {
                        _mutedPids.TryRemove(target.Pid, out _);
                    }
                }
                else if (!shouldMute)
                {
                    _mutedPids.TryRemove(target.Pid, out _);
                }
            }
        }

        public void MuteProcess(int pid)
        {
            if (_disposed || pid <= 0)
            {
                return;
            }

            ProcessSnapshot snapshot = GetProcessSnapshot();
            ExecuteAudioLocked(() =>
            {
                if (_disposed)
                {
                    return;
                }
                MuteTargetLocked(pid, FindTrackedNameForPid(pid), snapshot);
            });
        }

        public void UnmuteProcess(int pid)
        {
            if (_disposed || pid <= 0)
            {
                return;
            }

            ProcessSnapshot snapshot = GetProcessSnapshot();
            ExecuteAudioLocked(() =>
            {
                if (_disposed)
                {
                    return;
                }
                UnmuteTargetLocked(pid, FindTrackedNameForPid(pid), snapshot);
            });
        }

        public bool SetProcessMute(int pid, bool mute)
        {
            if (_disposed || pid <= 0)
            {
                return false;
            }

            ProcessSnapshot snapshot = GetProcessSnapshot();
            return ExecuteAudioLocked(() =>
            {
                if (_disposed)
                {
                    return false;
                }
                return SetTargetMuteLocked(pid, FindTrackedNameForPid(pid), snapshot, mute);
            });
        }

        private void MuteTargetLocked(int pid, string normalizedProcessName, ProcessSnapshot snapshot)
        {
            if (pid <= 0)
            {
                return;
            }

            if (SetTargetMuteLocked(pid, normalizedProcessName, snapshot, mute: true))
            {
                _mutedPids[pid] = 1;
            }
        }

        private void UnmuteTargetLocked(int pid, string normalizedProcessName, ProcessSnapshot snapshot)
        {
            if (pid <= 0)
            {
                return;
            }

            SetTargetMuteLocked(pid, normalizedProcessName, snapshot, mute: false);
            _mutedPids.TryRemove(pid, out _);
        }

        private bool SetTargetMuteLocked(int pid, string normalizedProcessName, ProcessSnapshot snapshot, bool mute)
        {
            if (pid <= 0)
            {
                return false;
            }

            string effectiveName = !string.IsNullOrEmpty(normalizedProcessName)
                ? normalizedProcessName
                : ResolveTargetNormalizedProcessName(pid, null);

            List<int> knownSessionsForTarget = _mutedSessionToTargetPid
                .Where(kv => kv.Value == pid)
                .Select(kv => kv.Key)
                .ToList();

            if (_sessionMuteOverride != null)
            {
                bool touched = false;
                var candidates = CollectTestCandidatePids(pid, effectiveName, snapshot, knownSessionsForTarget);
                foreach (int candidatePid in candidates)
                {
                    if (_sessionMuteOverride(candidatePid, mute))
                    {
                        touched = true;
                        if (mute)
                        {
                            _mutedSessionToTargetPid[candidatePid] = pid;
                        }
                        else
                        {
                            _mutedSessionToTargetPid.TryRemove(candidatePid, out _);
                        }
                    }
                }

                if (!mute)
                {
                    foreach (int knownSessionPid in knownSessionsForTarget)
                    {
                        _mutedSessionToTargetPid.TryRemove(knownSessionPid, out _);
                    }
                }

                return touched;
            }

            if (_activeSessionManager == null && !RefreshActiveEndpointLocked(unmuteOldEndpoint: false))
            {
                return false;
            }

            if (TrySetMuteOnManager(
                _activeSessionManager,
                pid,
                effectiveName,
                snapshot,
                knownSessionsForTarget,
                mute,
                out bool invalidated))
            {
                return true;
            }

            if (invalidated && RefreshActiveEndpointLocked(unmuteOldEndpoint: false))
            {
                return TrySetMuteOnManager(
                    _activeSessionManager,
                    pid,
                    effectiveName,
                    snapshot,
                    knownSessionsForTarget,
                    mute,
                    out _);
            }

            return false;
        }

        private static List<int> CollectTestCandidatePids(
            int targetPid,
            string targetNormalizedName,
            ProcessSnapshot snapshot,
            IReadOnlyCollection<int> knownSessionsForTarget)
        {
            var unique = new HashSet<int>();
            var matches = new List<int>();

            void EvaluateCandidate(int candidatePid, bool forceIncludeOnUnmute)
            {
                if (candidatePid <= 0 || !unique.Add(candidatePid))
                {
                    return;
                }

                if (forceIncludeOnUnmute ||
                    DoesSessionMatchTarget(
                        candidatePid,
                        targetPid,
                        targetNormalizedName,
                        snapshot.ParentByPid,
                        snapshot.ProcessNameByPid))
                {
                    matches.Add(candidatePid);
                }
            }

            EvaluateCandidate(targetPid, false);
            if (snapshot?.ParentByPid != null)
            {
                foreach (int pid in snapshot.ParentByPid.Keys)
                {
                    EvaluateCandidate(pid, false);
                }
            }
            if (snapshot?.ProcessNameByPid != null)
            {
                foreach (int pid in snapshot.ProcessNameByPid.Keys)
                {
                    EvaluateCandidate(pid, false);
                }
            }
            if (knownSessionsForTarget != null)
            {
                foreach (int pid in knownSessionsForTarget)
                {
                    EvaluateCandidate(pid, true);
                }
            }

            return matches;
        }

        private List<TrackedAudioTarget> GetDistinctTrackedTargets()
        {
            var map = new Dictionary<int, TrackedAudioTarget>();
            foreach (var entry in _trackedWindows.Values)
            {
                if (entry == null || entry.Pid <= 0)
                {
                    continue;
                }

                if (!map.TryGetValue(entry.Pid, out var existing) ||
                    (string.IsNullOrEmpty(existing.NormalizedProcessName) &&
                     !string.IsNullOrEmpty(entry.NormalizedProcessName)))
                {
                    map[entry.Pid] = entry;
                }
            }
            return map.Values.ToList();
        }

        private string FindTrackedNameForPid(int pid)
        {
            foreach (var target in _trackedWindows.Values)
            {
                if (target != null && target.Pid == pid && !string.IsNullOrEmpty(target.NormalizedProcessName))
                {
                    return target.NormalizedProcessName;
                }
            }
            return string.Empty;
        }

        private static void EnumerateSessionVolumes(
            IAudioSessionManager2 sessionManager,
            Action<int, ISimpleAudioVolume> visitor,
            out bool invalidated)
        {
            invalidated = false;
            if (sessionManager == null || visitor == null)
            {
                return;
            }

            IAudioSessionEnumerator sessionEnumerator = null;
            try
            {
                int hr = sessionManager.GetSessionEnumerator(out sessionEnumerator);
                if (hr != 0 || sessionEnumerator == null)
                {
                    invalidated = true;
                    return;
                }

                if (sessionEnumerator.GetCount(out int count) != 0 || count <= 0)
                {
                    return;
                }

                for (int i = 0; i < count; i++)
                {
                    IAudioSessionControl rawSession = null;
                    try
                    {
                        if (sessionEnumerator.GetSession(i, out rawSession) != 0 || rawSession == null)
                        {
                            continue;
                        }

                        var sessionControl = rawSession as IAudioSessionControl2;
                        if (sessionControl == null)
                        {
                            continue;
                        }

                        if (sessionControl.GetProcessId(out int sessionPid) == 0 && sessionPid > 0)
                        {
                            var simpleVolume = rawSession as ISimpleAudioVolume;
                            if (simpleVolume != null)
                            {
                                visitor(sessionPid, simpleVolume);
                            }
                        }
                    }
                    catch
                    {
                        // Ignore QI / per-session errors so remaining sessions still process
                    }
                    finally
                    {
                        if (rawSession != null && Marshal.IsComObject(rawSession))
                        {
                            Marshal.ReleaseComObject(rawSession);
                        }
                    }
                }
            }
            catch
            {
                invalidated = true;
            }
            finally
            {
                if (sessionEnumerator != null && Marshal.IsComObject(sessionEnumerator))
                {
                    Marshal.ReleaseComObject(sessionEnumerator);
                }
            }
        }

        private bool TrySetMuteOnManager(
            IAudioSessionManager2 sessionManager,
            int targetPid,
            string targetNormalizedName,
            ProcessSnapshot snapshot,
            IReadOnlyCollection<int> knownSessionsForTarget,
            bool mute,
            out bool invalidated)
        {
            invalidated = false;
            if (sessionManager == null)
            {
                return false;
            }

            HashSet<int> knownSet = knownSessionsForTarget != null
                ? new HashSet<int>(knownSessionsForTarget)
                : new HashSet<int>();

            bool touchedAny = false;
            var seenSessionPids = new HashSet<int>();

            EnumerateSessionVolumes(sessionManager, (sessionPid, simpleVolume) =>
            {
                seenSessionPids.Add(sessionPid);

                bool isMatch = DoesSessionMatchTarget(
                    sessionPid,
                    targetPid,
                    targetNormalizedName,
                    snapshot.ParentByPid,
                    snapshot.ProcessNameByPid) ||
                    (!mute && knownSet.Contains(sessionPid));

                if (isMatch)
                {
                    Guid empty = Guid.Empty;
                    if (simpleVolume.SetMute(mute, ref empty) == 0)
                    {
                        touchedAny = true;
                        if (mute)
                        {
                            _mutedSessionToTargetPid[sessionPid] = targetPid;
                        }
                        else
                        {
                            _mutedSessionToTargetPid.TryRemove(sessionPid, out _);
                        }
                    }
                }
            }, out invalidated);

            if (!invalidated && !mute && knownSet.Count > 0)
            {
                foreach (int knownPid in knownSet)
                {
                    if (!seenSessionPids.Contains(knownPid))
                    {
                        _mutedSessionToTargetPid.TryRemove(knownPid, out _);
                    }
                }
            }

            return !invalidated && touchedAny;
        }

        private static bool TryUnmuteExactSessionPidsOnManager(
            IAudioSessionManager2 sessionManager,
            IReadOnlyCollection<int> sessionPids,
            out bool invalidated)
        {
            invalidated = false;
            if (sessionManager == null || sessionPids == null || sessionPids.Count == 0)
            {
                return false;
            }

            var targetSet = new HashSet<int>(sessionPids);
            bool touchedAny = false;

            EnumerateSessionVolumes(sessionManager, (sessionPid, simpleVolume) =>
            {
                if (targetSet.Contains(sessionPid))
                {
                    Guid empty = Guid.Empty;
                    if (simpleVolume.SetMute(false, ref empty) == 0)
                    {
                        touchedAny = true;
                    }
                }
            }, out invalidated);

            return !invalidated && touchedAny;
        }

        private bool RefreshActiveEndpointLocked(bool unmuteOldEndpoint = true)
        {
            if (unmuteOldEndpoint &&
                _activeSessionManager != null &&
                (_mutedPids.Count > 0 || _mutedSessionToTargetPid.Count > 0))
            {
                try
                {
                    Dictionary<int, string> targets = CollectMutedTargetsSnapshotLocked();
                    List<int> extraSessionPids = _mutedSessionToTargetPid.Keys.ToList();
                    ProcessSnapshot snapshot = GetProcessSnapshot();
                    UnmuteTrackedSessionsOnManagerLocked(
                        _activeSessionManager,
                        targets,
                        extraSessionPids,
                        snapshot,
                        allowEndpointRefreshRetry: false);
                }
                catch
                {
                    // Best-effort unmute on old endpoint before switching
                }

                _mutedSessionToTargetPid.Clear();
                _mutedPids.Clear();
            }

            ReleaseActiveEndpointLocked();

            try
            {
                if (_deviceEnumerator == null)
                {
                    _deviceEnumerator = (IMmDeviceEnumerator)new MMDeviceEnumerator();
                }

                int hr = _deviceEnumerator.GetDefaultAudioEndpoint(EDataFlow.ERender, ERole.EMultimedia, out _activeRenderDevice);
                if (hr != 0 || _activeRenderDevice == null)
                {
                    hr = _deviceEnumerator.GetDefaultAudioEndpoint(EDataFlow.ERender, ERole.EConsole, out _activeRenderDevice);
                }

                if (hr != 0 || _activeRenderDevice == null)
                {
                    return false;
                }

                Guid iidSessionManager2 = typeof(IAudioSessionManager2).GUID;
                hr = _activeRenderDevice.Activate(ref iidSessionManager2, 0, IntPtr.Zero, out object mgrObj);
                if (hr != 0 || mgrObj == null)
                {
                    ReleaseActiveEndpointLocked();
                    return false;
                }

                _activeSessionManager = (IAudioSessionManager2)mgrObj;

                try
                {
                    _sessionNotificationClient = new SessionNotificationClient(this);
                    int sessionHr = _activeSessionManager.RegisterSessionNotification(_sessionNotificationClient);
                    IsSessionNotificationRegistered = sessionHr == 0;
                    if (IsSessionNotificationRegistered &&
                        _activeSessionManager.GetSessionEnumerator(out IAudioSessionEnumerator primeEnum) == 0 &&
                        primeEnum != null)
                    {
                        if (Marshal.IsComObject(primeEnum))
                        {
                            Marshal.ReleaseComObject(primeEnum);
                        }
                    }
                }
                catch
                {
                    IsSessionNotificationRegistered = false;
                }

                return true;
            }
            catch
            {
                ReleaseActiveEndpointLocked();
                return false;
            }
        }

        private void ReleaseActiveEndpointLocked()
        {
            if (_activeSessionManager != null)
            {
                if (_sessionNotificationClient != null && IsSessionNotificationRegistered)
                {
                    try
                    {
                        _activeSessionManager.UnregisterSessionNotification(_sessionNotificationClient);
                    }
                    catch
                    {
                        // Ignored
                    }
                }
                IsSessionNotificationRegistered = false;
                _sessionNotificationClient = null;

                if (Marshal.IsComObject(_activeSessionManager))
                {
                    Marshal.ReleaseComObject(_activeSessionManager);
                }
                _activeSessionManager = null;
            }

            if (_activeRenderDevice != null)
            {
                if (Marshal.IsComObject(_activeRenderDevice))
                {
                    Marshal.ReleaseComObject(_activeRenderDevice);
                }
                _activeRenderDevice = null;
            }
        }

        private void ReleaseDeviceEnumeratorLocked()
        {
            if (_deviceEnumerator != null && _notificationClient != null && IsNotificationClientRegistered)
            {
                try
                {
                    _deviceEnumerator.UnregisterEndpointNotificationCallback(_notificationClient);
                }
                catch
                {
                    // Ignored
                }
            }
            IsNotificationClientRegistered = false;
            _notificationClient = null;

            if (_deviceEnumerator != null)
            {
                if (Marshal.IsComObject(_deviceEnumerator))
                {
                    Marshal.ReleaseComObject(_deviceEnumerator);
                }
                _deviceEnumerator = null;
            }
        }

        private void OnDefaultAudioEndpointChanged(EDataFlow flow, ERole role, string defaultDeviceId)
        {
            if (_disposed || flow != EDataFlow.ERender)
            {
                return;
            }

            if (role != ERole.EMultimedia && role != ERole.EConsole)
            {
                return;
            }

            ThreadPool.QueueUserWorkItem(_ => RefreshDefaultDeviceAndReapplyMute());
        }

        private void OnAudioSessionCreated()
        {
            if (_disposed || _trackedWindows.IsEmpty)
            {
                return;
            }

            ReapplyCurrentMuteState();
        }

        private void OnForegroundWindowChanged(IntPtr foregroundHwnd)
        {
            EvaluateFocus(foregroundHwnd);
        }

        private void OnWindowDestroyed(IntPtr hwnd)
        {
            UnregisterTarget(hwnd);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;

            AppDomain.CurrentDomain.ProcessExit -= _processExitHandler;
            AppDomain.CurrentDomain.UnhandledException -= _unhandledExceptionHandler;

            if (_hookService != null)
            {
                _hookService.ForegroundWindowChanged -= OnForegroundWindowChanged;
                _hookService.WindowDestroyed -= OnWindowDestroyed;
            }

            try
            {
                ExecuteAudioLocked(() =>
                {
                    UnmuteAllLocked(ignoreDisposed: true, GetProcessSnapshot());
                    _trackedWindows.Clear();
                    ReleaseActiveEndpointLocked();
                    ReleaseDeviceEnumeratorLocked();
                }, ignoreDisposed: true);
            }
            catch
            {
                // Ignored during teardown
            }

            if (_mtaQueue != null)
            {
                try
                {
                    _mtaQueue.CompleteAdding();
                }
                catch
                {
                    // Ignored
                }
            }

            if (_mtaThread != null && Thread.CurrentThread != _mtaThread)
            {
                try
                {
                    _mtaThread.Join(TimeSpan.FromSeconds(1));
                }
                catch
                {
                    // Ignored
                }
            }

            _mtaQueue?.Dispose();
            _mtaQueue = null;
            _mtaThread = null;
        }
    }
}
