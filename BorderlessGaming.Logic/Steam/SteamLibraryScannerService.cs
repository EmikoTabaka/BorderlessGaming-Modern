// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BorderlessGaming.Logic.Launchers;
using BorderlessGaming.Logic.Serialization;
using Microsoft.Win32;

namespace BorderlessGaming.Logic.Steam
{
    public sealed class SteamLibraryScannerService : ISteamLibraryScannerService, IGameLauncherScanner
    {
        public event Action<IReadOnlyList<SteamGameInfo>> LibraryCacheUpdated;

        private readonly int _debounceMilliseconds;
        private readonly object _cacheLock = new object();
        private readonly List<FileSystemWatcher> _watchers = new List<FileSystemWatcher>();

        private IReadOnlyList<SteamGameInfo> _cachedGames;
        private string _cachedSteamRoot;
        private string _watcherSignature;
        private Timer _debounceTimer;
        private volatile bool _disposed;

        public SteamLibraryScannerService(int debounceMilliseconds = 500)
        {
            _debounceMilliseconds = Math.Max(20, debounceMilliseconds);
        }

        public bool IsCacheWarm
        {
            get
            {
                lock (_cacheLock)
                {
                    return _cachedGames != null;
                }
            }
        }

        public int ActiveWatcherCount
        {
            get
            {
                lock (_cacheLock)
                {
                    return _watchers.Count;
                }
            }
        }

        private static readonly HashSet<int> ExcludedAppIds = new HashSet<int>
        {
            1007,    // Steamworks SDK Redist
            228980,  // Steamworks Common Redistributables
            250820,  // SteamVR
            858280,  // Proton 3.7
            930400,  // Proton 3.7 Beta
            961940,  // Proton 3.16
            1054830, // Proton 4.2
            1070560, // Steam Linux Runtime
            1113280, // Proton 4.11
            1245040, // Proton 5.0
            1391110, // Steam Linux Runtime - Soldier
            1420170, // Proton 5.13
            1493710, // Proton Experimental
            1580130, // Proton 6.3
            1628350, // Steam Linux Runtime - Sniper
            1887720, // Proton 7.0
            2180100, // Proton Hotfix
            2348590, // Proton 8.0
            2805730  // Proton 9.0
        };

        private static readonly string[] ExcludedHelperPrefixes =
        {
            "unins",
            "uninstall",
            "dxsetup",
            "vcredist",
            "ue4prereq",
            "ue5prereq",
            "ueprereq",
            "dotnet",
            "easyanticheat",
            "battleye",
            "crashhandler",
            "crashreport",
            "crashreporter",
            "crashpad",
            "crashsender",
            "unitycrashhandler",
            "bugreport",
            "bugsplat",
            "errorreport",
            "senddmp",
            "werfault",
            "activationui",
            "touchup"
        };

        private static readonly string[] ExcludedHelperDirectories =
        {
            "_commonredist",
            "__installer",
            "redist",
            "directx",
            "easyanticheat",
            "battleye",
            "crashreporter",
            "crashreport"
        };

        private static readonly string[] ExcludedToolNameMarkers =
        {
            "steamworks common redistributables",
            "steam linux runtime",
            "dedicated server"
        };

        [DllImport("shell32.dll", CharSet = CharSet.Auto)]
        private static extern uint ExtractIconEx(
            string lpszFile,
            int nIconIndex,
            IntPtr[] phiconLarge,
            IntPtr[] phiconSmall,
            uint nIcons);

