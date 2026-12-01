// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using BorderlessGaming.Logic.Launchers;

namespace BorderlessGaming.Services
{
    public static class IconHelper
    {
        public const int MaxCacheEntries = 256;
        public const int NegativeCacheTtlMinutes = 5;
        public const string VirtualIconHostPrefix = "https://icons.borderless.local/";

        private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        private const uint WM_GETICON = 0x007F;
        private const int ICON_BIG = 1;
        private const int ICON_SMALL2 = 2;
        private const int GCL_HICON = -14;
        private const int GCL_HICONSM = -34;

        private sealed class CacheEntry
        {
            public string Key { get; }
            public byte[] PngBytes { get; }

            public CacheEntry(string key, byte[] pngBytes)
            {
                Key = key;
                PngBytes = pngBytes;
            }
        }

        private static readonly object CacheLock = new object();
        private static readonly Dictionary<string, LinkedListNode<CacheEntry>> CacheMap =
            new Dictionary<string, LinkedListNode<CacheEntry>>(StringComparer.OrdinalIgnoreCase);
        private static readonly LinkedList<CacheEntry> CacheLru = new LinkedList<CacheEntry>();
        private static readonly Dictionary<string, DateTime> NegativeCache =
            new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

        private static readonly Lazy<byte[]> FallbackPngBytes = new Lazy<byte[]>(CreateFallbackPngBytes, true);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool QueryFullProcessImageName(
            IntPtr hProcess,
            uint dwFlags,
            StringBuilder lpExeName,
            ref uint lpdwSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SendMessageTimeout(
            IntPtr hWnd,
            uint Msg,
            IntPtr wParam,
            IntPtr lParam,
            uint fuFlags,
            uint uTimeout,
            out IntPtr lpdwResult);

        [DllImport("user32.dll", EntryPoint = "GetClassLong", SetLastError = true)]
        private static extern IntPtr GetClassLong32(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "GetClassLongPtr", SetLastError = true)]
        private static extern IntPtr GetClassLong64(IntPtr hWnd, int nIndex);

        public static int CacheCount
        {
            get
            {
                lock (CacheLock)
                {
                    return CacheMap.Count;
                }
            }
        }

        public static void ClearCache()
        {
            lock (CacheLock)
            {
                CacheMap.Clear();
                CacheLru.Clear();
                NegativeCache.Clear();
            }
        }

        private static IntPtr GetClassLongPtrSafe(IntPtr hWnd, int nIndex)
        {
            return IntPtr.Size == 8 ? GetClassLong64(hWnd, nIndex) : GetClassLong32(hWnd, nIndex);
        }

        public static string GetExecutablePath(Process process)
        {
            if (process == null)
            {
                return string.Empty;
            }

            int pid;
            try
            {
                pid = process.Id;
            }
            catch
            {
                return string.Empty;
            }

            string path = GetExecutablePathByPid(pid, out bool accessDenied);
            if (!string.IsNullOrEmpty(path) || accessDenied)
            {
                return path;
            }

            try
            {
                return process.MainModule?.FileName ?? string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        public static string GetExecutablePathByPid(int pid)
        {
            return GetExecutablePathByPid(pid, out _);
        }

        private static string GetExecutablePathByPid(int pid, out bool accessDenied)
        {
            accessDenied = false;
            if (pid <= 0)
            {
                return string.Empty;
            }

            IntPtr hProcess = IntPtr.Zero;
            try
            {
                hProcess = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
                if (hProcess == IntPtr.Zero)
                {
                    int err = Marshal.GetLastWin32Error();
                    if (err == 5)
                    {
                        accessDenied = true;
                    }
                    return string.Empty;
                }

                var sb = new StringBuilder(1024);
                uint size = (uint)sb.Capacity;
                if (QueryFullProcessImageName(hProcess, 0, sb, ref size))
                {
                    return sb.ToString();
                }
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogWarning("IconHelper", $"QueryFullProcessImageName failed for PID {pid}", ex);
            }
            finally
            {
                if (hProcess != IntPtr.Zero)
                {
                    CloseHandle(hProcess);
                }
            }

            return string.Empty;
        }

        public static string ComputeBytesIconKey(byte[] iconBytes)
        {
            if (iconBytes == null || iconBytes.Length == 0)
            {
                return "default";
            }

            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(iconBytes);
                var sb = new StringBuilder(18);
                sb.Append("b_");
                for (int i = 0; i < 8; i++)
                {
                    sb.Append(hash[i].ToString("x2"));
                }
                return sb.ToString();
            }
        }

        public static string ComputeIconKey(string exePath, IntPtr windowHandle)
        {
            if (!string.IsNullOrWhiteSpace(exePath))
            {
                string normalized = exePath.Trim().ToLowerInvariant();
                using (var sha = SHA256.Create())
                {
                    byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(normalized));
                    var sb = new StringBuilder(18);
                    sb.Append("e_");
                    for (int i = 0; i < 8; i++)
                    {
                        sb.Append(hash[i].ToString("x2"));
                    }
                    return sb.ToString();
                }
            }

            if (windowHandle != IntPtr.Zero)
            {
                return "w_" + windowHandle.ToInt64().ToString("x");
            }

            return "default";
        }

