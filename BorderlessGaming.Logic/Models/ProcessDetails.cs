// Copyright (c) AndrewMD5; Modified in 2026 by EmikoTabaka — Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Threading.Tasks;
using BorderlessGaming.Logic.System.Utilities;
using BorderlessGaming.Logic.Windows;

namespace BorderlessGaming.Logic.Models
{
    public class ProcessDetails : IDisposable
    {
        //public string WindowClass = ""; // note: this isn't used, currently
        private IntPtr _windowHandle = IntPtr.Zero;
        private string _cachedBinaryName;
        private readonly int _cachedProcessId;
        private volatile bool _disposed;

        public string DescriptionOverride = "";
        public bool MadeBorderless = false;
        public int MadeBorderlessAttempts = 0;
        public bool Manageable = false;
        public bool NoAccess;
        public bool AccessDenied;
        public bool HasSavedOriginalState;
        public Rectangle OriginalLocation = new Rectangle();
        public WindowStyleFlags OriginalStyleFlagsExtended = 0;
        public WindowStyleFlags OriginalStyleFlagsStandard = 0;
        public Process Proc;
        public string WindowTitle = "<unknown>";

        public ProcessDetails(Process p, IntPtr hWnd)
        {
            Proc = p;
            try
            {
                _cachedProcessId = p?.Id ?? 0;
            }
            catch
            {
                _cachedProcessId = 0;
            }

            try
            {
                _cachedBinaryName = p?.ProcessName;
            }
            catch
            {
                // Ignored
            }

            _windowHandle = hWnd;
            WindowTitle = hWnd != IntPtr.Zero ? Native.GetWindowTitle(hWnd) : string.Empty;
        }

        internal int ProcessId => _cachedProcessId;
        internal IntPtr CachedWindowHandle => _windowHandle;

        // Automatically detects changes to the window handle without blocking the UI thread
        public IntPtr WindowHandle
        {
            get
            {
                if (_disposed)
                {
                    return IntPtr.Zero;
                }

                try
                {
                    if (ProcessHasExited)
                    {
                        return IntPtr.Zero;
                    }

                    IntPtr current = _windowHandle;
                    if (!Native.IsWindow(current))
                    {
                        current = Native.GetMainWindowForProcessFast(Proc, _cachedProcessId);
                        _windowHandle = current;
                    }
                    return current;
                }
                catch
                {
                    return _windowHandle;
                }
            }
            set => _windowHandle = value;
        }

        public bool ProcessHasExited
        {
            get
            {
                if (_disposed)
                {
                    return true;
                }

                try
                {
                    if (NoAccess)
                    {
                        return CheckNoAccessProcessExited();
                    }

                    if (Proc != null)
                    {
                        return Proc.HasExited;
                    }
                }
                catch (Win32Exception ex)
                {
                    NoAccess = true;
                    if (Uac.IsAccessDeniedException(ex))
                    {
                        AccessDenied = true;
                    }

                    return CheckNoAccessProcessExited();
                }
                catch
                {
                }

                return true;
            }
        }

        private bool CheckNoAccessProcessExited()
        {
            if (Uac.TryHasProcessExited(_cachedProcessId, out bool exited))
            {
                return exited;
            }

            // If even limited process query is denied (e.g. protected process),
            // detect exit when its tracked HWND is no longer valid.
            IntPtr hWnd = _windowHandle;
            if (hWnd != IntPtr.Zero && !Native.IsWindow(hWnd))
            {
                return true;
            }

            return false;
        }

        public string BinaryName
        {
            get
            {
                if (!string.IsNullOrEmpty(_cachedBinaryName))
                {
                    return _cachedBinaryName;
                }

                try
                {
                    string name = Proc?.ProcessName;
                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        _cachedBinaryName = name;
                        return name;
                    }
                }
                catch
                {
                    // Ignored
                }

                return _cachedBinaryName ?? "<error>";
            }
        }

        private string WindowTitleForComparison => WindowTitle.Trim().ToLower().Replace(" ", "").Replace("_", "");

        private string BinaryNameForComparison => BinaryName.Trim().ToLower().Replace(" ", "").Replace("_", "");

        // Detect whether or not the window needs border changes
        public async Task<bool> WindowHasTargetableStyles()
        {
            IntPtr hwnd = WindowHandle;
            if (hwnd == IntPtr.Zero || !Native.IsWindow(hwnd))
            {
                return false;
            }

            try
            {
                var targetable = false;
                await TaskUtilities.StartTaskAndWait(() =>
                {
                    var styleCurrentWindowStandard = Native.GetWindowLong(hwnd, WindowLongIndex.Style);
                    var styleCurrentWindowExtended = Native.GetWindowLong(hwnd, WindowLongIndex.ExtendedStyle);
                    targetable = styleCurrentWindowStandard.HasTargetStyles() || styleCurrentWindowExtended.HasExtendedStyles();
                }, Config.Instance.AppSettings.SlowWindowDetection ? 10 : 2).ConfigureAwait(false);
                return targetable;
            }
            catch
            {
                return false;
            }
        }

        public override string ToString() // so that the ListView control knows how to display this object to the user
        {
            try
            {
                if (!string.IsNullOrEmpty(DescriptionOverride))
                {
                    return DescriptionOverride;
                }

                if (Config.Instance.AppSettings.ViewAllProcessDetails)
                {
                    var styleCurrentWindowStandard = Native.GetWindowLong(WindowHandle, WindowLongIndex.Style);
                    var styleCurrentWindowExtended = Native.GetWindowLong(WindowHandle, WindowLongIndex.ExtendedStyle);

                    var extraDetails =
                        $" [{(uint) styleCurrentWindowStandard:X8}.{(uint) styleCurrentWindowExtended:X8}]";
                    return string.IsNullOrWhiteSpace(WindowTitle.Trim())
                        ? $"{BinaryName} [#{Proc.Id}]{extraDetails}"
                        : $"{WindowTitle.Trim()} [{BinaryName}, #{Proc.Id}]{extraDetails}";
                }

                if (string.IsNullOrWhiteSpace(WindowTitle.Trim()))
                {
                    return BinaryName;
                }

                var processNameIsDissimilarToWindowTitle = true;
                if (WindowTitleForComparison.Length >= 5)
                {
                    if (BinaryNameForComparison.Length >= 5)
                    {
                        if (BinaryNameForComparison.Substring(0, 5) == WindowTitleForComparison.Substring(0, 5))
                        {
                            processNameIsDissimilarToWindowTitle = false;
                        }
                    }
                }

                return processNameIsDissimilarToWindowTitle
                    ? $"{WindowTitle.Trim()} [{BinaryName}]"
                    : WindowTitle.Trim();
            }
            catch
            {
                // ignored
            }

            return "<error>";
        }


        public static implicit operator IntPtr(ProcessDetails pd)
        {
            return pd?.WindowHandle ?? IntPtr.Zero;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;

            Process proc = Proc;
            Proc = null;
            if (proc != null)
            {
                try
                {
                    proc.Dispose();
                }
                catch
                {
                    // Ignored during cleanup
                }
            }
        }
    }
}