        public string FindSteamRootPath()
        {
            string[] candidates =
            {
                ReadRegistryString(Registry.CurrentUser, @"Software\Valve\Steam", "SteamPath"),
                ReadRegistryString(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath"),
                ReadRegistryString(Registry.LocalMachine, @"SOFTWARE\Valve\Steam", "InstallPath")
            };

            foreach (string candidate in candidates)
            {
                string normalized = NormalizePathSafe(candidate);
                if (!string.IsNullOrEmpty(normalized) && Directory.Exists(normalized))
                {
                    return normalized;
                }
            }

            return null;
        }

        public IReadOnlyList<string> GetLibraryFolders(string steamRootPath)
        {
            var results = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            string normalizedRoot = NormalizePathSafe(steamRootPath);
            if (string.IsNullOrEmpty(normalizedRoot) || !Directory.Exists(normalizedRoot))
            {
                return results;
            }

            void AddIfExists(string path)
            {
                string norm = NormalizePathSafe(path);
                if (!string.IsNullOrEmpty(norm) && Directory.Exists(norm) && seen.Add(norm))
                {
                    results.Add(norm);
                }
            }

            AddIfExists(normalizedRoot);

            string vdfPath = Path.Combine(normalizedRoot, "steamapps", "libraryfolders.vdf");
            if (!File.Exists(vdfPath))
            {
                return results;
            }

            try
            {
                VdfNode doc = VdfParser.ParseFile(vdfPath);
                VdfNode libraryFolders = doc.GetSection("libraryfolders") ?? doc.GetSection("LibraryFolders") ?? doc;

                foreach (var kvp in libraryFolders.Children)
                {
                    VdfNode entry = kvp.Value;
                    if (entry == null)
                    {
                        continue;
                    }

                    if (entry.IsSection)
                    {
                        string folderPath = entry.GetString("path", null);
                        if (!string.IsNullOrEmpty(folderPath))
                        {
                            AddIfExists(folderPath);
                        }
                    }
                    else if (!string.IsNullOrWhiteSpace(entry.Value) &&
                             int.TryParse(kvp.Key, out _))
                    {
                        // Legacy libraryfolders.vdf format: "1" "D:\\SteamLibrary"
                        AddIfExists(entry.Value);
                    }
                }
            }
            catch
            {
                // Return at least the primary Steam root if libraryfolders.vdf cannot be read
            }

            return results;
        }

        public GameLauncher Launcher => GameLauncher.Steam;

        public async Task<IReadOnlyList<DiscoveredGame>> ScanAsync(
            bool forceRefresh = false,
            CancellationToken cancellationToken = default)
        {
            IReadOnlyList<SteamGameInfo> steamGames = await ScanInstalledGamesAsync(
                steamRootOverride: null,
                forceRefresh: forceRefresh,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            return ConvertToDiscoveredGames(steamGames);
        }

        public static IReadOnlyList<DiscoveredGame> ConvertToDiscoveredGames(IReadOnlyList<SteamGameInfo> steamGames)
        {
            var results = new List<DiscoveredGame>();
            if (steamGames == null)
            {
                return results.AsReadOnly();
            }

            foreach (SteamGameInfo g in steamGames)
            {
                if (g == null)
                {
                    continue;
                }

                string primaryExe = g.PrimaryExecutablePath ?? string.Empty;
                var alternatives = (g.ExecutableCandidates ?? new List<SteamExecutableCandidate>())
                    .Select(c => c.Path)
                    .Where(p => !string.IsNullOrWhiteSpace(p) &&
                                !string.Equals(p, primaryExe, StringComparison.OrdinalIgnoreCase))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                results.Add(new DiscoveredGame
                {
                    Title = g.Name ?? string.Empty,
                    Launcher = GameLauncher.Steam,
                    AppId = g.AppId > 0 ? g.AppId.ToString() : string.Empty,
                    InstallDirectory = g.InstallFullPath ?? string.Empty,
                    ExecutablePath = primaryExe,
                    AlternativeExecutables = alternatives,
                    ExecutableCandidates = g.ExecutableCandidates ?? new List<SteamExecutableCandidate>()
                });
            }

            return results.AsReadOnly();
        }

        public IReadOnlyList<SteamGameInfo> ScanInstalledGames(string steamRootOverride = null, bool forceRefresh = false)
        {
            return ScanOrGetCached(steamRootOverride, forceRefresh, CancellationToken.None);
        }

        public Task<IReadOnlyList<SteamGameInfo>> ScanInstalledGamesAsync(
            string steamRootOverride = null,
            bool forceRefresh = false,
            CancellationToken cancellationToken = default)
        {
            if (!forceRefresh && !string.IsNullOrWhiteSpace(steamRootOverride))
            {
                string explicitRoot = NormalizePathSafe(steamRootOverride);
                lock (_cacheLock)
                {
                    if (_cachedGames != null &&
                        string.Equals(_cachedSteamRoot, explicitRoot, StringComparison.OrdinalIgnoreCase))
                    {
                        return Task.FromResult(_cachedGames);
                    }
                }
            }

            return Task.Run(() => ScanOrGetCached(steamRootOverride, forceRefresh, cancellationToken), cancellationToken);
        }

        private string ResolveEffectiveSteamRoot(string steamRootOverride)
        {
            return !string.IsNullOrWhiteSpace(steamRootOverride)
                ? NormalizePathSafe(steamRootOverride)
                : FindSteamRootPath();
        }

        private IReadOnlyList<SteamGameInfo> ScanOrGetCached(
            string steamRootOverride,
            bool forceRefresh,
            CancellationToken cancellationToken)
        {
            string effectiveRoot = ResolveEffectiveSteamRoot(steamRootOverride);

            if (!forceRefresh)
            {
                lock (_cacheLock)
                {
                    if (_cachedGames != null &&
                        string.Equals(_cachedSteamRoot, effectiveRoot, StringComparison.OrdinalIgnoreCase))
                    {
                        return _cachedGames;
                    }
                }
            }

            if (string.IsNullOrEmpty(effectiveRoot) || !Directory.Exists(effectiveRoot))
            {
                IReadOnlyList<SteamGameInfo> empty = new List<SteamGameInfo>().AsReadOnly();
                lock (_cacheLock)
                {
                    _cachedSteamRoot = effectiveRoot;
                    _cachedGames = empty;
                    DisposeWatchersLocked();
                }
                return empty;
            }

            IReadOnlyList<string> libraries = GetLibraryFolders(effectiveRoot);
            IReadOnlyList<SteamGameInfo> scanned = ScanLibrariesInternal(effectiveRoot, libraries, cancellationToken).AsReadOnly();

            lock (_cacheLock)
            {
                if (!_disposed)
                {
                    _cachedSteamRoot = effectiveRoot;
                    _cachedGames = scanned;
                    AttachWatchersLocked(effectiveRoot, libraries);
                }
            }

            return scanned;
        }

        private List<SteamGameInfo> ScanLibrariesInternal(
            string steamRoot,
            IReadOnlyList<string> libraries,
            CancellationToken cancellationToken)
        {
            var manifestJobs = new List<(string ManifestPath, string LibraryPath)>();

            foreach (string libraryPath in libraries)
            {
                cancellationToken.ThrowIfCancellationRequested();

                string steamAppsDir = Path.Combine(libraryPath, "steamapps");
                if (!Directory.Exists(steamAppsDir))
                {
                    continue;
                }

                try
                {
                    foreach (string manifestPath in Directory.GetFiles(steamAppsDir, "appmanifest_*.acf", SearchOption.TopDirectoryOnly))
                    {
                        manifestJobs.Add((manifestPath, libraryPath));
                    }
                }
                catch (Exception ex)
                {
                    DiagnosticLog.LogWarning("SteamLibraryScannerService", $"Failed scanning Steam manifests in '{steamAppsDir}'", ex);
                }
            }

            var gamesByAppId = new ConcurrentDictionary<int, SteamGameInfo>();
            Parallel.ForEach(
                manifestJobs,
                new ParallelOptions { CancellationToken = cancellationToken, MaxDegreeOfParallelism = 6 },
                job =>
                {
                    SteamGameInfo game = ParseAppManifest(job.ManifestPath, job.LibraryPath, steamRoot);
                    if (game != null)
                    {
                        gamesByAppId.TryAdd(game.AppId, game);
                    }
                });

            return gamesByAppId.Values
                .OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private void AttachWatchersLocked(string steamRoot, IReadOnlyList<string> libraries)
        {
            if (_disposed || string.IsNullOrEmpty(steamRoot))
            {
                return;
            }

            string rootSteamApps = Path.Combine(steamRoot, "steamapps");
            var libDirs = libraries
                .Select(l => Path.Combine(l, "steamapps"))
                .Where(Directory.Exists)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .ToList();

            string signature = rootSteamApps + "|" + string.Join(";", libDirs);
            if (string.Equals(_watcherSignature, signature, StringComparison.OrdinalIgnoreCase) && _watchers.Count > 0)
            {
                return;
            }

            DisposeWatchersLocked();
            _watcherSignature = signature;

            if (Directory.Exists(rootSteamApps))
            {
                AddWatcherLocked(rootSteamApps, "libraryfolders.vdf");
            }

            foreach (string steamAppsDir in libDirs)
            {
                AddWatcherLocked(steamAppsDir, "appmanifest_*.acf");
            }
        }

        private void AddWatcherLocked(string directory, string filter)
        {
            try
            {
                var watcher = new FileSystemWatcher(directory, filter)
                {
                    IncludeSubdirectories = false,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size
                };
                watcher.Changed += OnWatcherFilesystemEvent;
                watcher.Created += OnWatcherFilesystemEvent;
                watcher.Deleted += OnWatcherFilesystemEvent;
                watcher.Renamed += OnWatcherRenamedEvent;
                watcher.EnableRaisingEvents = true;
                _watchers.Add(watcher);
            }
            catch (Exception ex)
            {
                DiagnosticLog.LogWarning("SteamLibraryScannerService", $"Failed creating watcher for '{directory}'", ex);
            }
        }

        private void OnWatcherFilesystemEvent(object sender, FileSystemEventArgs e)
        {
            ScheduleDebouncedRefresh();
        }

        private void OnWatcherRenamedEvent(object sender, RenamedEventArgs e)
        {
            ScheduleDebouncedRefresh();
        }

        private void ScheduleDebouncedRefresh()
        {
            if (_disposed)
            {
                return;
            }

            lock (_cacheLock)
            {
                if (_disposed)
                {
                    return;
                }

                if (_debounceTimer == null)
                {
                    _debounceTimer = new Timer(_ => ExecuteDebouncedRefresh(), null, _debounceMilliseconds, Timeout.Infinite);
                }
                else
                {
                    _debounceTimer.Change(_debounceMilliseconds, Timeout.Infinite);
                }
            }
        }

        private void ExecuteDebouncedRefresh()
        {
            if (_disposed)
            {
                return;
            }

            string targetRoot;
            lock (_cacheLock)
            {
                targetRoot = _cachedSteamRoot;
            }

            if (string.IsNullOrEmpty(targetRoot) || !Directory.Exists(targetRoot))
            {
                return;
            }

            try
            {
                IReadOnlyList<string> libraries = GetLibraryFolders(targetRoot);
                IReadOnlyList<SteamGameInfo> refreshed = ScanLibrariesInternal(targetRoot, libraries, CancellationToken.None).AsReadOnly();

                Action<IReadOnlyList<SteamGameInfo>> handler;
                lock (_cacheLock)
                {
                    if (_disposed)
                    {
                        return;
                    }
                    _cachedGames = refreshed;
                    AttachWatchersLocked(targetRoot, libraries);
                    handler = LibraryCacheUpdated;
                }

                handler?.Invoke(refreshed);
            }
            catch (Exception ex)
            {
                if (!_disposed)
                {
                    DiagnosticLog.LogWarning("SteamLibraryScannerService", "Debounced Steam library refresh failed", ex);
                }
            }
        }

        private void DisposeWatchersLocked()
        {
            foreach (var watcher in _watchers)
            {
                try
                {
                    watcher.EnableRaisingEvents = false;
                    watcher.Changed -= OnWatcherFilesystemEvent;
                    watcher.Created -= OnWatcherFilesystemEvent;
                    watcher.Deleted -= OnWatcherFilesystemEvent;
                    watcher.Renamed -= OnWatcherRenamedEvent;
                    watcher.Dispose();
                }
                catch
                {
                    // Ignored
                }
            }
            _watchers.Clear();
            _watcherSignature = null;
        }

        public void Dispose()
        {
            lock (_cacheLock)
            {
                if (_disposed)
                {
                    return;
                }
                _disposed = true;

                try
                {
                    _debounceTimer?.Dispose();
                }
                catch
                {
                    // Ignored
                }
                _debounceTimer = null;

                DisposeWatchersLocked();
            }
        }

        private SteamGameInfo ParseAppManifest(string manifestPath, string libraryPath, string steamRoot)
        {
            try
            {
                VdfNode doc = VdfParser.ParseFile(manifestPath);
                VdfNode appState = doc.GetSection("AppState") ?? doc;

                int appId = appState.GetInt("appid", 0);
                if (appId <= 0 || ExcludedAppIds.Contains(appId))
                {
                    return null;
                }

                int stateFlags = appState.GetInt("StateFlags", 0);
                if ((stateFlags & 4) != 4)
                {
                    return null;
                }

                string name = appState.GetString("name", string.Empty).Trim();
                string installDir = appState.GetString("installdir", string.Empty).Trim();
                if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(installDir))
                {
                    return null;
                }
                if (name.StartsWith("appid_", StringComparison.OrdinalIgnoreCase))
                {
                    name = installDir;
                }

                if (IsExcludedToolName(name))
                {
                    return null;
                }

                string installFullPath = Path.Combine(libraryPath, "steamapps", "common", installDir);
                if (!Directory.Exists(installFullPath))
                {
                    return null;
                }

                List<SteamExecutableCandidate> candidates = FindAndRankExecutables(installFullPath, installDir, name);
                SteamExecutableCandidate primary = candidates.FirstOrDefault();

                var game = new SteamGameInfo
                {
                    AppId = appId,
                    Name = name,
                    InstallDir = installDir,
                    InstallFullPath = installFullPath,
                    LibraryPath = libraryPath,
                    StateFlags = stateFlags,
                    PrimaryExecutablePath = primary?.Path ?? string.Empty,
                    PrimaryExecutableName = primary?.FileName ?? string.Empty,
                    ExecutableCandidates = candidates
                };

                return game;
            }
            catch (Exception ex)
            {
                DiagnosticLog.LogWarning("SteamLibraryScannerService", $"Failed parsing Steam manifest '{manifestPath}'", ex);
                return null;
            }
        }

        private static bool IsExcludedToolName(string name)
        {
            string lower = name.Trim().ToLowerInvariant();
            if (lower.StartsWith("proton ", StringComparison.Ordinal))
            {
                return true;
            }
            foreach (string marker in ExcludedToolNameMarkers)
            {
                if (lower.Contains(marker))
                {
                    return true;
                }
            }
            return false;
        }

        internal static List<SteamExecutableCandidate> FindAndRankExecutables(
            string installFullPath,
            string installDir,
            string gameName)
        {
            var rawFiles = new List<(string Path, int Depth)>();
            CollectExecutables(installFullPath, 0, 3, rawFiles);

            var nonHelper = new List<(string Path, int Depth, bool IsLauncher)>();
            foreach (var item in rawFiles)
            {
                if (IsExcludedHelperExecutable(item.Path, installFullPath))
                {
                    continue;
                }

                string fileNameLower = Path.GetFileName(item.Path).ToLowerInvariant();
                bool isLauncher = fileNameLower.Contains("launcher") ||
                                  string.Equals(fileNameLower, "gamelaunchhelper.exe", StringComparison.Ordinal);
                nonHelper.Add((item.Path, item.Depth, isLauncher));
            }

            // Exclude *launcher* unless launcher binaries are the only remaining executables
            bool hasNonLauncher = nonHelper.Any(x => !x.IsLauncher);
            var filtered = hasNonLauncher
                ? nonHelper.Where(x => !x.IsLauncher).ToList()
                : nonHelper;

            var candidates = new List<SteamExecutableCandidate>();
            foreach (var item in filtered)
            {
                try
                {
                    var fi = new FileInfo(item.Path);
                    if (!fi.Exists)
                    {
                        continue;
                    }

                    bool hasIcon = HasEmbeddedWin32Icon(item.Path);
                    int score = ComputeCandidateScore(item.Path, item.Depth, fi.Length, hasIcon, installDir, gameName);

                    candidates.Add(new SteamExecutableCandidate
                    {
                        Path = item.Path,
                        FileName = fi.Name,
                        FileSizeBytes = fi.Length,
                        HasEmbeddedIcon = hasIcon,
                        Score = score
                    });
                }
                catch
                {
                    // Skip unreadable file
                }
            }

            return candidates
                .OrderByDescending(c => c.Score)
                .ThenByDescending(c => c.FileSizeBytes)
                .ThenBy(c => c.FileName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static void CollectExecutables(string dir, int depth, int maxDepth, List<(string Path, int Depth)> results)
        {
            if (depth > maxDepth || !Directory.Exists(dir))
            {
                return;
            }

            try
            {
                foreach (string file in Directory.GetFiles(dir, "*.exe", SearchOption.TopDirectoryOnly))
                {
                    results.Add((file, depth));
                }
            }
            catch
            {
                return;
            }

            if (depth == maxDepth)
            {
                return;
            }

            try
            {
                foreach (string subDir in Directory.GetDirectories(dir))
                {
                    CollectExecutables(subDir, depth + 1, maxDepth, results);
                }
            }
            catch
            {
                // Ignore restricted directories
            }
        }

        internal static bool IsExcludedHelperExecutable(string fullExePath, string installRootPath)
        {
            if (string.IsNullOrWhiteSpace(fullExePath))
            {
                return true;
            }

            if (!string.IsNullOrWhiteSpace(installRootPath))
            {
                try
                {
                    string rel = Path.GetRelativePath(installRootPath, fullExePath);
                    string[] segments = rel.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);
                    for (int i = 0; i < segments.Length - 1; i++)
                    {
                        string dirLower = segments[i].ToLowerInvariant();
                        if (ExcludedHelperDirectories.Contains(dirLower))
                        {
                            return true;
                        }
                    }
                }
                catch
                {
                    // Ignore relative path parsing errors
                }
            }

            string stem = Path.GetFileNameWithoutExtension(fullExePath);
            if (string.IsNullOrWhiteSpace(stem))
            {
                return true;
            }

            string stemLower = stem.ToLowerInvariant();
            foreach (string prefix in ExcludedHelperPrefixes)
            {
                if (stemLower.StartsWith(prefix, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            if (stemLower == "setup" ||
                stemLower == "install" ||
                stemLower == "installer" ||
                stemLower == "redist" ||
                stemLower.EndsWith("_setup", StringComparison.Ordinal) ||
                stemLower.EndsWith("-setup", StringComparison.Ordinal) ||
                stemLower.EndsWith("redist", StringComparison.Ordinal) ||
                stemLower.EndsWith("prereq", StringComparison.Ordinal) ||
                stemLower.EndsWith("prereqs", StringComparison.Ordinal))
            {
                return true;
            }

            List<string> tokens = TokenizeExecutableStem(stem);
            if (tokens.Count == 0)
            {
                return false;
            }

            bool hasCrash = tokens.Contains("crash");
            bool hasReport = tokens.Contains("report") || tokens.Contains("reporter");
            bool hasCrashCompanion = tokens.Contains("handler") || tokens.Contains("pad") ||
                                     tokens.Contains("sender") || tokens.Contains("dump") ||
                                     tokens.Contains("dmp") || tokens.Contains("uploader") ||
                                     tokens.Contains("helper");

            if (hasCrash && (hasReport || hasCrashCompanion))
            {
                return true;
            }

            if ((tokens.Contains("bug") || tokens.Contains("error")) &&
                (hasReport || tokens.Contains("splat")))
            {
                return true;
            }

            if (tokens.Contains("unins") ||
                tokens.Contains("uninstall") ||
                tokens.Contains("redist") ||
                tokens.Contains("vcredist") ||
                tokens.Contains("prereq") ||
                tokens.Contains("prereqs") ||
                tokens.Contains("dotnet") ||
                tokens.Contains("easyanticheat") ||
                tokens.Contains("battleye") ||
                tokens.Contains("dxsetup"))
            {
                return true;
            }

            if (tokens.Contains("setup") &&
                (tokens.Count == 1 ||
                 tokens.Contains("dx") ||
                 tokens.Contains("directx") ||
                 tokens.Contains("vc") ||
                 tokens.Contains("redist") ||
                 tokens.Contains("prereq") ||
                 tokens.Contains("install") ||
                 tokens.Contains("uninstall") ||
                 tokens.Contains("runtime")))
            {
                return true;
            }

            return false;
        }

        private static List<string> TokenizeExecutableStem(string stem)
        {
            var tokens = new List<string>();
            if (string.IsNullOrWhiteSpace(stem))
            {
                return tokens;
            }

            var current = new StringBuilder();
            void Flush()
            {
                if (current.Length > 0)
                {
                    tokens.Add(current.ToString().ToLowerInvariant());
                    current.Clear();
                }
            }

            for (int i = 0; i < stem.Length; i++)
            {
                char ch = stem[i];
                if (!char.IsLetterOrDigit(ch))
                {
                    Flush();
                    continue;
                }

                if (current.Length > 0)
                {
                    char prev = stem[i - 1];
                    bool upperAfterLower = char.IsUpper(ch) && char.IsLower(prev);
                    bool upperBeforeLower = char.IsUpper(ch) && char.IsUpper(prev) &&
                                            i + 1 < stem.Length && char.IsLower(stem[i + 1]);
                    bool digitBoundary = char.IsDigit(ch) != char.IsDigit(prev);
                    if (upperAfterLower || upperBeforeLower || digitBoundary)
                    {
                        Flush();
                    }
                }

                current.Append(ch);
            }

            Flush();
            return tokens;
        }

        private static bool HasEmbeddedWin32Icon(string exePath)
        {
            try
            {
                return ExtractIconEx(exePath, -1, null, null, 0) > 0;
            }
            catch
            {
                return false;
            }
        }

        private static int ComputeCandidateScore(
            string exePath,
            int depth,
            long fileSizeBytes,
            bool hasIcon,
            string installDir,
            string gameName)
        {
            int score = 0;
            string exeBase = NormalizeToken(Path.GetFileNameWithoutExtension(exePath));
            string normDir = NormalizeToken(installDir);
            string normGame = NormalizeToken(gameName);

            if (exeBase == normGame || exeBase == normDir)
            {
                score += 100;
            }
            else if (!string.IsNullOrEmpty(normGame) && (exeBase.Contains(normGame) || normGame.Contains(exeBase)))
            {
                score += 55;
            }
            else if (!string.IsNullOrEmpty(normDir) && (exeBase.Contains(normDir) || normDir.Contains(exeBase)))
            {
                score += 50;
            }

            // Acronym boost (e.g. "Company of Heroes" -> "coh" inside "reliccoh")
            string acronym = BuildAcronym(gameName);
            if (acronym.Length >= 2 && exeBase.Contains(acronym))
            {
                score += 45;
            }

            // Word-token overlap
            foreach (string token in SplitWords(gameName))
            {
                if (token.Length >= 3 && exeBase.Contains(token))
                {
                    score += 20;
                }
            }

            if (hasIcon)
            {
                score += 30;
            }

            // Size score (1 MB -> ~20, 50 MB -> ~37, capped at 40)
            if (fileSizeBytes > 0)
            {
                double mb = fileSizeBytes / (1024.0 * 1024.0);
                int sizeScore = (int)Math.Min(40, Math.Round(Math.Log10(Math.Max(1.0, mb * 10.0)) * 15.0));
                score += sizeScore;
            }

            if (depth == 0)
            {
                score += 12;
            }
            else if (depth == 1)
            {
                score += 6;
            }

            if (exeBase.Contains("server") || exeBase.Contains("editor") || exeBase.Contains("dedicated") || exeBase.Contains("modtool"))
            {
                score -= 35;
            }

            return score;
        }

        private static string NormalizeToken(string input)
        {
            if (string.IsNullOrEmpty(input))
            {
                return string.Empty;
            }

            var sb = new StringBuilder(input.Length);
            foreach (char c in input)
            {
                if (char.IsLetterOrDigit(c))
                {
                    sb.Append(char.ToLowerInvariant(c));
                }
            }
            return sb.ToString();
        }

        private static string BuildAcronym(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return string.Empty;
            }

            var sb = new StringBuilder();
            foreach (string word in name.Split(new[] { ' ', '-', '_', ':', '.' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (char.IsLetter(word[0]))
                {
                    sb.Append(char.ToLowerInvariant(word[0]));
                }
            }
            return sb.ToString();
        }

        private static IEnumerable<string> SplitWords(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return Enumerable.Empty<string>();
            }
            return name
                .Split(new[] { ' ', '-', '_', ':', '.', '(', ')' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(NormalizeToken)
                .Where(w => w.Length > 0);
        }

        private static string ReadRegistryString(RegistryKey root, string subKey, string valueName)
        {
            try
            {
                using (RegistryKey key = root.OpenSubKey(subKey))
                {
                    return key?.GetValue(valueName) as string;
                }
            }
            catch
            {
                return null;
            }
        }

        private static string NormalizePathSafe(string rawPath)
        {
            return LauncherIconUtility.NormalizePathSafe(rawPath, nullOnEmptyOrInvalid: true);
        }
    }
}