        public static bool TryGetCachedIconUrl(
            string exePath,
            IntPtr windowHandle,
            out string iconUrl,
            out bool needsBackgroundExtraction,
            string hostPrefix = VirtualIconHostPrefix)
        {
            string key = ComputeIconKey(exePath, windowHandle);
            if (key == "default")
            {
                iconUrl = hostPrefix + "default.png";
                needsBackgroundExtraction = false;
                return false;
            }

            if (TryGetIconPngBytes(key, out _))
            {
                iconUrl = hostPrefix + key + ".png";
                needsBackgroundExtraction = false;
                return true;
            }

            if (IsNegativelyCached(key))
            {
                iconUrl = hostPrefix + "default.png";
                needsBackgroundExtraction = false;
                return false;
            }

            iconUrl = hostPrefix + "default.png";
            needsBackgroundExtraction = true;
            return false;
        }

        public static string RegisterIconAndGetUrl(string exePath, IntPtr windowHandle, string hostPrefix = VirtualIconHostPrefix)
        {
            string key = ComputeIconKey(exePath, windowHandle);
            if (key == "default")
            {
                return hostPrefix + "default.png";
            }

            if (TryGetIconPngBytes(key, out _))
            {
                return hostPrefix + key + ".png";
            }

            if (IsNegativelyCached(key))
            {
                return hostPrefix + "default.png";
            }

            byte[] pngBytes = ExtractFromExeBytes(exePath) ?? ExtractFromWindowBytes(windowHandle);
            if (pngBytes != null && pngBytes.Length > 0)
            {
                PutInCache(key, pngBytes);
                return hostPrefix + key + ".png";
            }

            RecordNegativeCache(key);
            return hostPrefix + "default.png";
        }

        public static string RegisterIconBytesAndGetUrl(string exePath, byte[] iconBytes, string hostPrefix = VirtualIconHostPrefix)
        {
            string key = !string.IsNullOrWhiteSpace(exePath)
                ? ComputeIconKey(exePath, IntPtr.Zero)
                : ComputeBytesIconKey(iconBytes);
            if (key == "default")
            {
                return hostPrefix + "default.png";
            }

            if (TryGetIconPngBytes(key, out _))
            {
                return hostPrefix + key + ".png";
            }

            if (iconBytes != null && iconBytes.Length > 0)
            {
                PutInCache(key, iconBytes);
                return hostPrefix + key + ".png";
            }

            return RegisterIconAndGetUrl(exePath, IntPtr.Zero, hostPrefix);
        }

        public static void PutInCache(string iconKey, byte[] pngBytes)
        {
            if (string.IsNullOrWhiteSpace(iconKey) || pngBytes == null || pngBytes.Length == 0)
            {
                return;
            }

            lock (CacheLock)
            {
                NegativeCache.Remove(iconKey);
                if (CacheMap.TryGetValue(iconKey, out var existing))
                {
                    CacheLru.Remove(existing);
                    CacheMap.Remove(iconKey);
                }

                var node = new LinkedListNode<CacheEntry>(new CacheEntry(iconKey, pngBytes));
                CacheLru.AddFirst(node);
                CacheMap[iconKey] = node;

                while (CacheMap.Count > MaxCacheEntries && CacheLru.Last != null)
                {
                    var oldest = CacheLru.Last;
                    CacheLru.RemoveLast();
                    CacheMap.Remove(oldest.Value.Key);
                }
            }
        }

        public static bool TryGetIconPngBytes(string iconKey, out byte[] pngBytes)
        {
            pngBytes = null;
            if (string.IsNullOrWhiteSpace(iconKey))
            {
                return false;
            }

            lock (CacheLock)
            {
                if (CacheMap.TryGetValue(iconKey, out var node))
                {
                    if (!ReferenceEquals(node, CacheLru.First))
                    {
                        CacheLru.Remove(node);
                        CacheLru.AddFirst(node);
                    }
                    pngBytes = node.Value.PngBytes;
                    return true;
                }
            }

            return false;
        }

