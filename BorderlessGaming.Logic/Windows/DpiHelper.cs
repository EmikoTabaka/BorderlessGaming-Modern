// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;

namespace BorderlessGaming.Logic.Windows
{
    public class PhysicalMonitorInfo
    {
        public string DeviceName { get; set; }
        public Rectangle Bounds { get; set; }
        public Rectangle WorkArea { get; set; }
        public bool IsPrimary { get; set; }
        public uint DpiX { get; set; }
        public uint DpiY { get; set; }
        public int ScalePercent => DpiX > 0 ? (int)Math.Round(DpiX / 96.0 * 100.0) : 100;
    }

    public static class DpiHelper
    {
        private const int MDT_EFFECTIVE_DPI = 0;
        private const uint MONITOR_DEFAULTTONEAREST = 2;
        private const uint MONITORINFOF_PRIMARY = 1;

        private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, ref Native.Rect lprcMonitor, IntPtr dwData);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct MONITORINFOEX
        {
            public int cbSize;
            public Native.Rect rcMonitor;
            public Native.Rect rcWork;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string szDevice;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint GetDpiForWindow(IntPtr hwnd);

        [DllImport("shcore.dll")]
        private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromPoint(Native.POINTAPI pt, uint dwFlags);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFOEX lpmi);

        public static uint GetWindowDpi(IntPtr hwnd)
        {
            if (hwnd != IntPtr.Zero)
            {
                try
                {
                    uint dpi = GetDpiForWindow(hwnd);
                    if (dpi > 0)
                    {
                        return dpi;
                    }
                }
                catch
                {
                    // Fallback to monitor DPI
                }

                try
                {
                    IntPtr hMonitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
                    if (hMonitor != IntPtr.Zero && GetDpiForMonitor(hMonitor, MDT_EFFECTIVE_DPI, out uint dpiX, out _) == 0 && dpiX > 0)
                    {
                        return dpiX;
                    }
                }
                catch
                {
                    // Ignore
                }
            }

            return 96u;
        }

        public static int ScaleLogicalToPhysical(int logicalPixels, uint dpi)
        {
            uint effectiveDpi = dpi > 0 ? dpi : 96u;
            return (int)Math.Round(logicalPixels * effectiveDpi / 96.0);
        }

        public static int ScalePhysicalToLogical(int physicalPixels, uint dpi)
        {
            uint effectiveDpi = dpi > 0 ? dpi : 96u;
            return (int)Math.Round(physicalPixels * 96.0 / effectiveDpi);
        }

        public static Rectangle ComputeVirtualDesktopBounds(IEnumerable<PhysicalMonitorInfo> monitors)
        {
            if (monitors == null)
            {
                return Rectangle.Empty;
            }

            Rectangle rect = Rectangle.Empty;
            foreach (var mon in monitors)
            {
                if (mon == null || mon.Bounds.Width <= 0 || mon.Bounds.Height <= 0)
                {
                    continue;
                }

                rect = rect.IsEmpty
                    ? mon.Bounds
                    : global::BorderlessGaming.Logic.System.Tools.GetContainingRectangle(rect, mon.Bounds);
            }
            return rect;
        }

        public static Rectangle ComputeBorderlessTargetRect(
            Rectangle monitorBounds,
            int offsetL,
            int offsetT,
            int offsetR,
            int offsetB)
        {
            return new Rectangle(
                monitorBounds.X + offsetL,
                monitorBounds.Y + offsetT,
                Math.Max(0, monitorBounds.Width - offsetL + offsetR),
                Math.Max(0, monitorBounds.Height - offsetT + offsetB));
        }

        public static List<PhysicalMonitorInfo> OrderMonitorsDeterministically(IEnumerable<PhysicalMonitorInfo> monitors)
        {
            if (monitors == null)
            {
                return new List<PhysicalMonitorInfo>();
            }

            return monitors
                .Where(m => m != null && m.Bounds.Width > 0 && m.Bounds.Height > 0)
                .OrderBy(m => m.Bounds.Left)
                .ThenBy(m => m.Bounds.Top)
                .ThenBy(m => m.DeviceName ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public static PhysicalMonitorInfo GetNextMonitorForWindowRect(
            Rectangle windowRect,
            IEnumerable<PhysicalMonitorInfo> monitors)
        {
            List<PhysicalMonitorInfo> ordered = OrderMonitorsDeterministically(monitors);
            if (ordered.Count < 2)
            {
                return null;
            }

            int centerX = windowRect.Left + (windowRect.Width / 2);
            int centerY = windowRect.Top + (windowRect.Height / 2);
            var centerPoint = new Point(centerX, centerY);

            int currentIndex = ordered.FindIndex(m => m.Bounds.Contains(centerPoint));
            if (currentIndex < 0)
            {
                double bestDistanceSq = double.MaxValue;
                currentIndex = 0;
                for (int i = 0; i < ordered.Count; i++)
                {
                    Rectangle b = ordered[i].Bounds;
                    int monCenterX = b.Left + (b.Width / 2);
                    int monCenterY = b.Top + (b.Height / 2);
                    double dx = centerX - monCenterX;
                    double dy = centerY - monCenterY;
                    double distSq = (dx * dx) + (dy * dy);
                    if (distSq < bestDistanceSq)
                    {
                        bestDistanceSq = distSq;
                        currentIndex = i;
                    }
                }
            }

            int nextIndex = (currentIndex + 1) % ordered.Count;
            return ordered[nextIndex];
        }

        public static Rectangle GetPhysicalMonitorBounds(IntPtr hwnd)
        {
            try
            {
                IntPtr hMonitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
                if (hMonitor != IntPtr.Zero)
                {
                    var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf(typeof(MONITORINFOEX)) };
                    if (GetMonitorInfo(hMonitor, ref mi))
                    {
                        return mi.rcMonitor;
                    }
                }
            }
            catch
            {
                // Fallback below
            }

            var monitors = GetAllPhysicalMonitors();
            var primary = monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors.FirstOrDefault();
            return primary != null ? primary.Bounds : Rectangle.Empty;
        }

        public static Rectangle GetPhysicalMonitorWorkArea(IntPtr hwnd)
        {
            try
            {
                IntPtr hMonitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
                if (hMonitor != IntPtr.Zero)
                {
                    var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf(typeof(MONITORINFOEX)) };
                    if (GetMonitorInfo(hMonitor, ref mi))
                    {
                        return mi.rcWork;
                    }
                }
            }
            catch
            {
                // Fallback below
            }

            var monitors = GetAllPhysicalMonitors();
            var primary = monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors.FirstOrDefault();
            return primary != null ? primary.WorkArea : Rectangle.Empty;
        }

