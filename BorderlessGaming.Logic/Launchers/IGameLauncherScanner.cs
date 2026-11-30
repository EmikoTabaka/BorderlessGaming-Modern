// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace BorderlessGaming.Logic.Launchers
{
    public interface IGameLauncherScanner
    {
        GameLauncher Launcher { get; }

        Task<IReadOnlyList<DiscoveredGame>> ScanAsync(
            bool forceRefresh = false,
            CancellationToken cancellationToken = default);
    }
}
