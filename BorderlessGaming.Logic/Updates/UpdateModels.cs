// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;

namespace BorderlessGaming.Logic.Updates
{
    public enum UpdateCheckStatus
    {
        UpToDate = 0,
        UpdateAvailable = 1,
        OfflineOrError = 2,
        Throttled = 3,
        NeverChecked = 4
    }

    public sealed class UpdateCheckResult
    {
        public UpdateCheckStatus Status { get; set; }
        public bool IsUpdateAvailable { get; set; }
        public string CurrentVersion { get; set; } = string.Empty;
        public string LatestVersion { get; set; } = string.Empty;
        public string ReleaseName { get; set; } = string.Empty;
        public string ReleaseUrl { get; set; } = string.Empty;
        public DateTime? PublishedAtUtc { get; set; }
        public DateTime? CheckedAtUtc { get; set; }
        public string ErrorMessage { get; set; } = string.Empty;
    }
}
