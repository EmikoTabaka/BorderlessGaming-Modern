// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Collections.Generic;
using System.Threading;
using BorderlessGaming.Logic.Windows;

namespace BorderlessGaming.Logic.Core
{
    public sealed class WinEventHookService : IDisposable
    {
        private readonly SynchronizationContext _syncContext;
        private readonly Native.WinEventDelegate _hookProc;
        private readonly List<IntPtr> _hooks = new List<IntPtr>();
        private readonly object _lock = new object();
        private volatile bool _disposed;
        private bool _started;
        private int _hookThreadId;

        public event Action<IntPtr> WindowCreatedOrShown;
        public event Action<IntPtr> WindowTitleChanged;
        public event Action<IntPtr> WindowDestroyed;
        public event Action<IntPtr> ForegroundWindowChanged;
        public event Action<IntPtr> WindowMoveSizeEnded;

        public WinEventHookService(SynchronizationContext syncContext = null)
        {
            _syncContext = syncContext;
            _hookProc = WinEventCallback;
        }

        public int ActiveHookCount
        {
            get
            {
                lock (_lock)
                {
                    return _hooks.Count;
                }
            }
        }

        public void Start()
        {
            lock (_lock)
            {
                if (_disposed || _started)
                {
                    return;
                }

                _started = true;
                _hookThreadId = Thread.CurrentThread.ManagedThreadId;

                const uint flags = Native.WINEVENT_OUTOFCONTEXT | Native.WINEVENT_SKIPOWNPROCESS;

                RegisterRange(Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_FOREGROUND, flags);
                RegisterRange(Native.EVENT_SYSTEM_MOVESIZEEND, Native.EVENT_SYSTEM_MOVESIZEEND, flags);
                RegisterRange(Native.EVENT_OBJECT_CREATE, Native.EVENT_OBJECT_CREATE, flags);
                RegisterRange(Native.EVENT_OBJECT_DESTROY, Native.EVENT_OBJECT_DESTROY, flags);
                RegisterRange(Native.EVENT_OBJECT_SHOW, Native.EVENT_OBJECT_SHOW, flags);
                RegisterRange(Native.EVENT_OBJECT_NAMECHANGE, Native.EVENT_OBJECT_NAMECHANGE, flags);
            }
        }

        private void RegisterRange(uint eventMin, uint eventMax, uint flags)
        {
            IntPtr hHook = Native.SetWinEventHook(eventMin, eventMax, IntPtr.Zero, _hookProc, 0, 0, flags);
            if (hHook != IntPtr.Zero)
            {
                _hooks.Add(hHook);
            }
        }

        private void WinEventCallback(
            IntPtr hWinEventHook,
            uint eventType,
            IntPtr hwnd,
            int idObject,
            int idChild,
            uint dwEventThread,
            uint dwmsEventTime)
        {
            if (_disposed || hwnd == IntPtr.Zero)
            {
                return;
            }

            try
            {
                if (eventType == Native.EVENT_SYSTEM_FOREGROUND)
                {
                    Dispatch(() => ForegroundWindowChanged?.Invoke(hwnd));
                    return;
                }

                if (eventType == Native.EVENT_SYSTEM_MOVESIZEEND)
                {
                    Dispatch(() => WindowMoveSizeEnded?.Invoke(hwnd));
                    return;
                }

                if (idObject != Native.OBJID_WINDOW || idChild != Native.CHILDID_SELF)
                {
                    return;
                }

                if (eventType == Native.EVENT_OBJECT_DESTROY)
                {
                    Dispatch(() => WindowDestroyed?.Invoke(hwnd));
                    return;
                }

                if (eventType == Native.EVENT_OBJECT_CREATE ||
                    eventType == Native.EVENT_OBJECT_SHOW ||
                    eventType == Native.EVENT_OBJECT_NAMECHANGE)
                {
                    IntPtr root = Native.GetAncestor(hwnd, GetAncestorFlags.GetRoot);
                    if (root != IntPtr.Zero && root != hwnd)
                    {
                        return;
                    }

                    if (eventType == Native.EVENT_OBJECT_NAMECHANGE)
                    {
                        Dispatch(() => WindowTitleChanged?.Invoke(hwnd));
                    }
                    else
                    {
                        Dispatch(() => WindowCreatedOrShown?.Invoke(hwnd));
                    }
                }
            }
            catch
            {
                // Never let managed exceptions cross back into user32.dll
            }
        }

        private void Dispatch(Action action)
        {
            if (_disposed || action == null)
            {
                return;
            }

            if (_syncContext != null && Thread.CurrentThread.ManagedThreadId != _hookThreadId)
            {
                _syncContext.Post(_ =>
                {
                    if (!_disposed)
                    {
                        action();
                    }
                }, null);
            }
            else
            {
                action();
            }
        }

        public void Dispose()
        {
            List<IntPtr> toUnhook;
            int hookThreadId;
            lock (_lock)
            {
                if (_disposed)
                {
                    return;
                }
                _disposed = true;
                hookThreadId = _hookThreadId;
                toUnhook = new List<IntPtr>(_hooks);
                _hooks.Clear();
            }

            if (toUnhook.Count == 0)
            {
                return;
            }

            if (_syncContext != null && hookThreadId != 0 && Thread.CurrentThread.ManagedThreadId != hookThreadId)
            {
                try
                {
                    _syncContext.Post(_ => UnhookHandles(toUnhook), null);
                    return;
                }
                catch
                {
                    // Fallback to direct unhook if context is already torn down
                }
            }

            UnhookHandles(toUnhook);
        }

        private static void UnhookHandles(List<IntPtr> toUnhook)
        {
            foreach (IntPtr hHook in toUnhook)
            {
                try
                {
                    if (hHook != IntPtr.Zero)
                    {
                        Native.UnhookWinEvent(hHook);
                    }
                }
                catch
                {
                    // Ignore unhook errors during shutdown
                }
            }
        }
    }
}
