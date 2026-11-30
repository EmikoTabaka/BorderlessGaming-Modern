// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace BorderlessGaming.Logic.Steam
{
    public interface ISteamLibraryScannerService : IDisposable
    {
        event Action<IReadOnlyList<SteamGameInfo>> LibraryCacheUpdated;

        bool IsCacheWarm { get; }
        int ActiveWatcherCount { get; }

        string FindSteamRootPath();
        IReadOnlyList<string> GetLibraryFolders(string steamRootPath);

        IReadOnlyList<SteamGameInfo> ScanInstalledGames(string steamRootOverride = null, bool forceRefresh = false);

        Task<IReadOnlyList<SteamGameInfo>> ScanInstalledGamesAsync(
            string steamRootOverride = null,
            bool forceRefresh = false,
            CancellationToken cancellationToken = default);
    }
}
