// Copyright (c) AndrewMD5; Modified in 2026 by EmikoTabaka — Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.ComponentModel;

namespace BorderlessGaming.Logic.Windows
{
    public enum Boolstate
    {
        True,
        False,
        Indeterminate
    }

    [Flags]
    public enum WindowStyleFlags : uint
    {
        Overlapped = 0x00000000,
        Popup = 0x80000000,
        Child = 0x40000000,
        Minimize = 0x20000000,
        Visible = 0x10000000,
        Disabled = 0x08000000,
        ClipSiblings = 0x04000000,
        ClipChildren = 0x02000000,
        Maximize = 0x01000000,
        Border = 0x00800000,
        DialogFrame = 0x00400000,
        Vscroll = 0x00200000,
        Hscroll = 0x00100000,
        SystemMenu = 0x00080000,
        ThickFrame = 0x00040000,
        Group = 0x00020000,
        Tabstop = 0x00010000,

        MinimizeBox = 0x00020000,
        MaximizeBox = 0x00010000,

        Caption = Border | DialogFrame,
        Tiled = Overlapped,
        Iconic = Minimize,
        SizeBox = ThickFrame,
        TiledWindow = Overlapped,

        OverlappedWindow = Overlapped | Caption | SystemMenu | ThickFrame | MinimizeBox | MaximizeBox,
        ChildWindow = Child,

        ExtendedDlgModalFrame = 0x00000001,
        ExtendedNoParentNotify = 0x00000004,
        ExtendedTopmost = 0x00000008,
        ExtendedAcceptFiles = 0x00000010,
        ExtendedTransparent = 0x00000020,
        ExtendedMDIChild = 0x00000040,
        ExtendedToolWindow = 0x00000080,
        ExtendedWindowEdge = 0x00000100,
        ExtendedClientEdge = 0x00000200,
        ExtendedContextHelp = 0x00000400,
        ExtendedRight = 0x00001000,
        ExtendedLeft = 0x00000000,
        ExtendedRTLReading = 0x00002000,
        ExtendedLTRReading = 0x00000000,
        ExtendedLeftScrollbar = 0x00004000,
        ExtendedRightScrollbar = 0x00000000,
        ExtendedControlParent = 0x00010000,
        ExtendedStaticEdge = 0x00020000,
        ExtendedAppWindow = 0x00040000,
        ExtendedOverlappedWindow = ExtendedWindowEdge | ExtendedClientEdge,
        ExtendedPaletteWindow = ExtendedWindowEdge | ExtendedToolWindow | ExtendedTopmost,
        ExtendedLayered = 0x00080000,
        ExtendedNoinheritLayout = 0x00100000,
        ExtendedLayoutRTL = 0x00400000,
        ExtendedComposited = 0x02000000,
        ExtendedNoActivate = 0x08000000
    }

    [Flags]
    public enum SetWindowPosFlags
    {
        AsyncWindowPos = 0x4000,
        DeferBase = 0x2000,
        DrawFrame = 0x0020,
        FrameChanged = 0x0020,
        HideWindow = 0x0080,
        NoActivate = 0x0010,
        NoCopyBits = 0x0100,
        NoMove = 0x0002,
        NoOwnerZOrder = 0x0200,
        NoReDraw = 0x0008,
        NoRePosition = 0x0200,
        NoSendChanging = 0x0400,
        NoSize = 0x0001,
        NoZOrder = 0x0004,
        ShowWindow = 0x0040
    }

    [Flags]
    public enum MenuFlags
    {
        ByPosition = 0x00000400,
        Remove = 0x00001000
    }

    public enum WindowLongIndex
    {
        ExtendedStyle = -20,
        HandleInstance = -6,
        HandleParent = -8,
        Identifier = -12,
        Style = -16,
        UserData = -21,
        WindowProc = -4
    }

    /// <summary>
    ///     Enumeration of the different ways of showing a window using ShowWindow
    /// </summary>
    public enum WindowShowStyle : uint
    {
        Hide = 0,
        ShowNormal = 1,
        ShowMinimized = 2,
        ShowMaximized = 3,
        Maximize = 3,
        ShowNormalNoActivate = 4,
        Show = 5,
        Minimize = 6,
        ShowMinNoActivate = 7,
        ShowNoActivate = 8,
        Restore = 9,
        ShowDefault = 10,
        ForceMinimized = 11
    }

    [Description("SPI_(System-wide parameter - Used in SystemParametersInfo function)")]
    public enum SPI : uint
    {
        /// <summary>
        ///     Sets the size of the work area.
        /// </summary>
        SPI_SETWORKAREA = 0x002F,

        /// <summary>
        ///     Reloads the system cursors. Set the uiParam parameter to zero and the pvParam parameter to null.
        /// </summary>
        SPI_SETCURSORS = 0x0057
    }

    [Flags]
    public enum SPIF
    {
        None = 0x00,
        SPIF_UPDATEINIFILE = 0x01,
        SPIF_SENDCHANGE = 0x02,
        SPIF_SENDWININICHANGE = 0x02
    }

    public enum OCR_SYSTEM_CURSORS : uint
    {
        OCR_NORMAL = 32512
    }

    public enum GetAncestorFlags
    {
        GetParent = 1,
        GetRoot = 2,
        GetRootOwner = 3
    }
}
