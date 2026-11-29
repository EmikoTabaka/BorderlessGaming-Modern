// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Collections.Concurrent;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using BorderlessGaming.Logic.Core;

namespace BorderlessGaming.Logic.Windows
{
    public sealed class CursorClipService : IDisposable
    {
        private static int _failSafeRegistered;

        private readonly WinEventHookService _hookService;
        private readonly ConcurrentDictionary<IntPtr, byte> _profileTargets = new ConcurrentDictionary<IntPtr, byte>();
        private readonly object _clipLock = new object();
        private IntPtr _manualTarget = IntPtr.Zero;
        private IntPtr _currentClippedWindow = IntPtr.Zero;
        private Rectangle _currentClipRect = Rectangle.Empty;
        private volatile bool _isClipped;
        private volatile bool _isProfileClipped;
        private volatile bool _lastAccessDenied;
        private volatile bool _disposed;

        public CursorClipService(WinEventHookService hookService = null)
        {
            RegisterProcessFailSafe();
            _hookService = hookService;
            if (_hookService != null)
            {
                _hookService.ForegroundWindowChanged += OnForegroundWindowChanged;
                _hookService.WindowMoveSizeEnded += OnWindowMoveSizeEnded;
                _hookService.WindowDestroyed += OnWindowDestroyed;
            }
        }

        public bool IsClipped => _isClipped;
        public bool IsProfileClipped => _isProfileClipped;
        public bool LastAccessDenied => _lastAccessDenied;

        public IntPtr CurrentClippedWindow
        {
            get
            {
                lock (_clipLock)
                {
                    return _currentClippedWindow;
                }
            }
        }

        public static void RegisterProcessFailSafe()
        {
            if (Interlocked.Exchange(ref _failSafeRegistered, 1) != 0)
            {
                return;
            }

            AppDomain.CurrentDomain.ProcessExit += (_, __) => ForceReleaseGlobalClip();
            AppDomain.CurrentDomain.UnhandledException += (_, __) => ForceReleaseGlobalClip();
            Application.ThreadException += (_, __) => ForceReleaseGlobalClip();
        }

        public static void ForceReleaseGlobalClip()
        {
            try
            {
                Native.ClipCursor(IntPtr.Zero);
            }
            catch
            {
                // Ignored
            }
        }

        public static bool ClipToWindow(IntPtr hwnd, out Rectangle appliedRect)
        {
            return ClipToWindow(hwnd, out appliedRect, out _);
        }

        public static bool ClipToWindow(IntPtr hwnd, out Rectangle appliedRect, out bool accessDenied)
        {
            appliedRect = Rectangle.Empty;
            accessDenied = false;
            if (hwnd == IntPtr.Zero || !Native.IsWindow(hwnd) || Native.IsIconic(hwnd))
            {
                return false;
            }

            Rectangle physClient = DpiHelper.GetPhysicalWindowClientRect(hwnd);
            if (physClient.Width <= 0 || physClient.Height <= 0)
            {
                return false;
            }

            var nativeRect = new Native.Rect(physClient);
            Native.SetLastError(0);
            if (!Native.ClipCursor(ref nativeRect))
            {
                accessDenied = Uac.IsAccessDenied(Marshal.GetLastWin32Error());
                return false;
            }

            appliedRect = physClient;
            return true;
        }

        public static bool ToggleWindowClip(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero || !Native.IsWindow(hwnd) || Native.IsIconic(hwnd))
            {
                ForceReleaseGlobalClip();
                return false;
            }

            Rectangle physClient = DpiHelper.GetPhysicalWindowClientRect(hwnd);
            if (!physClient.IsEmpty && Native.GetClipCursor(out Native.Rect currentClip))
            {
                Rectangle currentRect = currentClip;
                if (currentRect.Equals(physClient))
                {
                    ForceReleaseGlobalClip();
                    return false;
                }
            }

            return ClipToWindow(hwnd, out _);
        }

        public void RegisterProfileTarget(IntPtr hwnd)
        {
            if (_disposed || hwnd == IntPtr.Zero)
            {
                return;
            }

            lock (_clipLock)
            {
                if (_disposed)
                {
                    return;
                }

                _profileTargets[hwnd] = 1;
                if (Native.GetForegroundWindow() == hwnd)
                {
                    ApplyClipForWindowLocked(hwnd, true, out _);
                }
            }
        }

        public void UnregisterProfileTarget(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero)
            {
                return;
            }

