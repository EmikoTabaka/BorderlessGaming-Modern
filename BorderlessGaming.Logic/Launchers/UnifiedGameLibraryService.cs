// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BorderlessGaming.Logic.Serialization;

namespace BorderlessGaming.Logic.Launchers
{
    public sealed class UnifiedGameLibraryService
    {
        private readonly IReadOnlyList<IGameLauncherScanner> _scanners;
        private readonly bool _extractIcons;

        public UnifiedGameLibraryService(
            IEnumerable<IGameLauncherScanner> scanners,
            bool extractIcons = true)
        {
            _scanners = (scanners ?? throw new ArgumentNullException(nameof(scanners)))
                .Where(s => s != null)
                .ToList();
            _extractIcons = extractIcons;
        }

        public static bool IsLauncherEnabled(EnabledLaunchersSettings enabled, GameLauncher launcher)
        {
            if (enabled == null)
            {
                return true;
            }

            return launcher switch
            {
                GameLauncher.Steam => enabled.Steam,
                GameLauncher.EpicGames => enabled.EpicGames,
                GameLauncher.GogGalaxy => enabled.GogGalaxy,
                GameLauncher.XboxGamePass => enabled.XboxGamePass,
                _ => true
            };
        }

        public async Task<IReadOnlyList<DiscoveredGame>> ScanAllAsync(
            EnabledLaunchersSettings enabledLaunchers = null,
            bool forceRefresh = false,
            CancellationToken cancellationToken = default)
        {
            var activeScanners = _scanners
                .Where(s => IsLauncherEnabled(enabledLaunchers, s.Launcher))
                .ToList();

            if (activeScanners.Count == 0)
            {
                return Array.Empty<DiscoveredGame>();
            }

            Task<IReadOnlyList<DiscoveredGame>>[] tasks = activeScanners
                .Select(async scanner =>
                {
                    try
                    {
                        return await scanner.ScanAsync(forceRefresh, cancellationToken).ConfigureAwait(false)
                               ?? Array.Empty<DiscoveredGame>();
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        DiagnosticLog.LogWarning("UnifiedGameLibraryService", $"Launcher scanner {scanner.Launcher} failed", ex);
                        return (IReadOnlyList<DiscoveredGame>)Array.Empty<DiscoveredGame>();
                    }
                })
                .ToArray();

            IReadOnlyList<DiscoveredGame>[] perScannerResults = await Task.WhenAll(tasks).ConfigureAwait(false);
            return MergeAndDeduplicate(perScannerResults, _extractIcons);
        }

        internal static IReadOnlyList<DiscoveredGame> MergeAndDeduplicate(
            IEnumerable<IReadOnlyList<DiscoveredGame>> scannerOutputs,
            bool extractIcons = false)
        {
            var deduplicated = new List<DiscoveredGame>();
            var byExeKey = new Dictionary<string, DiscoveredGame>(StringComparer.OrdinalIgnoreCase);

            var allGames = (scannerOutputs ?? Array.Empty<IReadOnlyList<DiscoveredGame>>())
                .SelectMany(list => list ?? Array.Empty<DiscoveredGame>())
                .Where(g => g != null)
                .OrderBy(g => (int)g.Launcher)
                .ThenBy(g => g.Title, StringComparer.OrdinalIgnoreCase);

            foreach (DiscoveredGame game in allGames)
            {
                string exeKey = LauncherExecutableHelper.NormalizeExecutableKey(game.ExecutablePath);
                if (!string.IsNullOrEmpty(exeKey))
                {
                    if (byExeKey.ContainsKey(exeKey))
                    {
                        continue;
                    }
                    byExeKey[exeKey] = game;
                }

                if (extractIcons && game.IconBytes == null && !string.IsNullOrWhiteSpace(game.ExecutablePath))
                {
                    game.IconBytes = LauncherExecutableHelper.TryExtractIconPngBytes(game.ExecutablePath);
                }

                deduplicated.Add(game);
            }

            return deduplicated
                .OrderBy(g => g.Title, StringComparer.OrdinalIgnoreCase)
                .ToList()
                .AsReadOnly();
        }
    }
}
