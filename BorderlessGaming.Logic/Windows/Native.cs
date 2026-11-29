// Copyright (c) AndrewMD5; Modified in 2026 by EmikoTabaka — Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using BorderlessGaming.Logic.Models;
using BorderlessGaming.Logic.System.Utilities;

namespace BorderlessGaming.Logic.Windows
{
    public static class Native
    {
        #region Delegates

        public delegate bool EnumWindows_CallBackProc(IntPtr hwnd, IntPtr lParam);

        #endregion

        public const int INVALID_HANDLE_VALUE = -1;
        public const uint WINEVENT_OUTOFCONTEXT = 0x0000;
        public const uint WINEVENT_SKIPOWNPROCESS = 0x0002;
        public const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
        public const uint EVENT_SYSTEM_MOVESIZEEND = 0x000B;
        public const uint EVENT_OBJECT_CREATE = 0x8000;
        public const uint EVENT_OBJECT_DESTROY = 0x8001;
        public const uint EVENT_OBJECT_SHOW = 0x8002;
        public const uint EVENT_OBJECT_NAMECHANGE = 0x800C;
        public const int OBJID_WINDOW = 0;
        public const int CHILDID_SELF = 0;
        private const int DWMWA_CLOAKED = 14;
        public const uint WM_HOTKEY = 0x00000312;

        public static List<WindowStyleFlags> TargetStyles = new List<WindowStyleFlags>
        {
            WindowStyleFlags.Border,
            WindowStyleFlags.DialogFrame,
            WindowStyleFlags.ThickFrame,
            WindowStyleFlags.SystemMenu,
            WindowStyleFlags.MaximizeBox,
            WindowStyleFlags.MinimizeBox
        };

        public static List<WindowStyleFlags> ExtendedStyles = new List<WindowStyleFlags>
        {
            WindowStyleFlags.ExtendedDlgModalFrame,
            WindowStyleFlags.ExtendedComposited,
            WindowStyleFlags.ExtendedWindowEdge,
            WindowStyleFlags.ExtendedClientEdge,
            WindowStyleFlags.ExtendedLayered,
            WindowStyleFlags.ExtendedStaticEdge,
            WindowStyleFlags.ExtendedToolWindow,
            WindowStyleFlags.ExtendedAppWindow
        };

        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        public static readonly IntPtr HWND_NOTTOPMOST = new IntPtr(-2);

        public static bool HasTargetStyles(this WindowStyleFlags flags)
        {
            return TargetStyles.Any(style => flags.HasFlag(style));
        }

