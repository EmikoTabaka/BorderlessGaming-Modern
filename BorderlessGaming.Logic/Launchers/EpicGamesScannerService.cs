// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using BorderlessGaming.Logic.Serialization;
using BorderlessGaming.Logic.Steam;

namespace BorderlessGaming.Logic.Launchers
{
    public sealed class EpicGamesScannerService : IGameLauncherScanner
    {
        private readonly string _manifestsDirectoryOverride;

        public EpicGamesScannerService(string manifestsDirectoryOverride = null)
        {
            _manifestsDirectoryOverride = manifestsDirectoryOverride;
        }

        public GameLauncher Launcher => GameLauncher.EpicGames;

        public string GetManifestsDirectory()
        {
            if (!string.IsNullOrWhiteSpace(_manifestsDirectoryOverride))
            {
                return _manifestsDirectoryOverride;
            }

            string programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            if (string.IsNullOrWhiteSpace(programData))
            {
                programData = Environment.GetEnvironmentVariable("ProgramData") ?? @"C:\ProgramData";
            }

            return Path.Combine(programData, "Epic", "EpicGamesLauncher", "Data", "Manifests");
        }

        public Task<IReadOnlyList<DiscoveredGame>> ScanAsync(
            bool forceRefresh = false,
            CancellationToken cancellationToken = default)
        {
            return Task.Run(() => Scan(cancellationToken), cancellationToken);
        }

        public IReadOnlyList<DiscoveredGame> Scan(CancellationToken cancellationToken = default)
        {
            var results = new List<DiscoveredGame>();
            string manifestsDir = GetManifestsDirectory();
            if (string.IsNullOrWhiteSpace(manifestsDir) || !Directory.Exists(manifestsDir))
            {
                return results.AsReadOnly();
            }

            string[] itemFiles;
            try
            {
                itemFiles = Directory.GetFiles(manifestsDir, "*.item", SearchOption.TopDirectoryOnly);
            }
            catch (Exception ex)
            {
                DiagnosticLog.LogWarning("EpicGamesScannerService", $"Failed enumerating manifests in '{manifestsDir}'", ex);
                return results.AsReadOnly();
            }

            var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string itemFile in itemFiles)
            {
                cancellationToken.ThrowIfCancellationRequested();

                DiscoveredGame game = ParseManifestFile(itemFile);
                if (game == null)
                {
                    continue;
                }

                string dedupeKey = !string.IsNullOrEmpty(game.AppId) ? game.AppId : game.Title;
                if (seenKeys.Add(dedupeKey))
                {
                    results.Add(game);
                }
            }

            return results
                .OrderBy(g => g.Title, StringComparer.OrdinalIgnoreCase)
                .ToList()
                .AsReadOnly();
        }

