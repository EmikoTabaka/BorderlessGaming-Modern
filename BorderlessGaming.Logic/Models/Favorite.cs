// Copyright (c) AndrewMD5; Modified in 2026 by EmikoTabaka — Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.ComponentModel;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace BorderlessGaming.Logic.Models
{
    public enum FavoriteSize
    {
        FullScreen = 0,
        SpecificSize = 1,
        NoChange = 2
    }

    public enum FavoriteType
    {
        Process = 0,
        Title = 1,
        Regex = 2
    }

    public class Favorite
    {
        private string _cachedRegexPattern;
        private Regex _cachedRegex;

        public string Id { get; set; } = Guid.NewGuid().ToString("N");

        [DefaultValue(FavoriteType.Process)]
        public FavoriteType Type { get; set; } = FavoriteType.Process;

        [DefaultValue(FavoriteSize.FullScreen)]
        public FavoriteSize Size { get; set; } = FavoriteSize.FullScreen;

        [DefaultValue("")]
        public string SearchText { get; set; } = "";

        public PRectangle FavScreen { get; set; }

        public int OffsetL { get; set; }

        public int OffsetT { get; set; }

        public int OffsetR { get; set; }

        public int OffsetB { get; set; }

        [DefaultValue(true)]
        public bool ShouldMaximize { get; set; } = true;

        public int PositionX { get; set; }

        public int PositionY { get; set; }

        public int PositionW { get; set; }

        public int PositionH { get; set; }

        public bool RemoveMenus { get; set; }

        public bool TopMost { get; set; }

        public bool HideWindowsTaskbar { get; set; }

        public bool HideMouseCursor { get; set; }

        public bool DelayBorderless { get; set; }

        public bool MuteInBackground { get; set; }

        [DefaultValue(true)]
        public bool IsEnabled { get; set; } = true;

        [DefaultValue(true)]
        public bool BorderlessMode { get; set; } = true;

        public bool ClipCursor { get; set; }

        public int DelaySeconds { get; set; }

        [DefaultValue("")]
        public string DisplayName { get; set; } = "";

        public int SteamAppId { get; set; }

        [DefaultValue("")]
        public string ExecutablePath { get; set; } = "";

        [DefaultValue(true)]
        public bool PreventDisplaySleep { get; set; } = true;

        [DefaultValue("Normal")]
        public string ProcessPriority { get; set; } = "Normal";


        /// <summary>
        ///     Return a string representation of the favorite
        /// </summary>
        /// <returns></returns>
        public override string ToString()
        {
            var max = ShouldMaximize ? "[Max]" : string.Empty;
            var mode = Size == FavoriteSize.NoChange ? "[NoSize]" : string.Empty;
            var top = TopMost ? "[Top]" : string.Empty;
            var menus = RemoveMenus ? "[NoMenu]" : string.Empty;
            var taskbar = HideWindowsTaskbar ? "[NoTaskbar]" : string.Empty;
            var mouse = HideMouseCursor ? "[NoMouse]" : string.Empty;
            var delay = DelayBorderless ? "[Delay]" : string.Empty;
            var muted = MuteInBackground ? "[Muted]" : string.Empty;
            var offset = string.Empty;
            var position = string.Empty;
            if (OffsetL != 0 || OffsetR != 0 || OffsetT != 0 || OffsetB != 0)
            {
                offset = $"[{OffsetL}L,{OffsetR}R,{OffsetT}T,{OffsetB}B]";
            }
            if (PositionX != 0 || PositionY != 0 || PositionW != 0 || PositionH != 0)
            {
                position = $"[{PositionX}x{PositionY}-{PositionX + PositionW}x{PositionY + PositionH}]";
            }
            return $"{SearchText} [{Type}] {max}{muted}{mode}{top}{menus}{taskbar}{mouse}{delay}{offset}{position}";
        }

        public bool Matches(ProcessDetails pd)
        {
            if (pd == null)
            {
                return false;
            }
            return Matches(pd.BinaryName, pd.WindowTitle);
        }

        public bool Matches(string binaryName, string windowTitle)
        {
            if (string.IsNullOrWhiteSpace(SearchText))
            {
                return false;
            }

            switch (Type)
            {
                case FavoriteType.Process:
                {
                    if (string.IsNullOrWhiteSpace(binaryName))
                    {
                        return false;
                    }
                    string target = NormalizeExeName(SearchText);
                    string actual = NormalizeExeName(binaryName);
                    return string.Equals(actual, target, StringComparison.OrdinalIgnoreCase);
                }
                case FavoriteType.Title:
                    return !string.IsNullOrEmpty(windowTitle) &&
                           string.Equals(windowTitle.Trim(), SearchText.Trim(), StringComparison.OrdinalIgnoreCase);
                case FavoriteType.Regex:
                    if (string.IsNullOrEmpty(windowTitle))
                    {
                        return false;
                    }
                    try
                    {
                        Regex compiled = GetOrCompileRegex(SearchText);
                        return compiled != null && compiled.IsMatch(windowTitle);
                    }
                    catch (ArgumentException)
                    {
                        return false;
                    }
                    catch (RegexMatchTimeoutException)
                    {
                        return false;
                    }
                default:
                    return false;
            }
        }

        private Regex GetOrCompileRegex(string pattern)
        {
            if (string.IsNullOrEmpty(pattern))
            {
                return null;
            }

            Regex cached = _cachedRegex;
            if (cached != null && string.Equals(_cachedRegexPattern, pattern, StringComparison.Ordinal))
            {
                return cached;
            }

            var compiled = new Regex(pattern, RegexOptions.None, TimeSpan.FromMilliseconds(100));
            _cachedRegexPattern = pattern;
            _cachedRegex = compiled;
            return compiled;
        }

        private static string NormalizeExeName(string value)
        {
            string trimmed = value.Trim();
            if (trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                return trimmed.Substring(0, trimmed.Length - 4);
            }
            return trimmed;
        }

        public static Favorite FromWindow(ProcessDetails pd)
        {
            return new Favorite { SearchText = pd?.BinaryName ?? string.Empty };
        }

        [JsonIgnore]
        public bool IsRunning { get; set; }

        [JsonIgnore]
        public int RunningId { get; set; }
    }
}