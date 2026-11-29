// Copyright (c) AndrewMD5; Modified in 2026 by EmikoTabaka — Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using BorderlessGaming.Logic.Models;
using BorderlessGaming.Logic.Properties;
using BorderlessGaming.Logic.System.Utilities;

namespace BorderlessGaming.Logic.Windows
{
    public static class Manipulation
    {
        private static int _failSafeRegistered;
        private static readonly object _taskbarLock = new object();
        private static readonly object _cursorLock = new object();

        // Cursor swap data
        private static Cursor curInvisibleCursor;
        private static IntPtr hCursorOriginal = IntPtr.Zero;

        // List of original screens and secondary taskbars prior to Windows taskbar hidden
        private static readonly List<OriginalScreenInfo> OriginalScreens = new List<OriginalScreenInfo>();
        private static readonly List<IntPtr> HiddenSecondaryTaskbars = new List<IntPtr>();

        // Windows taskbar hidden data
        public static bool WindowsTaskbarIsHidden;

        // Mouse cursor hidden data
        public static bool MouseCursorIsHidden;

        // Cursor clip tracking
        public static bool IsCursorClippedByProfile { get; private set; }

        public const WindowStyleFlags BorderlessExtendedStripMask =
            WindowStyleFlags.ExtendedClientEdge
            | WindowStyleFlags.ExtendedDlgModalFrame
            | WindowStyleFlags.ExtendedWindowEdge
            | WindowStyleFlags.ExtendedComposited
            | WindowStyleFlags.ExtendedLayered
            | WindowStyleFlags.ExtendedStaticEdge
            | WindowStyleFlags.ExtendedToolWindow
            | WindowStyleFlags.ExtendedAppWindow;

        public static bool ApplyCursorClip(IntPtr hWnd, bool fromProfile = false, ProcessDetails processDetails = null)
        {
            if (CursorClipService.ClipToWindow(hWnd, out _, out bool accessDenied))
            {
                IsCursorClippedByProfile = fromProfile;
                return true;
            }

            if (accessDenied && processDetails != null)
            {
                processDetails.AccessDenied = true;
                processDetails.NoAccess = true;
            }

            return false;
        }

        private static bool TrySetWindowLong(
            IntPtr hwnd,
            WindowLongIndex index,
            WindowStyleFlags newStyle,
            ProcessDetails pd)
        {
            try
            {
                Native.SetLastError(0);
                IntPtr prev = Native.SetWindowLongPtr(hwnd, index, new IntPtr(unchecked((int)(uint)newStyle)));
                if (prev == IntPtr.Zero && Uac.IsAccessDenied(Marshal.GetLastWin32Error()))
                {
                    if (pd != null)
                    {
                        pd.AccessDenied = true;
                        pd.NoAccess = true;
                    }
                    return false;
                }
                return true;
            }
            catch (Win32Exception ex)
            {
                if (Uac.IsAccessDeniedException(ex) && pd != null)
                {
                    pd.AccessDenied = true;
                    pd.NoAccess = true;
                }
                return false;
            }
        }

        private static bool TrySetWindowPos(
            IntPtr hwnd,
            IntPtr insertAfter,
            int x,
            int y,
            int cx,
            int cy,
            SetWindowPosFlags flags,
            ProcessDetails pd)
        {
            try
            {
                Native.SetLastError(0);
                bool ok = Native.SetWindowPos(hwnd, insertAfter, x, y, cx, cy, flags);
                if (!ok && Uac.IsAccessDenied(Marshal.GetLastWin32Error()))
                {
                    if (pd != null)
                    {
                        pd.AccessDenied = true;
                        pd.NoAccess = true;
                    }
                }
                return ok;
            }
            catch (Win32Exception ex)
            {
                if (Uac.IsAccessDeniedException(ex) && pd != null)
                {
                    pd.AccessDenied = true;
                    pd.NoAccess = true;
                }
                return false;
            }
        }