            lock (_clipLock)
            {
                _profileTargets.TryRemove(hwnd, out _);
                if (_currentClippedWindow == hwnd && _isProfileClipped)
                {
                    ReleaseClipLocked();
                }
            }
        }

        public void UnregisterAllProfileTargets()
        {
            lock (_clipLock)
            {
                _profileTargets.Clear();
                if (_isProfileClipped)
                {
                    ReleaseClipLocked();
                }
            }
        }

        public bool ToggleManualClip(IntPtr hwnd)
        {
            return ToggleManualClip(hwnd, out _);
        }

        public bool ToggleManualClip(IntPtr hwnd, out bool accessDenied)
        {
            accessDenied = false;
            lock (_clipLock)
            {
                if (_disposed || hwnd == IntPtr.Zero || !Native.IsWindow(hwnd) || Native.IsIconic(hwnd))
                {
                    _manualTarget = IntPtr.Zero;
                    ReleaseClipLocked();
                    return false;
                }

                if (_isClipped && _currentClippedWindow == hwnd && IsOsCursorClipActiveForWindowLocked(hwnd))
                {
                    _manualTarget = IntPtr.Zero;
                    ReleaseClipLocked();
                    return false;
                }

                if (ApplyClipForWindowLocked(hwnd, false, out accessDenied))
                {
                    _manualTarget = hwnd;
                    return true;
                }

                _manualTarget = IntPtr.Zero;
                return false;
            }
        }

        public void ReevaluateFocus(IntPtr foregroundHwnd)
        {
            lock (_clipLock)
            {
                if (_disposed)
                {
                    return;
                }

                if (foregroundHwnd != IntPtr.Zero &&
                    (_profileTargets.ContainsKey(foregroundHwnd) || _manualTarget == foregroundHwnd))
                {
                    bool fromProfile = _profileTargets.ContainsKey(foregroundHwnd);
                    ApplyClipForWindowLocked(foregroundHwnd, fromProfile, out _);
                }
                else if (_isClipped)
                {
                    // Only release global cursor clip if this service actually holds it,
                    // avoiding breaking unrelated games' own cursor confinement.
                    ReleaseClipLocked();
                }
            }
        }

        public void ReleaseClip()
        {
            lock (_clipLock)
            {
                ReleaseClipLocked();
            }
        }

        private bool IsOsCursorClipActiveForWindowLocked(IntPtr hwnd)
        {
            if (!Native.GetClipCursor(out Native.Rect actualRect))
            {
                return true;
            }

            Rectangle osClip = actualRect;
            if (!_currentClipRect.IsEmpty && osClip.Equals(_currentClipRect))
            {
                return true;
            }

            Rectangle physClient = DpiHelper.GetPhysicalWindowClientRect(hwnd);
            if (!physClient.IsEmpty && osClip.Equals(physClient))
            {
                return true;
            }

            // If OS clip rectangle matches a clamped sub-rect of physClient (e.g. offscreen edge),
            // verify it is strictly smaller than the virtual desktop or intersects physClient tightly.
            if (!physClient.IsEmpty &&
                osClip.Width > 0 &&
                osClip.Height > 0 &&
                osClip.Width <= physClient.Width &&
                osClip.Height <= physClient.Height &&
                physClient.IntersectsWith(osClip))
            {
                return true;
            }

            return false;
        }

        private void ReleaseClipLocked()
        {
            _currentClippedWindow = IntPtr.Zero;
            _currentClipRect = Rectangle.Empty;
            _isClipped = false;
            _isProfileClipped = false;
            _lastAccessDenied = false;
            ForceReleaseGlobalClip();
        }

        private bool ApplyClipForWindowLocked(IntPtr hwnd, bool fromProfile, out bool accessDenied)
        {
            if (ClipToWindow(hwnd, out Rectangle appliedRect, out accessDenied))
            {
                _currentClippedWindow = hwnd;
                _currentClipRect = appliedRect;
                _isClipped = true;
                _isProfileClipped = fromProfile;
                _lastAccessDenied = false;
                return true;
            }

            _lastAccessDenied = accessDenied;
            return false;
        }

        private void OnForegroundWindowChanged(IntPtr foregroundHwnd)
        {
            ReevaluateFocus(foregroundHwnd);
        }

        private void OnWindowMoveSizeEnded(IntPtr hwnd)
        {
            if (_disposed || hwnd == IntPtr.Zero)
            {
                return;
            }

            lock (_clipLock)
            {
                if (!_disposed &&
                    Native.GetForegroundWindow() == hwnd &&
                    (_profileTargets.ContainsKey(hwnd) || _manualTarget == hwnd))
                {
                    bool fromProfile = _profileTargets.ContainsKey(hwnd);
                    ApplyClipForWindowLocked(hwnd, fromProfile, out _);
                }
            }
        }

        private void OnWindowDestroyed(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero)
            {
                return;
            }

            lock (_clipLock)
            {
                _profileTargets.TryRemove(hwnd, out _);
                if (_manualTarget == hwnd)
                {
                    _manualTarget = IntPtr.Zero;
                }
                if (_currentClippedWindow == hwnd)
                {
                    ReleaseClipLocked();
                }
            }
        }

        public void Dispose()
        {
            lock (_clipLock)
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
                _hookService.WindowMoveSizeEnded -= OnWindowMoveSizeEnded;
                _hookService.WindowDestroyed -= OnWindowDestroyed;
            }

            lock (_clipLock)
            {
                _profileTargets.Clear();
                _manualTarget = IntPtr.Zero;
                ReleaseClipLocked();
            }
        }
    }
}