        public static bool HasExtendedStyles(this WindowStyleFlags flags)
        {
            return ExtendedStyles.Any(style => flags.HasFlag(style));
        }

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        public static extern int GetWindowText(IntPtr hWnd, StringBuilder title, int size);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        public static extern int GetWindowTextLength(IntPtr hWnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetWindowText(IntPtr hwnd, string lpString);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy,
            SetWindowPosFlags uFlags);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool EnumWindows(EnumWindows_CallBackProc callPtr, IntPtr lPar);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr FindWindow(string lpClassName, string lpWindowName);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr FindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter, string lpszClass,
            string lpszWindow);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr GetMenu(IntPtr hWnd);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern int GetMenuItemCount(IntPtr hMenu);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool DrawMenuBar(IntPtr hWnd);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool RemoveMenu(IntPtr hMenu, uint uPosition, MenuFlags uFlags);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, int fsModifiers, int keycode);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetClientRect(IntPtr hWnd, ref Rect lpRect);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool ClientToScreen(IntPtr hwnd, ref POINTAPI lpPoint);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool ShowWindow(IntPtr hWnd, WindowShowStyle nCmdShow);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto, EntryPoint = "GetClassName")]
        private static extern int GetWindowClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        public static string GetWindowClassName(IntPtr hWnd)
        {
            var sbWindowClassName = new StringBuilder(256);
            int nRet = GetWindowClassName(hWnd, sbWindowClassName, sbWindowClassName.Capacity);
            return nRet != 0 ? sbWindowClassName.ToString() : string.Empty;
        }

        /// <summary>
        ///     Reads the window title safely in kernel via GetWindowText without blocking on hung windows or failing under UIPI.
        /// </summary>
        public static string GetWindowTitle(IntPtr hWnd)
        {
            if (hWnd == IntPtr.Zero || !IsWindow(hWnd))
            {
                return string.Empty;
            }

            try
            {
                int length = GetWindowTextLength(hWnd);
                if (length <= 0)
                {
                    return string.Empty;
                }

                int capacity = Math.Min(length, 32768) + 1;
                var sbWindowTitle = new StringBuilder(capacity);
                int copied = GetWindowText(hWnd, sbWindowTitle, sbWindowTitle.Capacity);
                return copied > 0 ? sbWindowTitle.ToString() : string.Empty;
            }
            catch (Exception)
            {
                return string.Empty;
            }
        }

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool GetWindowRect(IntPtr hwnd, out Rect lpRect);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SystemParametersInfo(SPI uiAction, uint uiParam, IntPtr pvParam, SPIF fWinIni);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SystemParametersInfo(SPI uiAction, uint uiParam, ref Rect pvParam, SPIF fWinIni);

        [DllImport("user32.dll")]
        public static extern bool SetSystemCursor(IntPtr hcur, OCR_SYSTEM_CURSORS id);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("User32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr LoadCursorFromFile(string str);

        [DllImport("user32.dll", EntryPoint = "GetWindowLong", SetLastError = true)]
        private static extern int GetWindowLong32(IntPtr hWnd, WindowLongIndex nIndex);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr", SetLastError = true)]
        private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, WindowLongIndex nIndex);

        public static IntPtr GetWindowLongPtr(IntPtr hWnd, WindowLongIndex nIndex)
        {
            return IntPtr.Size == 8 ? GetWindowLongPtr64(hWnd, nIndex) : new IntPtr(GetWindowLong32(hWnd, nIndex));
        }

        public static WindowStyleFlags GetWindowLong(IntPtr hWnd, WindowLongIndex nIndex)
        {
            return (WindowStyleFlags)unchecked((uint)GetWindowLongPtr(hWnd, nIndex).ToInt64());
        }

        [DllImport("user32.dll", EntryPoint = "SetWindowLong", SetLastError = true)]
        private static extern int SetWindowLong32(IntPtr hWnd, WindowLongIndex nIndex, int dwNewLong);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr", SetLastError = true)]
        private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, WindowLongIndex nIndex, IntPtr dwNewLong);

        public static IntPtr SetWindowLongPtr(IntPtr hWnd, WindowLongIndex nIndex, IntPtr dwNewLong)
        {
            return IntPtr.Size == 8
                ? SetWindowLongPtr64(hWnd, nIndex, dwNewLong)
                : new IntPtr(SetWindowLong32(hWnd, nIndex, dwNewLong.ToInt32()));
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        public static bool IsWindowCloaked(IntPtr hWnd)
        {
            if (hWnd == IntPtr.Zero)
            {
                return false;
            }

            try
            {
                int hr = DwmGetWindowAttribute(hWnd, DWMWA_CLOAKED, out int cloaked, sizeof(int));
                return hr == 0 && cloaked != 0;
            }
            catch
            {
                return false;
            }
        }

        public static bool IsToolWindow(IntPtr hWnd)
        {
            if (hWnd == IntPtr.Zero)
            {
                return false;
            }

            WindowStyleFlags exStyle = GetWindowLong(hWnd, WindowLongIndex.ExtendedStyle);
            return (exStyle & WindowStyleFlags.ExtendedToolWindow) != 0;
        }

        private static bool IsWindowMatch(IntPtr hWndEnumerated, long pass)
        {
            if (!IsWindowVisible(hWndEnumerated) || IsWindowCloaked(hWndEnumerated) || IsToolWindow(hWndEnumerated))
            {
                return false;
            }

            WindowStyleFlags styleCurrentWindowStandard = GetWindowLong(hWndEnumerated, WindowLongIndex.Style);
            if (pass == 0) // strict: windows that are visible and have a border
            {
                return (styleCurrentWindowStandard & WindowStyleFlags.Caption) > 0 &&
                       ((styleCurrentWindowStandard & WindowStyleFlags.Border) > 0 ||
                        (styleCurrentWindowStandard & WindowStyleFlags.ThickFrame) > 0);
            }

            if (pass == 1) // loose: windows that are visible
            {
                return (uint)styleCurrentWindowStandard != 0;
            }

            return false;
        }

        private static IntPtr FindMainWindowViaEnumWindows(int pid)
        {
            if (pid <= 0)
            {
                return IntPtr.Zero;
            }

            IntPtr strictMatch = IntPtr.Zero;
            IntPtr looseMatch = IntPtr.Zero;

            bool EnumCallback(IntPtr hWndEnumerated, IntPtr lParam)
            {
                GetWindowThreadProcessId(hWndEnumerated, out uint windowPid);
                if (windowPid != (uint)pid)
                {
                    return true;
                }

                if (IsWindowMatch(hWndEnumerated, 0))
                {
                    strictMatch = hWndEnumerated;
                    return false;
                }

                if (looseMatch == IntPtr.Zero && IsWindowMatch(hWndEnumerated, 1))
                {
                    looseMatch = hWndEnumerated;
                }

                return true;
            }

            EnumWindows(EnumCallback, IntPtr.Zero);
            return strictMatch != IntPtr.Zero ? strictMatch : looseMatch;
        }

        public static IntPtr GetMainWindowForProcessFast(Process process, int pidHint = 0)
        {
            int pid = pidHint;
            if (pid <= 0 && process != null)
            {
                try
                {
                    pid = process.Id;
                }
                catch
                {
                    pid = 0;
                }
            }

            if (Config.Instance.AppSettings.SlowWindowDetection && pid > 0)
            {
                try
                {
                    IntPtr found = FindMainWindowViaEnumWindows(pid);
                    if (found != IntPtr.Zero)
                    {
                        return found;
                    }
                }
                catch
                {
                    // Fallback below
                }
            }

            if (process != null)
            {
                try
                {
                    return process.MainWindowHandle;
                }
                catch
                {
                    // Fallback below
                }
            }

            return IntPtr.Zero;
        }

        /// <summary>
        ///     steveadoo32: I'd like to get rid of this method eventually. there was a big change
        ///     while i was working on the new stuff so I'm keeping this for now.
        /// </summary>
        /// <param name="process"></param>
        /// <returns></returns>
        public static async Task<IntPtr> GetMainWindowForProcess(Process process)
        {
            if (process == null)
            {
                return IntPtr.Zero;
            }

            if (Config.Instance.AppSettings.SlowWindowDetection)
            {
                try
                {
                    int pid = process.Id;
                    IntPtr found = IntPtr.Zero;

                    await TaskUtilities.StartTaskAndWait(() =>
                    {
                        found = FindMainWindowViaEnumWindows(pid);
                    }, 10).ConfigureAwait(false);

                    if (found != IntPtr.Zero)
                    {
                        return found;
                    }
                }
                catch
                {
                    // Fallback below
                }
            }

            try
            {
                // Failsafe
                return process.MainWindowHandle;
            }
            catch
            {
                // Ignored
            }

            return IntPtr.Zero;
        }

        /// <summary>
        ///     Query the windows
        /// </summary>
        /// <param name="callback">
        ///     A callback that's called when a new window is found. This way the functionality is the same as
        ///     before
        /// </param>
        /// <param name="windowPtrSet">A set of current window ptrs</param>
        public static void QueryProcessesWithWindows(Action<ProcessDetails> callback, List<IntPtr> windowPtrSet)
        {
            var ptrList = new List<IntPtr>();
            var seen = new HashSet<IntPtr>();
            var existingSet = windowPtrSet != null ? new HashSet<IntPtr>(windowPtrSet) : new HashSet<IntPtr>();

            bool Del(IntPtr hwnd, IntPtr lParam)
            {
                if (!seen.Contains(hwnd) && IsWindowMatch(hwnd, lParam.ToInt64()))
                {
                    seen.Add(hwnd);
                    ptrList.Add(hwnd);
                }
                return true;
            }

            EnumWindows(Del, IntPtr.Zero);
            EnumWindows(Del, new IntPtr(1));
            foreach (var ptr in ptrList)
            {
                if (existingSet.Contains(ptr) || !GetWindowRect(ptr, out Rect rect) || rect.Width <= 0 || rect.Height <= 0 || ((Rectangle)rect).IsEmpty)
                {
                    continue;
                }

                uint processId;
                GetWindowThreadProcessId(ptr, out processId);
                if (processId == 0)
                {
                    continue;
                }

                Process proc;
                try
                {
                    proc = Process.GetProcessById((int)processId);
                }
                catch
                {
                    continue;
                }

                ProcessDetails pd;
                try
                {
                    pd = new ProcessDetails(proc, ptr)
                    {
                        Manageable = true
                    };
                }
                catch
                {
                    proc.Dispose();
                    continue;
                }

                try
                {
                    callback(pd);
                }
                catch
                {
                    pd.Dispose();
                    throw;
                }
            }
        }

        /// <summary>
        ///     Retrieves the handle to the ancestor of the specified window.
        /// </summary>
        [DllImport("user32.dll", ExactSpelling = true)]
        public static extern IntPtr GetAncestor(IntPtr hwnd, GetAncestorFlags flags);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetForegroundWindow(IntPtr hWnd);

        #region Nested type: POINTAPI

        [StructLayout(LayoutKind.Sequential)]
        public struct POINTAPI
        {
            public int X;
            public int Y;
        }

        #endregion

        #region Nested type: RECT

        [StructLayout(LayoutKind.Sequential)]
        public struct Rect
        {
            public int Left, Top, Right, Bottom;

            public Rect(int left, int top, int right, int bottom)
            {
                Left = left;
                Top = top;
                Right = right;
                Bottom = bottom;
            }

            public Rect(Rectangle r) : this(r.Left, r.Top, r.Right, r.Bottom)
            {
            }

            public int Height
            {
                get => Bottom - Top;
                set => Bottom = value + Top;
            }

            public int Width
            {
                get => Right - Left;
                set => Right = value + Left;
            }

            public static implicit operator Rectangle(Rect r)
            {
                return new Rectangle(r.Left, r.Top, r.Width, r.Height);
            }

            public static implicit operator Rect(Rectangle r)
            {
                return new Rect(r);
            }
        }

        #endregion

        public delegate void WinEventDelegate(IntPtr hWinEventHook, uint eventType,
            IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);

        [DllImport("kernel32.dll")]
        public static extern void SetLastError(uint dwErrCode);

        [DllImport("user32.dll")]
        public static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmodWinEventProc, WinEventDelegate lpfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool UnhookWinEvent(IntPtr hWinEventHook);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool ClipCursor(ref Rect lpRect);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool ClipCursor(IntPtr lpRect);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetClipCursor(out Rect lpRect);
    }
}
