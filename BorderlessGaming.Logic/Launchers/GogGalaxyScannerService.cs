// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BorderlessGaming.Logic.Serialization;
using BorderlessGaming.Logic.Steam;
using Microsoft.Win32;

namespace BorderlessGaming.Logic.Launchers
{
    public sealed class GogRegistryGameEntry
    {
        public string GameId { get; set; } = string.Empty;
        public string GameName { get; set; } = string.Empty;
        public string InstallPath { get; set; } = string.Empty;
        public string ExePath { get; set; } = string.Empty;
        public string DependsOn { get; set; } = string.Empty;
    }

    public sealed class GogGalaxyScannerService : IGameLauncherScanner
    {
        private readonly Func<IReadOnlyList<GogRegistryGameEntry>> _registryEntriesProvider;

        public GogGalaxyScannerService(Func<IReadOnlyList<GogRegistryGameEntry>> registryEntriesProvider = null)
        {
            _registryEntriesProvider = registryEntriesProvider ?? ReadRegistryEntries;
        }

        public GameLauncher Launcher => GameLauncher.GogGalaxy;

        public Task<IReadOnlyList<DiscoveredGame>> ScanAsync(
            bool forceRefresh = false,
            CancellationToken cancellationToken = default)
        {
            return Task.Run(() => Scan(cancellationToken), cancellationToken);
        }

        public IReadOnlyList<DiscoveredGame> Scan(CancellationToken cancellationToken = default)
        {
            IReadOnlyList<GogRegistryGameEntry> rawEntries;
            try
            {
                rawEntries = _registryEntriesProvider() ?? Array.Empty<GogRegistryGameEntry>();
            }
            catch (Exception ex)
            {
                DiagnosticLog.LogWarning("GogGalaxyScannerService", "Failed reading GOG registry entries", ex);
                return Array.Empty<DiscoveredGame>();
            }

            return MapRegistryEntries(rawEntries, cancellationToken);
        }

        internal static IReadOnlyList<DiscoveredGame> MapRegistryEntries(
            IEnumerable<GogRegistryGameEntry> entries,
            CancellationToken cancellationToken = default)
        {
            var results = new List<DiscoveredGame>();
            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (GogRegistryGameEntry entry in entries ?? Array.Empty<GogRegistryGameEntry>())
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (entry == null || !string.IsNullOrWhiteSpace(entry.DependsOn))
                {
                    continue;
                }

                string title = (entry.GameName ?? string.Empty).Trim();
                string installDir = LauncherExecutableHelper.NormalizePathSafe(entry.InstallPath);
                if (string.IsNullOrWhiteSpace(title) ||
                    string.IsNullOrWhiteSpace(installDir) ||
                    !Directory.Exists(installDir))
                {
                    continue;
                }

                string gameId = (entry.GameId ?? string.Empty).Trim();
                string dedupeKey = !string.IsNullOrEmpty(gameId) ? gameId : title;
                if (!seenIds.Add(dedupeKey))
                {
                    continue;
                }

                string preferredExe = LauncherExecutableHelper.ResolveExecutablePath(installDir, entry.ExePath);
                if (!string.IsNullOrEmpty(preferredExe) &&
                    !preferredExe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    preferredExe = string.Empty;
                }

                List<SteamExecutableCandidate> candidates = LauncherExecutableHelper.BuildCandidates(
                    installDir,
                    title,
                    preferredExe);

                string primaryExe = candidates.Count > 0
                    ? candidates[0].Path
                    : (File.Exists(preferredExe) ? preferredExe : string.Empty);
                if (string.IsNullOrWhiteSpace(primaryExe) ||
                    !primaryExe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var alternatives = candidates
                    .Select(c => c.Path)
                    .Where(p => !string.IsNullOrWhiteSpace(p) &&
                                !string.Equals(p, primaryExe, StringComparison.OrdinalIgnoreCase))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                results.Add(new DiscoveredGame
                {
                    Title = title,
                    Launcher = GameLauncher.GogGalaxy,
                    AppId = gameId,
                    InstallDirectory = installDir,
                    ExecutablePath = primaryExe,
                    AlternativeExecutables = alternatives,
                    ExecutableCandidates = candidates
                });
            }

            return results
                .OrderBy(g => g.Title, StringComparer.OrdinalIgnoreCase)
                .ToList()
                .AsReadOnly();
        }

        private static IReadOnlyList<GogRegistryGameEntry> ReadRegistryEntries()
        {
            var entries = new List<GogRegistryGameEntry>();
            ReadSubTree(RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\WOW6432Node\GOG.com\Games", entries);
            ReadSubTree(RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\GOG.com\Games", entries);
            return entries;
        }

        private static void ReadSubTree(
            RegistryHive hive,
            RegistryView view,
            string subKeyPath,
            List<GogRegistryGameEntry> entries)
        {
            try
            {
                using RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view);
                using RegistryKey gamesKey = baseKey.OpenSubKey(subKeyPath, writable: false);
                if (gamesKey == null)
                {
                    return;
                }

                foreach (string subKeyName in gamesKey.GetSubKeyNames())
                {
                    try
                    {
                        using RegistryKey gameKey = gamesKey.OpenSubKey(subKeyName, writable: false);
                        if (gameKey == null)
                        {
                            continue;
                        }

                        string gameId = (gameKey.GetValue("gameID")?.ToString() ?? subKeyName).Trim();
                        string gameName = gameKey.GetValue("gameName")?.ToString() ?? string.Empty;
                        string path = gameKey.GetValue("path")?.ToString() ?? string.Empty;
                        string exe = gameKey.GetValue("exe")?.ToString() ?? string.Empty;
                        string dependsOn = gameKey.GetValue("dependsOn")?.ToString() ?? string.Empty;

                        entries.Add(new GogRegistryGameEntry
                        {
                            GameId = gameId,
                            GameName = gameName,
                            InstallPath = path,
                            ExePath = exe,
                            DependsOn = dependsOn
                        });
                    }
                    catch (Exception ex)
                    {
                        DiagnosticLog.LogWarning("GogGalaxyScannerService", $"Skipped unreadable GOG entry '{subKeyName}'", ex);
                    }
                }
            }
            catch
            {
                // Registry path missing or inaccessible
            }
        }
    }
}