        private static async Task<bool> ApplyWindowRectMixedDpiSafeAsync(
            IntPtr targetWindow,
            Rectangle targetRect,
            ProcessDetails processDetails,
            CancellationToken cancellationToken = default)
        {
            if (cancellationToken.IsCancellationRequested || !Native.IsWindow(targetWindow))
            {
                return false;
            }

            uint currentDpi = DpiHelper.GetWindowDpi(targetWindow);
            Rectangle currentMon = DpiHelper.GetPhysicalMonitorBounds(targetWindow);
            var targetCenter = new Point(
                targetRect.X + (targetRect.Width / 2),
                targetRect.Y + (targetRect.Height / 2));
            uint targetDpi = DpiHelper.GetMonitorDpiAtPoint(targetCenter);
            Rectangle targetMon = DpiHelper.GetPhysicalMonitorBoundsAtPoint(targetCenter);

            bool crossMonitorOrDpi = currentDpi != targetDpi ||
                (!currentMon.IsEmpty && !targetMon.IsEmpty && !currentMon.Equals(targetMon));

            if (crossMonitorOrDpi)
            {
                bool firstOk = TrySetWindowPos(
                    targetWindow,
                    IntPtr.Zero,
                    targetRect.X,
                    targetRect.Y,
                    targetRect.Width,
                    targetRect.Height,
                    SetWindowPosFlags.ShowWindow | SetWindowPosFlags.NoOwnerZOrder | SetWindowPosFlags.NoSendChanging,
                    processDetails);

                if (!firstOk && processDetails?.AccessDenied == true)
                {
                    return false;
                }

                if (currentDpi != targetDpi)
                {
                    await Task.Delay(50, cancellationToken).ConfigureAwait(false);
                }

                if (cancellationToken.IsCancellationRequested || !Native.IsWindow(targetWindow))
                {
                    return false;
                }

                return TrySetWindowPos(
                    targetWindow,
                    IntPtr.Zero,
                    targetRect.X,
                    targetRect.Y,
                    targetRect.Width,
                    targetRect.Height,
                    SetWindowPosFlags.FrameChanged | SetWindowPosFlags.ShowWindow |
                    SetWindowPosFlags.NoOwnerZOrder | SetWindowPosFlags.NoSendChanging,
                    processDetails);
            }

            return TrySetWindowPos(
                targetWindow,
                IntPtr.Zero,
                targetRect.X,
                targetRect.Y,
                targetRect.Width,
                targetRect.Height,
                SetWindowPosFlags.FrameChanged | SetWindowPosFlags.ShowWindow |
                SetWindowPosFlags.NoOwnerZOrder | SetWindowPosFlags.NoSendChanging,
                processDetails);
        }

        public static void ReleaseCursorClip()
        {
            CursorClipService.ForceReleaseGlobalClip();
            IsCursorClippedByProfile = false;
        }

        private static void RegisterFailSafe()
        {
            if (Interlocked.Exchange(ref _failSafeRegistered, 1) != 0)
            {
                return;
            }

            AppDomain.CurrentDomain.ProcessExit += (_, __) => RestoreDesktopStateFailSafe();
            AppDomain.CurrentDomain.UnhandledException += (_, __) => RestoreDesktopStateFailSafe();
        }

        private static void RestoreDesktopStateFailSafe()
        {
            try
            {
                if (Volatile.Read(ref WindowsTaskbarIsHidden))
                {
                    ToggleWindowsTaskbarVisibility(Boolstate.True);
                }
            }
            catch
            {
                // Ignored during teardown
            }

            try
            {
                if (Volatile.Read(ref MouseCursorIsHidden))
                {
                    ToggleMouseCursorVisibility(null, Boolstate.True);
                }
            }
            catch
            {
                // Ignored during teardown
            }
        }

        private static void EnsureMainFormVisibleForTaskbarHide(Form frmMain)
        {
            if (frmMain == null || frmMain.IsDisposed)
            {
                return;
            }

            void ShowAction()
            {
                if (frmMain.IsDisposed)
                {
                    return;
                }

                Native.ShowWindow(frmMain.Handle, WindowShowStyle.ShowNoActivate);
                if (frmMain.WindowState == FormWindowState.Minimized)
                {
                    frmMain.WindowState = FormWindowState.Normal;
                }
            }

            if (frmMain.InvokeRequired)
            {
                try
                {
                    frmMain.BeginInvoke((Action)ShowAction);
                }
                catch
                {
                    // Ignored
                }
            }
            else
            {
                ShowAction();
            }
        }