        internal static DiscoveredGame ParseManifestFile(string itemFilePath)
        {
            try
            {
                string raw = File.ReadAllText(itemFilePath);
                if (string.IsNullOrWhiteSpace(raw))
                {
                    return null;
                }

                using JsonDocument doc = JsonDocument.Parse(raw);
                JsonElement root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    return null;
                }

                if (GetBool(root, "bIsIncompleteInstall"))
                {
                    return null;
                }

                if (IsNonGameEntry(root))
                {
                    return null;
                }

                string displayName = GetString(root, "DisplayName").Trim();
                string installLocation = LauncherExecutableHelper.NormalizePathSafe(GetString(root, "InstallLocation"));
                if (string.IsNullOrWhiteSpace(displayName) ||
                    string.IsNullOrWhiteSpace(installLocation) ||
                    !Directory.Exists(installLocation))
                {
                    return null;
                }

                string appName = GetString(root, "AppName").Trim();
                string catalogItemId = GetString(root, "CatalogItemId").Trim();
                string appId = !string.IsNullOrEmpty(appName) ? appName : catalogItemId;

                string launchExecutable = GetString(root, "LaunchExecutable").Trim();
                string preferredExe = LauncherExecutableHelper.ResolveExecutablePath(installLocation, launchExecutable);
                if (!string.IsNullOrEmpty(preferredExe) &&
                    !preferredExe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    preferredExe = string.Empty;
                }

                List<SteamExecutableCandidate> candidates = LauncherExecutableHelper.BuildCandidates(
                    installLocation,
                    displayName,
                    preferredExe);

                string primaryExe = candidates.Count > 0
                    ? candidates[0].Path
                    : preferredExe;

                if (string.IsNullOrWhiteSpace(primaryExe) && candidates.Count == 0)
                {
                    return null;
                }

                var alternatives = candidates
                    .Select(c => c.Path)
                    .Where(p => !string.IsNullOrWhiteSpace(p) &&
                                !string.Equals(p, primaryExe, StringComparison.OrdinalIgnoreCase))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                return new DiscoveredGame
                {
                    Title = displayName,
                    Launcher = GameLauncher.EpicGames,
                    AppId = appId,
                    InstallDirectory = installLocation,
                    ExecutablePath = primaryExe ?? string.Empty,
                    AlternativeExecutables = alternatives,
                    ExecutableCandidates = candidates
                };
            }
            catch (Exception ex)
            {
                DiagnosticLog.LogWarning("EpicGamesScannerService", $"Failed parsing Epic manifest '{itemFilePath}'", ex);
                return null;
            }
        }

        private static bool IsNonGameEntry(JsonElement root)
        {
            string appName = GetString(root, "AppName").Trim();
            string mainGameAppName = GetString(root, "MainGameAppName").Trim();
            string displayName = GetString(root, "DisplayName").Trim();
            string launchExe = GetString(root, "LaunchExecutable").Trim();

            if (!string.IsNullOrEmpty(mainGameAppName) &&
                !string.IsNullOrEmpty(appName) &&
                !string.Equals(mainGameAppName, appName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (appName.StartsWith("UE_", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            string lowerName = displayName.ToLowerInvariant();
            if (lowerName.Contains("unreal engine") ||
                lowerName.Contains("epic online services") ||
                lowerName.Contains("directx") ||
                lowerName.Contains("quixel bridge"))
            {
                return true;
            }

            if (root.TryGetProperty("AppCategories", out JsonElement categoriesEl) &&
                categoriesEl.ValueKind == JsonValueKind.Array)
            {
                var categories = new List<string>();
                foreach (JsonElement item in categoriesEl.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String)
                    {
                        string val = (item.GetString() ?? string.Empty).Trim().ToLowerInvariant();
                        if (!string.IsNullOrEmpty(val))
                        {
                            categories.Add(val);
                        }
                    }
                }

                if (categories.Count > 0 &&
                    !categories.Contains("games") &&
                    (categories.Contains("engines") ||
                     categories.Contains("plugins") ||
                     categories.Contains("editors") ||
                     categories.Contains("content") ||
                     categories.Contains("assets") ||
                     categories.Contains("digitalextras")))
                {
                    return true;
                }
            }

            if (string.IsNullOrWhiteSpace(launchExe) && lowerName.Contains("redistributable"))
            {
                return true;
            }

            return false;
        }

        private static string GetString(JsonElement obj, string propName)
        {
            if (obj.TryGetProperty(propName, out JsonElement el) && el.ValueKind == JsonValueKind.String)
            {
                return el.GetString() ?? string.Empty;
            }
            return string.Empty;
        }

        private static bool GetBool(JsonElement obj, string propName)
        {
            if (obj.TryGetProperty(propName, out JsonElement el))
            {
                if (el.ValueKind == JsonValueKind.True) return true;
                if (el.ValueKind == JsonValueKind.False) return false;
                if (el.ValueKind == JsonValueKind.String && bool.TryParse(el.GetString(), out bool parsed))
                {
                    return parsed;
                }
            }
            return false;
        }
    }
}
