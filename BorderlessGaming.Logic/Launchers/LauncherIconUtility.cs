// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace BorderlessGaming.Logic.Launchers
{
    /// <summary>
    /// Shared path normalization and 32x32 PNG icon extraction helpers used by launcher scanners and UI services.
    /// </summary>
    public static class LauncherIconUtility
    {
        public const int DefaultIconSize = 32;

        public static string NormalizePathSafe(string path, bool nullOnEmptyOrInvalid = false)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return nullOnEmptyOrInvalid ? null : string.Empty;
            }

            string trimmed = path.Trim().Trim('"');
            if (trimmed.Length == 0)
            {
                return nullOnEmptyOrInvalid ? null : string.Empty;
            }

            try
            {
                string unified = trimmed.Replace('/', Path.DirectorySeparatorChar);
                string fullPath = Path.GetFullPath(unified);
                string root = Path.GetPathRoot(fullPath) ?? string.Empty;
                if (fullPath.Length > root.Length)
                {
                    fullPath = fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                }

                return fullPath;
            }
            catch
            {
                return nullOnEmptyOrInvalid ? null : trimmed;
            }
        }

        public static byte[] TryExtractIconPngBytes(string executablePath, int size = DefaultIconSize)
        {
            if (size <= 0 || string.IsNullOrWhiteSpace(executablePath) || !File.Exists(executablePath))
            {
                return null;
            }

            try
            {
                using (Icon icon = Icon.ExtractAssociatedIcon(executablePath))
                {
                    return RenderIconToPngBytes(icon, size);
                }
            }
            catch
            {
                return null;
            }
        }

        public static byte[] RenderIconToPngBytes(Icon icon, int size = DefaultIconSize)
        {
            if (icon == null || size <= 0)
            {
                return null;
            }

            using (Bitmap srcBitmap = icon.ToBitmap())
            using (Bitmap destBitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(destBitmap))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.SmoothingMode = SmoothingMode.HighQuality;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.Clear(Color.Transparent);
                    g.DrawImage(srcBitmap, new Rectangle(0, 0, size, size));
                }

                using (var ms = new MemoryStream())
                {
                    destBitmap.Save(ms, ImageFormat.Png);
                    return ms.ToArray();
                }
            }
        }
    }
}