        public static uint GetMonitorDpiAtPoint(Point pt)
        {
            try
            {
                IntPtr hMonitor = MonitorFromPoint(new Native.POINTAPI { X = pt.X, Y = pt.Y }, MONITOR_DEFAULTTONEAREST);
                if (hMonitor != IntPtr.Zero &&
                    GetDpiForMonitor(hMonitor, MDT_EFFECTIVE_DPI, out uint dpiX, out _) == 0 &&
                    dpiX > 0)
                {
                    return dpiX;
                }
            }
            catch
            {
                // Fallback below
            }

            return 96u;
        }

        public static Rectangle GetPhysicalMonitorBoundsAtPoint(Point pt)
        {
            try
            {
                IntPtr hMonitor = MonitorFromPoint(new Native.POINTAPI { X = pt.X, Y = pt.Y }, MONITOR_DEFAULTTONEAREST);
                if (hMonitor != IntPtr.Zero)
                {
                    var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf(typeof(MONITORINFOEX)) };
                    if (GetMonitorInfo(hMonitor, ref mi))
                    {
                        return mi.rcMonitor;
                    }
                }
            }
            catch
            {
                // Fallback below
            }

            var monitors = GetAllPhysicalMonitors();
            var primary = monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors.FirstOrDefault();
            return primary != null ? primary.Bounds : Rectangle.Empty;
        }

        public static List<PhysicalMonitorInfo> GetAllPhysicalMonitors()
        {
            var result = new List<PhysicalMonitorInfo>();

            MonitorEnumProc proc = (IntPtr hMonitor, IntPtr hdcMonitor, ref Native.Rect lprcMonitor, IntPtr dwData) =>
            {
                try
                {
                    var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf(typeof(MONITORINFOEX)) };
                    if (GetMonitorInfo(hMonitor, ref mi))
                    {
                        uint dpiX = 96;
                        uint dpiY = 96;
                        try
                        {
                            if (GetDpiForMonitor(hMonitor, MDT_EFFECTIVE_DPI, out uint dx, out uint dy) == 0 && dx > 0)
                            {
                                dpiX = dx;
                                dpiY = dy > 0 ? dy : dx;
                            }
                        }
                        catch
                        {
                            dpiX = 96;
                            dpiY = 96;
                        }

                        result.Add(new PhysicalMonitorInfo
                        {
                            DeviceName = mi.szDevice ?? string.Empty,
                            Bounds = mi.rcMonitor,
                            WorkArea = mi.rcWork,
                            IsPrimary = (mi.dwFlags & MONITORINFOF_PRIMARY) != 0,
                            DpiX = dpiX,
                            DpiY = dpiY
                        });
                    }
                }
                catch
                {
                    // Skip defective monitor entry
                }
                return true;
            };

            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, proc, IntPtr.Zero);
            GC.KeepAlive(proc);
            return result;
        }

        public static Rectangle GetPhysicalWindowRect(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero)
            {
                return Rectangle.Empty;
            }
            if (Native.GetWindowRect(hwnd, out Native.Rect rect))
            {
                return rect;
            }
            return Rectangle.Empty;
        }

        public static Rectangle GetPhysicalWindowClientRect(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero || !Native.IsWindow(hwnd) || Native.IsIconic(hwnd))
            {
                return Rectangle.Empty;
            }

            var client = new Native.Rect();
            if (Native.GetClientRect(hwnd, ref client))
            {
                int w = client.Right - client.Left;
                int h = client.Bottom - client.Top;
                if (w > 0 && h > 0)
                {
                    var topLeft = new Native.POINTAPI { X = client.Left, Y = client.Top };
                    if (Native.ClientToScreen(hwnd, ref topLeft) &&
                        topLeft.X > -32000 &&
                        topLeft.Y > -32000)
                    {
                        return new Rectangle(topLeft.X, topLeft.Y, w, h);
                    }
                }
            }

            Rectangle winRect = GetPhysicalWindowRect(hwnd);
            if (winRect.X <= -32000 || winRect.Y <= -32000 || winRect.Width <= 0 || winRect.Height <= 0)
            {
                return Rectangle.Empty;
            }

            return winRect;
        }
    }
}
