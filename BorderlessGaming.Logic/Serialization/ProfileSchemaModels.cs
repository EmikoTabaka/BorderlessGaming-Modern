// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace BorderlessGaming.Logic.Serialization
{
    public sealed class ProfileBundleDocument
    {
        [JsonPropertyName("schemaVersion")]
        public int SchemaVersion { get; set; }

        [JsonPropertyName("exportedAtUtc")]
        public string ExportedAtUtc { get; set; }

        [JsonPropertyName("profiles")]
        public List<SerializedGameProfile> Profiles { get; set; } = new List<SerializedGameProfile>();
    }

    public sealed class SerializedGameProfile
    {
        [JsonPropertyName("title")]
        public string Title { get; set; }

        [JsonPropertyName("steamAppId")]
        public int? SteamAppId { get; set; }

        [JsonPropertyName("executableName")]
        public string ExecutableName { get; set; }

        [JsonPropertyName("executablePath")]
        public string ExecutablePath { get; set; }

        [JsonPropertyName("enabled")]
        public bool Enabled { get; set; } = true;

        [JsonPropertyName("enableBorderless")]
        public bool EnableBorderless { get; set; } = true;

        [JsonPropertyName("sizePositionMode")]
        public string SizePositionMode { get; set; } = "FullScreen";

        [JsonPropertyName("useCurrentMonitor")]
        public bool UseCurrentMonitor { get; set; } = true;

        [JsonPropertyName("targetMonitor")]
        public string TargetMonitor { get; set; } = string.Empty;

        [JsonPropertyName("advancedOptions")]
        public SerializedAdvancedOptions AdvancedOptions { get; set; } = new SerializedAdvancedOptions();

        [JsonPropertyName("borderlessDelaySeconds")]
        public int BorderlessDelaySeconds { get; set; } = 7;

        [JsonPropertyName("matchType")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string MatchType { get; set; }

        [JsonPropertyName("searchText")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string SearchText { get; set; }

        [JsonPropertyName("customBounds")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public SerializedRect CustomBounds { get; set; }

        [JsonPropertyName("offsets")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public SerializedOffsets Offsets { get; set; }

        [JsonPropertyName("preventDisplaySleep")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? PreventDisplaySleep { get; set; }

        [JsonPropertyName("processPriority")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string ProcessPriority { get; set; }
    }

    public sealed class SerializedAdvancedOptions
    {
        [JsonPropertyName("removeMenus")]
        public bool RemoveMenus { get; set; }

        [JsonPropertyName("hideTaskbar")]
        public bool HideTaskbar { get; set; }

        [JsonPropertyName("clipCursor")]
        public bool ClipCursor { get; set; }

        [JsonPropertyName("alwaysOnTop")]
        public bool AlwaysOnTop { get; set; }

        [JsonPropertyName("hideMouseCursor")]
        public bool HideMouseCursor { get; set; }

        [JsonPropertyName("muteInBackground")]
        public bool MuteInBackground { get; set; }

        [JsonPropertyName("preventDisplaySleep")]
        public bool PreventDisplaySleep { get; set; } = true;

        [JsonPropertyName("processPriority")]
        public string ProcessPriority { get; set; } = "Normal";
    }

    public sealed class SerializedRect
    {
        [JsonPropertyName("x")]
        public int X { get; set; }

        [JsonPropertyName("y")]
        public int Y { get; set; }

        [JsonPropertyName("width")]
        public int Width { get; set; }

        [JsonPropertyName("height")]
        public int Height { get; set; }
    }

    public sealed class SerializedOffsets
    {
        [JsonPropertyName("left")]
        public int Left { get; set; }

        [JsonPropertyName("top")]
        public int Top { get; set; }

        [JsonPropertyName("right")]
        public int Right { get; set; }

        [JsonPropertyName("bottom")]
        public int Bottom { get; set; }
    }
}