        public static bool IsNegativelyCached(string iconKey, DateTime? utcNow = null)
        {
            if (string.IsNullOrWhiteSpace(iconKey))
            {
                return false;
            }

            DateTime now = utcNow ?? DateTime.UtcNow;
            lock (CacheLock)
            {
                if (!NegativeCache.TryGetValue(iconKey, out DateTime expiresAt))
                {
                    return false;
                }

                if (expiresAt > now)
                {
                    return true;
                }

                NegativeCache.Remove(iconKey);
                return false;
            }
        }

        public static void RecordNegativeCache(string iconKey, DateTime? utcNow = null)
        {
            if (string.IsNullOrWhiteSpace(iconKey))
            {
                return;
            }

            DateTime now = utcNow ?? DateTime.UtcNow;
            DateTime expiresAt = now.AddMinutes(NegativeCacheTtlMinutes);

            lock (CacheLock)
            {
                NegativeCache[iconKey] = expiresAt;
                if (NegativeCache.Count <= MaxCacheEntries)
                {
                    return;
                }

                var expiredKeys = new List<string>();
                foreach (var kv in NegativeCache)
                {
                    if (kv.Value <= now)
                    {
                        expiredKeys.Add(kv.Key);
                    }
                }
                foreach (string expired in expiredKeys)
                {
                    NegativeCache.Remove(expired);
                }

                while (NegativeCache.Count > MaxCacheEntries)
                {
                    string oldestKey = null;
                    DateTime oldestExpiry = DateTime.MaxValue;
                    foreach (var kv in NegativeCache)
                    {
                        if (kv.Value < oldestExpiry)
                        {
                            oldestExpiry = kv.Value;
                            oldestKey = kv.Key;
                        }
                    }

                    if (oldestKey == null)
                    {
                        break;
                    }
                    NegativeCache.Remove(oldestKey);
                }
            }
        }

        public static byte[] GetFallbackPngBytes()
        {
            return FallbackPngBytes.Value;
        }

        private static byte[] ExtractFromExeBytes(string exePath)
        {
            return LauncherIconUtility.TryExtractIconPngBytes(exePath);
        }

        private static byte[] ExtractFromWindowBytes(IntPtr hWnd)
        {
            if (hWnd == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                IntPtr hIcon = IntPtr.Zero;
                SendMessageTimeout(hWnd, WM_GETICON, new IntPtr(ICON_BIG), IntPtr.Zero, 2, 100, out hIcon);
                if (hIcon == IntPtr.Zero)
                {
                    SendMessageTimeout(hWnd, WM_GETICON, new IntPtr(ICON_SMALL2), IntPtr.Zero, 2, 100, out hIcon);
                }
                if (hIcon == IntPtr.Zero)
                {
                    hIcon = GetClassLongPtrSafe(hWnd, GCL_HICON);
                }
                if (hIcon == IntPtr.Zero)
                {
                    hIcon = GetClassLongPtrSafe(hWnd, GCL_HICONSM);
                }

                if (hIcon == IntPtr.Zero)
                {
                    return null;
                }

                using (var icon = Icon.FromHandle(hIcon))
                {
                    return IconToPngBytes(icon);
                }
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogWarning("IconHelper", "Failed extracting window icon", ex);
                return null;
            }
        }

        private static byte[] IconToPngBytes(Icon icon)
        {
            return LauncherIconUtility.RenderIconToPngBytes(icon);
        }

        private static byte[] CreateFallbackPngBytes()
        {
            using (var bmp = new Bitmap(32, 32, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);

                    using (var path = CreateRoundedRectPath(new RectangleF(2.5f, 4.5f, 27f, 23f), 4f))
                    using (var fill = new SolidBrush(Color.FromArgb(0x1A, 0x14, 0x16)))
                    using (var border = new Pen(Color.FromArgb(0x5A, 0x22, 0x24), 1.5f))
                    {
                        g.FillPath(fill, path);
                        using (var headerClip = new Region(path))
                        {
                            headerClip.Intersect(new RectangleF(2.5f, 4.5f, 27f, 6.5f));
                            using (var headerBrush = new SolidBrush(Color.FromArgb(0x2C, 0x16, 0x18)))
                            {
                                g.FillRegion(headerBrush, headerClip);
                            }
                        }
                        g.DrawPath(border, path);
                    }
                }

                using (var ms = new MemoryStream())
                {
                    bmp.Save(ms, ImageFormat.Png);
                    return ms.ToArray();
                }
            }
        }

        private static GraphicsPath CreateRoundedRectPath(RectangleF bounds, float radius)
        {
            float d = radius * 2f;
            var path = new GraphicsPath();
            path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}
