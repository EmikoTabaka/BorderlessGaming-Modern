// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Threading;
using System.Threading.Tasks;

namespace BorderlessGaming.Logic.Updates
{
    public interface IGitHubUpdateService
    {
        Version CurrentVersion { get; }
        UpdateCheckResult LastResult { get; }
        bool CheckForUpdatesAutomatically { get; }
        DateTime? LastUpdateCheckUtc { get; }
        string RepositorySlug { get; }

        void SetAutoCheck(bool enabled);
        bool ShouldAutoCheck(DateTime? utcNow = null);
        Task<UpdateCheckResult> CheckForUpdatesAsync(bool force = false, CancellationToken cancellationToken = default);
    }
}
