// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace BorderlessGaming.Logic.System
{
    public sealed class SingleInstanceService : IDisposable
    {
        public const string DefaultMutexName = @"Local\BorderlessGaming_Modern_SingleInstance_v1";
        public const string DefaultActivateMessageName = "BorderlessGaming_Modern_ShowMainWindow_v1";

        private static readonly IntPtr HwndBroadcast = new IntPtr(0xFFFF);
        private const uint MsgfltAllow = 1;
        private const uint MsgfltAdd = 1;

        [StructLayout(LayoutKind.Sequential)]
        private struct ChangeFilterStruct
        {
            public uint CbSize;
            public uint ExtStatus;
        }

        private readonly string _mutexName;
        private readonly string _activateMessageName;
        private readonly object _sync = new object();

        private Mutex _mutex;
        private bool _disposed;

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint RegisterWindowMessageW(string lpString);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ChangeWindowMessageFilterEx(
            IntPtr hWnd,
            uint msg,
            uint action,
            ref ChangeFilterStruct pChangeFilterStruct);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ChangeWindowMessageFilter(uint message, uint dwFlag);

        public SingleInstanceService(
            string mutexName = DefaultMutexName,
            string activateMessageName = DefaultActivateMessageName)
        {
            _mutexName = string.IsNullOrWhiteSpace(mutexName) ? DefaultMutexName : mutexName;
            _activateMessageName = string.IsNullOrWhiteSpace(activateMessageName)
                ? DefaultActivateMessageName
                : activateMessageName;

            try
            {
                ActivateMessageId = RegisterWindowMessageW(_activateMessageName);
            }
            catch
            {
                ActivateMessageId = 0;
            }
        }

        public uint ActivateMessageId { get; }

        public bool IsPrimaryInstance { get; private set; }

        public bool TryAcquire(TimeSpan waitTimeout)
        {
            lock (_sync)
            {
                if (_disposed)
                {
                    return false;
                }

                if (IsPrimaryInstance && _mutex != null)
                {
                    return true;
                }

                Mutex candidate;
                try
                {
                    candidate = new Mutex(initiallyOwned: false, name: _mutexName);
                }
                catch (UnauthorizedAccessException)
                {
                    // An elevated instance in the same session holds the mutex with restricted ACL.
                    return false;
                }

                bool acquired = false;
                try
                {
                    try
                    {
                        acquired = candidate.WaitOne(waitTimeout, exitContext: false);
                    }
                    catch (AbandonedMutexException)
                    {
                        // Previous instance exited unexpectedly without releasing; this instance owns it now.
                        acquired = true;
                    }

                    if (!acquired)
                    {
                        candidate.Dispose();
                        return false;
                    }

                    _mutex = candidate;
                    IsPrimaryInstance = true;
                    return true;
                }
                catch
                {
                    candidate.Dispose();
                    throw;
                }
            }
        }

        public bool AllowActivationMessageForWindow(IntPtr hWnd)
        {
            if (hWnd == IntPtr.Zero || ActivateMessageId == 0)
            {
                return false;
            }

            try
            {
                var filter = new ChangeFilterStruct
                {
                    CbSize = (uint)Marshal.SizeOf<ChangeFilterStruct>(),
                    ExtStatus = 0
                };

                if (ChangeWindowMessageFilterEx(hWnd, ActivateMessageId, MsgfltAllow, ref filter))
                {
                    return true;
                }
            }
            catch (EntryPointNotFoundException)
            {
                // Fallback below for OS builds where ChangeWindowMessageFilterEx is unavailable.
            }
            catch
            {
                // Attempt process-wide fallback below.
            }

            try
            {
                return ChangeWindowMessageFilter(ActivateMessageId, MsgfltAdd);
            }
            catch
            {
                return false;
            }
        }

        public bool NotifyExistingInstance()
        {
            if (ActivateMessageId == 0)
            {
                return false;
            }

            try
            {
                return PostMessageW(HwndBroadcast, ActivateMessageId, IntPtr.Zero, IntPtr.Zero);
            }
            catch
            {
                return false;
            }
        }

        public void Release()
        {
            lock (_sync)
            {
                ReleaseInternal();
            }
        }

        public void Dispose()
        {
            lock (_sync)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                ReleaseInternal();
            }
        }

        public static string BuildRestartArguments(string[] existingArgs)
        {
            bool preservePortable = false;
            if (existingArgs != null)
            {
                foreach (string raw in existingArgs)
                {
                    if (string.IsNullOrWhiteSpace(raw))
                    {
                        continue;
                    }

                    string arg = raw.Trim();
                    if (string.Equals(arg, "--portable", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(arg, "-p", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(arg, "/portable", StringComparison.OrdinalIgnoreCase))
                    {
                        preservePortable = true;
                        break;
                    }
                }
            }

            return preservePortable ? "--restart --portable" : "--restart";
        }

        private void ReleaseInternal()
        {
            Mutex mutex = _mutex;
            _mutex = null;
            IsPrimaryInstance = false;

            if (mutex == null)
            {
                return;
            }

            try
            {
                mutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // Ignored if released from a different thread than the acquirer.
            }
            catch (ObjectDisposedException)
            {
                // Ignored.
            }
            finally
            {
                mutex.Dispose();
            }
        }
    }
}
