// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System.Collections.Generic;

namespace BorderlessGaming.Services
{
    public class ProcessItemDto
    {
        public string hwnd { get; set; }
        public int pid { get; set; }
        public string title { get; set; }
        public string binaryName { get; set; }
        public string exePath { get; set; }
        public string iconUrl { get; set; }
        public bool madeBorderless { get; set; }
        public bool isElevated { get; set; }
        public bool requiresAdmin { get; set; }
    }

    public class ProfileDto
    {
        public string key { get; set; }
        public string displayName { get; set; }
        public string searchText { get; set; }
        public string matchType { get; set; }
        public bool isEnabled { get; set; }
        public bool borderlessMode { get; set; }
        public string sizeMode { get; set; }
        public bool useCurrentMonitor { get; set; }
        public string targetMonitorId { get; set; }
        public int posX { get; set; }
        public int posY { get; set; }
        public int posW { get; set; }
        public int posH { get; set; }
        public int offsetL { get; set; }
        public int offsetT { get; set; }
        public int offsetR { get; set; }
        public int offsetB { get; set; }
        public bool removeMenus { get; set; }
        public bool topMost { get; set; }
        public bool hideWindowsTaskbar { get; set; }
        public bool hideMouseCursor { get; set; }
        public bool clipCursor { get; set; }
        public bool muteInBackground { get; set; }
        public bool preventDisplaySleep { get; set; } = true;
        public string processPriority { get; set; } = "Normal";
        public int delaySeconds { get; set; }
    }

    public class SteamExecutableCandidateDto
    {
        public string path { get; set; }
        public string fileName { get; set; }
    }

    public class DiscoveredGameDto
    {
        public string id { get; set; }
        public string appId { get; set; }
        public string title { get; set; }
        public string launcher { get; set; }
        public string executablePath { get; set; }
        public string executableName { get; set; }
        public List<SteamExecutableCandidateDto> executableCandidates { get; set; }
        public string iconUrl { get; set; }
        public bool hasProfile { get; set; }
    }

    public class EnabledLaunchersDto
    {
        public bool steam { get; set; } = true;
        public bool epicGames { get; set; } = true;
        public bool gogGalaxy { get; set; } = true;
        public bool xboxGamePass { get; set; } = true;
    }

    public class UpdateInfoDto
    {
        public string currentVersion { get; set; }
        public string latestVersion { get; set; }
        public string releaseUrl { get; set; }
        public string lastUpdateCheckUtc { get; set; }
        public string status { get; set; }
        public bool isUpdateAvailable { get; set; }
        public bool checkForUpdatesAutomatically { get; set; }
    }

    public class ProfileImportResponseDto
    {
        public bool cancelled { get; set; }
        public int importedCount { get; set; }
        public int candidateCount { get; set; }
        public bool hasConflicts { get; set; }
        public List<string> conflictNames { get; set; }
        public List<ProfileDto> profiles { get; set; }
        public List<string> errors { get; set; }
        public List<string> warnings { get; set; }
    }

    public class PickImportFileDto
    {
        public string name { get; set; }
        public string json { get; set; }
    }

    public class PickImportFilesResponseDto
    {
        public bool cancelled { get; set; }
        public List<PickImportFileDto> files { get; set; }
        public List<string> errors { get; set; }
    }

    public class MonitorDto
    {
        public string id { get; set; }
        public string label { get; set; }
    }

    public class AppSettingsDto
    {
        public bool runOnStartup { get; set; }
        public bool startMinimized { get; set; }
        public bool closeToTray { get; set; }
        public bool hideBalloonTips { get; set; }
        public bool slowWindowDetection { get; set; }
        public bool viewAllProcessDetails { get; set; }
        public bool autoHandleFavorites { get; set; }
    }

    public class HotkeyBindingDto
    {
        public uint modifiers { get; set; }
        public uint virtualKey { get; set; }
        public string display { get; set; }
        public bool isBound { get; set; }
    }

    public class HotkeyUpdateResponseDto
    {
        public bool ok { get; set; }
        public string errorCode { get; set; }
        public string conflictingAction { get; set; }
        public Dictionary<string, HotkeyBindingDto> hotkeys { get; set; }
    }

    public class LanguageInfoDto
    {
        public string code { get; set; }
        public string name { get; set; }
        public string locale { get; set; }
        public bool isUserOverride { get; set; }
    }

    public class AppStateDto
    {
        public string versionString { get; set; }
        public bool isAppElevated { get; set; }
        public bool isMaximized { get; set; }
        public string language { get; set; }
        public string languageLocale { get; set; }
        public List<LanguageInfoDto> availableLanguages { get; set; }
        public Dictionary<string, string> translations { get; set; }
        public Dictionary<string, HotkeyBindingDto> hotkeys { get; set; }
        public UpdateInfoDto updateInfo { get; set; }
        public EnabledLaunchersDto enabledLaunchers { get; set; }
        public List<ProcessItemDto> processes { get; set; }
        public List<ProfileDto> profiles { get; set; }
        public List<MonitorDto> monitors { get; set; }
        public AppSettingsDto settings { get; set; }
    }
}