        /// <summary>
        ///     remove the menu, resize the window, remove border, and maximize
        /// </summary>
        public static Task MakeWindowBorderless(ProcessDetails processDetails, Form frmMain, IntPtr targetWindow,
            Rectangle targetFrame, Favorite favDetails)
        {
            return MakeWindowBorderless(processDetails, frmMain, targetWindow, targetFrame, favDetails, CancellationToken.None, overrideTimeout: false);
        }

        public static Task MakeWindowBorderless(ProcessDetails processDetails, Form frmMain, IntPtr targetWindow,
            Rectangle targetFrame, Favorite favDetails, CancellationToken cancellationToken)
        {
            return MakeWindowBorderless(processDetails, frmMain, targetWindow, targetFrame, favDetails, cancellationToken, overrideTimeout: false);
        }

        public static async Task MakeWindowBorderless(ProcessDetails processDetails, Form frmMain, IntPtr targetWindow,
            Rectangle targetFrame, Favorite favDetails, CancellationToken cancellationToken, bool overrideTimeout)
        {
            if (cancellationToken.IsCancellationRequested || targetWindow == IntPtr.Zero || !Native.IsWindow(targetWindow))
            {
                return;
            }

            favDetails ??= Favorite.FromWindow(processDetails);

            // Failsafe to prevent rapid switching, but also allow a few changes to the window handle (to be persistent).
            // Explicit user/controller re-applications (overrideTimeout == true) always re-apply live profile changes.
            if (!overrideTimeout && processDetails != null && processDetails.MadeBorderless)
            {
                if (processDetails.MadeBorderlessAttempts > 3 || !await processDetails.WindowHasTargetableStyles().ConfigureAwait(false))
                {
                    return;
                }
            }

            if (cancellationToken.IsCancellationRequested || !Native.IsWindow(targetWindow))
            {
                return;
            }

            // Query physical DPI of the target window under PerMonitorV2 awareness
            DpiHelper.GetWindowDpi(targetWindow);

            // If no target frame was specified, assume the entire physical bounds of the window's monitor
            if (targetFrame.Width <= 0 || targetFrame.Height <= 0)
            {
                targetFrame = DpiHelper.GetPhysicalMonitorBounds(targetWindow);
            }

            var styleCurrentWindowStandard = Native.GetWindowLong(targetWindow, WindowLongIndex.Style);
            var styleCurrentWindowExtended = Native.GetWindowLong(targetWindow, WindowLongIndex.ExtendedStyle);

            // Save original state before restoring/clearing maximize/minimize so restoration matches initial window state.
            // Preserve the first pre-borderless snapshot during live profile re-application on an already-borderless window.
            if (processDetails != null && !processDetails.MadeBorderless && !processDetails.HasSavedOriginalState)
            {
                processDetails.OriginalStyleFlagsStandard = styleCurrentWindowStandard;
                processDetails.OriginalStyleFlagsExtended = styleCurrentWindowExtended;
            }

            // Clear WS_MAXIMIZE / WS_MINIMIZE via ShowWindow(Restore) before reading OriginalLocation (if minimized) and before SetWindowPos
            if ((styleCurrentWindowStandard & (WindowStyleFlags.Maximize | WindowStyleFlags.Minimize)) != 0)
            {
                Native.ShowWindow(targetWindow, WindowShowStyle.Restore);
            }

            if (processDetails != null && !processDetails.MadeBorderless && !processDetails.HasSavedOriginalState)
            {
                if (Native.GetWindowRect(targetWindow, out Native.Rect rectTemp) &&
                    rectTemp.Left > -30000 &&
                    rectTemp.Top > -30000 &&
                    rectTemp.Width > 0 &&
                    rectTemp.Height > 0)
                {
                    processDetails.OriginalLocation = new Rectangle(
                        rectTemp.Left,
                        rectTemp.Top,
                        rectTemp.Width,
                        rectTemp.Height);
                }
                processDetails.HasSavedOriginalState = true;
            }

            var styleNewWindowStandard =
                styleCurrentWindowStandard
                & ~(
                    WindowStyleFlags.Caption
                    | WindowStyleFlags.ThickFrame
                    | WindowStyleFlags.SystemMenu
                    | WindowStyleFlags.MaximizeBox
                    | WindowStyleFlags.MinimizeBox
                    | WindowStyleFlags.Maximize
                    | WindowStyleFlags.Minimize
                );

            var styleNewWindowExtended = styleCurrentWindowExtended & ~BorderlessExtendedStripMask;

            RemoveWindowMenusIfConfigured(targetWindow, favDetails);

            if (favDetails.HideWindowsTaskbar)
            {
                EnsureMainFormVisibleForTaskbarHide(frmMain);
                ToggleWindowsTaskbarVisibility(Boolstate.False);
            }

            if (favDetails.HideMouseCursor)
            {
                ToggleMouseCursorVisibility(frmMain, Boolstate.False);
            }

            bool isFullScreenTarget = favDetails.Size == FavoriteSize.FullScreen || favDetails.PositionW <= 0 || favDetails.PositionH <= 0;
            bool shouldAutoMaximize = ShouldAutoMaximize(favDetails);

            bool delayed = NeedsDelay(targetWindow);
            bool styleOrPosAccessDenied = false;

            try
            {
                if (!delayed)
                {
                    if (!ApplyBorderlessStyles(targetWindow, styleNewWindowStandard, styleNewWindowExtended, processDetails))
                    {
                        styleOrPosAccessDenied = true;
                    }

                    if (!await ApplyTargetGeometryAsync(targetWindow, targetFrame, favDetails, isFullScreenTarget, flushFrameChangedWhenNoChange: true, processDetails, cancellationToken).ConfigureAwait(false) &&
                        processDetails?.AccessDenied == true)
                    {
                        styleOrPosAccessDenied = true;
                    }

                    ApplyTopMostIfRequested(targetWindow, favDetails, includeFrameChanged: false, processDetails, ref styleOrPosAccessDenied);
                    FinalizeWindowPresentation(targetWindow, favDetails, shouldAutoMaximize, styleOrPosAccessDenied, processDetails);
                }
                else
                {
                    if (!await ApplyTargetGeometryAsync(targetWindow, targetFrame, favDetails, isFullScreenTarget, flushFrameChangedWhenNoChange: false, processDetails, cancellationToken).ConfigureAwait(false) &&
                        processDetails?.AccessDenied == true)
                    {
                        styleOrPosAccessDenied = true;
                    }

                    ApplyTopMostIfRequested(targetWindow, favDetails, includeFrameChanged: true, processDetails, ref styleOrPosAccessDenied);

                    if (!styleOrPosAccessDenied && !cancellationToken.IsCancellationRequested)
                    {
                        await TaskUtilities.WaitAndStartTaskAsync(() =>
                        {
                            if (cancellationToken.IsCancellationRequested || !Native.IsWindow(targetWindow))
                            {
                                return;
                            }

                            try
                            {
                                if (!ApplyBorderlessStyles(targetWindow, styleNewWindowStandard, styleNewWindowExtended, processDetails))
                                {
                                    styleOrPosAccessDenied = true;
                                }

                                if (!styleOrPosAccessDenied &&
                                    !TrySetWindowPos(
                                        targetWindow,
                                        IntPtr.Zero,
                                        0,
                                        0,
                                        0,
                                        0,
                                        SetWindowPosFlags.FrameChanged | SetWindowPosFlags.NoMove | SetWindowPosFlags.NoSize |
                                        SetWindowPosFlags.NoZOrder | SetWindowPosFlags.NoOwnerZOrder | SetWindowPosFlags.NoSendChanging,
                                        processDetails) &&
                                    processDetails?.AccessDenied == true)
                                {
                                    styleOrPosAccessDenied = true;
                                }

                                FinalizeWindowPresentation(targetWindow, favDetails, shouldAutoMaximize, styleOrPosAccessDenied, processDetails);
                            }
                            catch (Win32Exception ex)
                            {
                                MarkAccessDeniedIfNeeded(ex, processDetails);
                                styleOrPosAccessDenied = true;
                            }
                        }, 4, cancellationToken).ConfigureAwait(false);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Win32Exception ex)
            {
                MarkAccessDeniedIfNeeded(ex, processDetails);
                styleOrPosAccessDenied = true;
            }

            if (processDetails != null &&
                !cancellationToken.IsCancellationRequested &&
                !styleOrPosAccessDenied &&
                !processDetails.AccessDenied &&
                Native.IsWindow(targetWindow))
            {
                processDetails.MadeBorderless = true;
                processDetails.MadeBorderlessAttempts++;
            }
        }

        private static void RemoveWindowMenusIfConfigured(IntPtr targetWindow, Favorite favDetails)
        {
            if (!favDetails.RemoveMenus)
            {
                return;
            }

            var menuHandle = Native.GetMenu(targetWindow);
            if (menuHandle != IntPtr.Zero)
            {
                var menuItemCount = Native.GetMenuItemCount(menuHandle);
                for (var i = 0; i < menuItemCount; i++)
                {
                    Native.RemoveMenu(menuHandle, 0, MenuFlags.ByPosition | MenuFlags.Remove);
                }

                Native.DrawMenuBar(targetWindow);
            }
        }

        private static bool ApplyBorderlessStyles(
            IntPtr targetWindow,
            WindowStyleFlags styleNewWindowStandard,
            WindowStyleFlags styleNewWindowExtended,
            ProcessDetails processDetails)
        {
            bool denied = false;
            if (!TrySetWindowLong(targetWindow, WindowLongIndex.Style, styleNewWindowStandard, processDetails) &&
                processDetails?.AccessDenied == true)
            {
                denied = true;
            }

            if (!TrySetWindowLong(targetWindow, WindowLongIndex.ExtendedStyle, styleNewWindowExtended, processDetails) &&
                processDetails?.AccessDenied == true)
            {
                denied = true;
            }

            return !denied;
        }

        private static async Task<bool> ApplyTargetGeometryAsync(
            IntPtr targetWindow,
            Rectangle targetFrame,
            Favorite favDetails,
            bool isFullScreenTarget,
            bool flushFrameChangedWhenNoChange,
            ProcessDetails processDetails,
            CancellationToken cancellationToken)
        {
            if (favDetails.Size != FavoriteSize.NoChange)
            {
                Rectangle targetRect = isFullScreenTarget
                    ? DpiHelper.ComputeBorderlessTargetRect(
                        targetFrame,
                        favDetails.OffsetL,
                        favDetails.OffsetT,
                        favDetails.OffsetR,
                        favDetails.OffsetB)
                    : new Rectangle(
                        favDetails.PositionX,
                        favDetails.PositionY,
                        favDetails.PositionW,
                        favDetails.PositionH);

                if (targetRect.Width > 0 && targetRect.Height > 0)
                {
                    return await ApplyWindowRectMixedDpiSafeAsync(targetWindow, targetRect, processDetails, cancellationToken)
                        .ConfigureAwait(false);
                }

                return true;
            }

            if (!flushFrameChangedWhenNoChange)
            {
                return true;
            }

            return TrySetWindowPos(
                targetWindow,
                IntPtr.Zero,
                0,
                0,
                0,
                0,
                SetWindowPosFlags.FrameChanged | SetWindowPosFlags.NoMove | SetWindowPosFlags.NoSize |
                SetWindowPosFlags.NoZOrder | SetWindowPosFlags.NoOwnerZOrder | SetWindowPosFlags.NoSendChanging,
                processDetails);
        }

        public static bool ShouldAutoMaximize(Favorite favDetails)
        {
            if (favDetails == null || favDetails.Size != FavoriteSize.FullScreen || !favDetails.ShouldMaximize)
            {
                return false;
            }

            bool hasOffsets = favDetails.OffsetL != 0 ||
                              favDetails.OffsetT != 0 ||
                              favDetails.OffsetR != 0 ||
                              favDetails.OffsetB != 0;
            return !hasOffsets;
        }

        private static void ApplyTopMostIfRequested(
            IntPtr targetWindow,
            Favorite favDetails,
            bool includeFrameChanged,
            ProcessDetails processDetails,
            ref bool styleOrPosAccessDenied)
        {
            if (favDetails == null || styleOrPosAccessDenied)
            {
                return;
            }

            if (favDetails.TopMost)
            {
                SetWindowPosFlags flags = SetWindowPosFlags.ShowWindow |
                                          SetWindowPosFlags.NoMove |
                                          SetWindowPosFlags.NoSize |
                                          SetWindowPosFlags.NoSendChanging;
                if (includeFrameChanged)
                {
                    flags |= SetWindowPosFlags.FrameChanged;
                }

                if (!TrySetWindowPos(targetWindow, Native.HWND_TOPMOST, 0, 0, 0, 0, flags, processDetails) &&
                    processDetails?.AccessDenied == true)
                {
                    styleOrPosAccessDenied = true;
                }

                return;
            }

            if ((Native.GetWindowLong(targetWindow, WindowLongIndex.ExtendedStyle) & WindowStyleFlags.ExtendedTopmost) != 0)
            {
                SetWindowPosFlags flags = SetWindowPosFlags.NoActivate |
                                          SetWindowPosFlags.NoMove |
                                          SetWindowPosFlags.NoSize |
                                          SetWindowPosFlags.NoSendChanging;
                if (includeFrameChanged)
                {
                    flags |= SetWindowPosFlags.FrameChanged;
                }

                if (!TrySetWindowPos(targetWindow, Native.HWND_NOTTOPMOST, 0, 0, 0, 0, flags, processDetails) &&
                    processDetails?.AccessDenied == true)
                {
                    styleOrPosAccessDenied = true;
                }
            }
        }

        private static void FinalizeWindowPresentation(
            IntPtr targetWindow,
            Favorite favDetails,
            bool shouldAutoMaximize,
            bool styleOrPosAccessDenied,
            ProcessDetails processDetails)
        {
            if (styleOrPosAccessDenied)
            {
                return;
            }

            if (shouldAutoMaximize)
            {
                Native.ShowWindow(targetWindow, WindowShowStyle.Maximize);
            }

            if (favDetails.ClipCursor && Native.GetForegroundWindow() == targetWindow)
            {
                ApplyCursorClip(targetWindow, true, processDetails);
            }
        }

        private static void MarkAccessDeniedIfNeeded(Win32Exception ex, ProcessDetails processDetails)
        {
            if (Uac.IsAccessDeniedException(ex) && processDetails != null)
            {
                processDetails.AccessDenied = true;
                processDetails.NoAccess = true;
            }
        }

        private static bool NeedsDelay(IntPtr handle)
        {
            string className = Native.GetWindowClassName(handle);
            if (string.IsNullOrEmpty(className))
            {
                return false;
            }

            return className.IndexOf("unreal", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   string.Equals(className, "YYGameMakerYY", StringComparison.Ordinal);
        }

        public static void RestoreWindow(ProcessDetails pd)
        {
            if (pd == null || !pd.MadeBorderless || (!pd.HasSavedOriginalState && pd.OriginalStyleFlagsStandard == 0))
            {
                return;
            }

            IntPtr hwnd = pd.WindowHandle;
            if (hwnd == IntPtr.Zero || !Native.IsWindow(hwnd))
            {
                return;
            }

            bool restoreAccessDenied = false;
            try
            {
                Native.ShowWindow(hwnd, WindowShowStyle.Restore);
                if (!TrySetWindowLong(hwnd, WindowLongIndex.Style, pd.OriginalStyleFlagsStandard, pd) && pd.AccessDenied)
                {
                    restoreAccessDenied = true;
                }
                if (!TrySetWindowLong(hwnd, WindowLongIndex.ExtendedStyle, pd.OriginalStyleFlagsExtended, pd) && pd.AccessDenied)
                {
                    restoreAccessDenied = true;
                }

                bool hasOriginalLocation = pd.OriginalLocation.Width > 0 && pd.OriginalLocation.Height > 0;
                SetWindowPosFlags posFlags = SetWindowPosFlags.FrameChanged | SetWindowPosFlags.ShowWindow | SetWindowPosFlags.NoZOrder;
                if (!hasOriginalLocation)
                {
                    posFlags |= SetWindowPosFlags.NoMove | SetWindowPosFlags.NoSize;
                }

                if (!TrySetWindowPos(
                        hwnd,
                        IntPtr.Zero,
                        pd.OriginalLocation.X,
                        pd.OriginalLocation.Y,
                        pd.OriginalLocation.Width,
                        pd.OriginalLocation.Height,
                        posFlags,
                        pd) &&
                    pd.AccessDenied)
                {
                    restoreAccessDenied = true;
                }
                if (!TrySetWindowPos(hwnd, Native.HWND_NOTTOPMOST, 0, 0, 0, 0,
                        SetWindowPosFlags.NoActivate | SetWindowPosFlags.NoMove | SetWindowPosFlags.NoSize, pd) &&
                    pd.AccessDenied)
                {
                    restoreAccessDenied = true;
                }
            }
            catch (Win32Exception ex)
            {
                MarkAccessDeniedIfNeeded(ex, pd);
                restoreAccessDenied = true;
            }

            if (!restoreAccessDenied && !pd.AccessDenied)
            {
                pd.MadeBorderless = false;
                pd.MadeBorderlessAttempts = 0;
                pd.HasSavedOriginalState = false;
            }

            if (IsCursorClippedByProfile)
            {
                ReleaseCursorClip();
            }
        }

        public static void ToggleWindowsTaskbarVisibility(Boolstate forced = Boolstate.Indeterminate)
        {
            lock (_taskbarLock)
            {
                try
                {
                    var hTaskBar = Native.FindWindow("Shell_TrayWnd", null);
                    if (hTaskBar == new IntPtr(Native.INVALID_HANDLE_VALUE) || hTaskBar == IntPtr.Zero)
                    {
                        return;
                    }

                    var taskBarIsCurrentlyVisible = Native.IsWindowVisible(hTaskBar);
                    var wantToMakeWindowsTaskbarVisible = forced == Boolstate.True
                        ? true
                        : forced == Boolstate.False
                            ? false
                            : !taskBarIsCurrentlyVisible;

                    if (wantToMakeWindowsTaskbarVisible && taskBarIsCurrentlyVisible && HiddenSecondaryTaskbars.Count == 0)
                    {
                        Volatile.Write(ref WindowsTaskbarIsHidden, false);
                        return;
                    }

                    if (!wantToMakeWindowsTaskbarVisible && !taskBarIsCurrentlyVisible)
                    {
                        Volatile.Write(ref WindowsTaskbarIsHidden, true);
                        return;
                    }

                    if (!wantToMakeWindowsTaskbarVisible)
                    {
                        RegisterFailSafe();
                        OriginalScreens.Clear();
                        foreach (var monitor in DpiHelper.GetAllPhysicalMonitors())
                        {
                            OriginalScreens.Add(new OriginalScreenInfo
                            {
                                Bounds = monitor.Bounds,
                                Workarea = new Native.Rect(monitor.WorkArea)
                            });
                        }

                        HiddenSecondaryTaskbars.Clear();
                        IntPtr secondary = IntPtr.Zero;
                        while ((secondary = Native.FindWindowEx(IntPtr.Zero, secondary, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
                        {
                            if (Native.IsWindowVisible(secondary))
                            {
                                HiddenSecondaryTaskbars.Add(secondary);
                            }
                        }
                    }

                    Native.ShowWindow(hTaskBar,
                        wantToMakeWindowsTaskbarVisible ? WindowShowStyle.ShowNoActivate : WindowShowStyle.Hide);

                    foreach (IntPtr sec in HiddenSecondaryTaskbars)
                    {
                        if (sec != IntPtr.Zero && Native.IsWindow(sec))
                        {
                            Native.ShowWindow(sec,
                                wantToMakeWindowsTaskbarVisible ? WindowShowStyle.ShowNoActivate : WindowShowStyle.Hide);
                        }
                    }

                    Volatile.Write(ref WindowsTaskbarIsHidden, !wantToMakeWindowsTaskbarVisible);

                    if (wantToMakeWindowsTaskbarVisible)
                    {
                        foreach (var osi in OriginalScreens)
                        {
                            Native.SystemParametersInfo(SPI.SPI_SETWORKAREA, 0, ref osi.Workarea, SPIF.SPIF_SENDCHANGE);
                        }

                        OriginalScreens.Clear();
                        HiddenSecondaryTaskbars.Clear();
                    }
                    else
                    {
                        foreach (var osi in OriginalScreens)
                        {
                            var rect = new Native.Rect(osi.Bounds);
                            Native.SystemParametersInfo(SPI.SPI_SETWORKAREA, 0, ref rect, SPIF.SPIF_SENDCHANGE);
                        }
                    }
                }
                catch
                {
                    // Ignored
                }
            }
        }

        public static void ToggleMouseCursorVisibility(Form frmMain,
            Boolstate forced = Boolstate.Indeterminate)
        {
            lock (_cursorLock)
            {
                bool currentlyHidden = Volatile.Read(ref MouseCursorIsHidden);
                if ((forced == Boolstate.True && !currentlyHidden) ||
                    (forced == Boolstate.False && currentlyHidden))
                {
                    return;
                }

                if (forced == Boolstate.True || currentlyHidden)
                {
                    bool restored = false;
                    if (hCursorOriginal != IntPtr.Zero)
                    {
                        if (Native.SetSystemCursor(hCursorOriginal, OCR_SYSTEM_CURSORS.OCR_NORMAL))
                        {
                            restored = true;
                        }
                        else
                        {
                            Native.DestroyIcon(hCursorOriginal);
                        }

                        hCursorOriginal = IntPtr.Zero;
                    }

                    if (!restored)
                    {
                        Native.SystemParametersInfo(SPI.SPI_SETCURSORS, 0, IntPtr.Zero, SPIF.None);
                    }

                    Volatile.Write(ref MouseCursorIsHidden, false);
                    return;
                }

                string fileName = null;
                try
                {
                    RegisterFailSafe();
                    hCursorOriginal = Cursors.Default.CopyHandle();

                    if (curInvisibleCursor == null)
                    {
                        fileName = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".cur");
                        using (var fileStream = File.Open(fileName, FileMode.Create))
                        using (var ms = new MemoryStream(Resources.blank))
                        {
                            ms.WriteTo(fileStream);
                            fileStream.Flush();
                        }

                        IntPtr loadedCursor = Native.LoadCursorFromFile(fileName);
                        if (loadedCursor == IntPtr.Zero)
                        {
                            throw new InvalidOperationException("Failed to load blank cursor.");
                        }

                        curInvisibleCursor = new Cursor(loadedCursor);
                    }

                    IntPtr blankCopy = curInvisibleCursor.CopyHandle();
                    if (!Native.SetSystemCursor(blankCopy, OCR_SYSTEM_CURSORS.OCR_NORMAL))
                    {
                        Native.DestroyIcon(blankCopy);
                        throw new InvalidOperationException("Failed to set blank system cursor.");
                    }

                    Volatile.Write(ref MouseCursorIsHidden, true);
                }
                catch
                {
                    if (hCursorOriginal != IntPtr.Zero)
                    {
                        Native.DestroyIcon(hCursorOriginal);
                        hCursorOriginal = IntPtr.Zero;
                    }

                    Native.SystemParametersInfo(SPI.SPI_SETCURSORS, 0, IntPtr.Zero, SPIF.None);
                    Volatile.Write(ref MouseCursorIsHidden, false);
                }
                finally
                {
                    if (!string.IsNullOrEmpty(fileName))
                    {
                        try
                        {
                            if (File.Exists(fileName))
                            {
                                File.Delete(fileName);
                            }
                        }
                        catch
                        {
                            // Ignored
                        }
                    }
                }
            }
        }

        private class OriginalScreenInfo
        {
            public Rectangle Bounds;
            public Native.Rect Workarea;
        }
    }
}
