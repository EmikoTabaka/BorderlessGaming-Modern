// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using BorderlessGaming.Logic.Steam;
using Xunit;

namespace BorderlessGaming.Tests
{
    public class SteamCacheTests : IDisposable
    {
        private readonly string _tempRoot;

        public SteamCacheTests()
        {
            _tempRoot = Path.Combine(Path.GetTempPath(), "BG_SteamCacheTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempRoot);
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(_tempRoot))
                {
                    Directory.Delete(_tempRoot, true);
                }
            }
            catch
            {
                // Ignored
            }
        }

        private void SeedGame(string steamApps, int appId, string name, string dirName, string exeName)
        {
            string gameDir = Path.Combine(steamApps, "common", dirName);
            Directory.CreateDirectory(gameDir);
            File.WriteAllBytes(Path.Combine(gameDir, exeName), new byte[16384]);
            File.WriteAllText(
                Path.Combine(steamApps, $"appmanifest_{appId}.acf"),
                $@"
""AppState""
{{
    ""appid"" ""{appId}""
    ""name"" ""{name}""
    ""installdir"" ""{dirName}""
    ""StateFlags"" ""4""
}}");
        }

        [Fact]
        public async Task ScanInstalledGamesAsync_ReusesCachedSnapshotAndRespectsForceRefresh()
        {
            string steamRoot = Path.Combine(_tempRoot, "SteamCached");
            string steamApps = Path.Combine(steamRoot, "steamapps");
            Directory.CreateDirectory(steamApps);
            File.WriteAllText(Path.Combine(steamApps, "libraryfolders.vdf"),
                $@"""libraryfolders"" {{ ""0"" {{ ""path"" ""{steamRoot.Replace("\\", "\\\\")}"" }} }}");

            SeedGame(steamApps, 100001, "Alpha Game", "AlphaGame", "Alpha.exe");

            using var scanner = new SteamLibraryScannerService(debounceMilliseconds: 5000);
            Assert.False(scanner.IsCacheWarm);

            IReadOnlyList<SteamGameInfo> first = await scanner.ScanInstalledGamesAsync(steamRoot, forceRefresh: false);
            Assert.True(scanner.IsCacheWarm);
            Assert.Single(first);

            // Second read with forceRefresh: false returns exact cached reference (no disk rescan)
            IReadOnlyList<SteamGameInfo> second = await scanner.ScanInstalledGamesAsync(steamRoot, forceRefresh: false);
            Assert.Same(first, second);

            // Add new manifest manually; forceRefresh: true bypasses cache and discovers it immediately
            SeedGame(steamApps, 100002, "Beta Game", "BetaGame", "Beta.exe");
            IReadOnlyList<SteamGameInfo> refreshed = await scanner.ScanInstalledGamesAsync(steamRoot, forceRefresh: true);
            Assert.Equal(2, refreshed.Count);
        }

        [Fact]
        public async Task FileSystemWatcher_DebouncedRefresh_FiresEventOnNewManifestAndCleansUpOnDispose()
        {
            string steamRoot = Path.Combine(_tempRoot, "SteamWatcher");
            string steamApps = Path.Combine(steamRoot, "steamapps");
            Directory.CreateDirectory(steamApps);
            File.WriteAllText(Path.Combine(steamApps, "libraryfolders.vdf"),
                $@"""libraryfolders"" {{ ""0"" {{ ""path"" ""{steamRoot.Replace("\\", "\\\\")}"" }} }}");

            SeedGame(steamApps, 200001, "Initial Title", "InitialTitle", "Initial.exe");

            using var scanner = new SteamLibraryScannerService(debounceMilliseconds: 120);
            var initial = await scanner.ScanInstalledGamesAsync(steamRoot);
            Assert.Single(initial);
            Assert.True(scanner.ActiveWatcherCount >= 2);

            var tcs = new TaskCompletionSource<IReadOnlyList<SteamGameInfo>>(TaskCreationOptions.RunContinuationsAsynchronously);
            scanner.LibraryCacheUpdated += games =>
            {
                if (games != null && games.Count >= 2)
                {
                    tcs.TrySetResult(games);
                }
            };

            // Trigger watcher with a newly added appmanifest_*.acf file
            SeedGame(steamApps, 200002, "Watcher Detected Title", "WatcherDetected", "Game2.exe");

            var completed = await Task.WhenAny(tcs.Task, Task.Delay(5000));
            Assert.Same(tcs.Task, completed);

            IReadOnlyList<SteamGameInfo> updated = await tcs.Task;
            Assert.Equal(2, updated.Count);
            Assert.Contains(updated, g => g.AppId == 200002);

            scanner.Dispose();
            Assert.Equal(0, scanner.ActiveWatcherCount);
        }
    }
}
