// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using BorderlessGaming.Logic.Launchers;
using BorderlessGaming.Logic.Localization;
using BorderlessGaming.Logic.Models;
using BorderlessGaming.Logic.Serialization;
using BorderlessGaming.Logic.Steam;
using BorderlessGaming.Logic.System.Utilities;
using BorderlessGaming.Logic.Updates;
using BorderlessGaming.Logic.Windows;
using BorderlessGaming.Services;
using Xunit;

namespace BorderlessGaming.Tests
{
    public class ConcurrencyAndWindowManipulationTests : IDisposable
    {
        private readonly string _tempDir;

        public ConcurrencyAndWindowManipulationTests()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "BG_ConcurrencyTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(_tempDir))
                {
                    Directory.Delete(_tempDir, true);
                }
            }
            catch
            {
                // Ignored
            }
        }

        private sealed class NonPumpingSyncContext : SynchronizationContext
        {
            private int _postCount;
            private int _sendCount;

            public int PostCount => Volatile.Read(ref _postCount);
            public int SendCount => Volatile.Read(ref _sendCount);

            public override void Post(SendOrPostCallback d, object state)
            {
                Interlocked.Increment(ref _postCount);
                // Intentionally do not execute callback when caller blocks synchronously
            }

            public override void Send(SendOrPostCallback d, object state)
            {
                Interlocked.Increment(ref _sendCount);
                throw new InvalidOperationException("Unexpected SynchronizationContext.Send during ConfigureAwait(false) call.");
            }
        }

        private sealed class StubHttpMessageHandler : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;

            public int CallCount { get; private set; }

            public StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
            {
                _handler = handler;
            }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                CallCount++;
                return _handler(request, cancellationToken);
            }
        }

        [Fact]
        public async Task TaskUtilities_StartTaskAndWait_FastCompletionDoesNotWaitFullTimeout()
        {
            bool executed = false;
            var sw = Stopwatch.StartNew();

            await TaskUtilities.StartTaskAndWait(() => { executed = true; }, 0);

            sw.Stop();
            Assert.True(executed);
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(3), $"Fast task waited unexpectedly long: {sw.Elapsed}");
        }

        [Fact]
        public async Task TaskUtilities_StartTaskAndWait_ZeroTimeoutIsBoundedAndThrowsTimeoutException()
        {
            using var releaseWork = new ManualResetEventSlim(false);
            var sw = Stopwatch.StartNew();

            try
            {
                TimeoutException ex = await Assert.ThrowsAsync<TimeoutException>(() =>
                    TaskUtilities.StartTaskAndWait(() => releaseWork.Wait(TimeSpan.FromSeconds(20)), 0));

                sw.Stop();
                Assert.Contains("10", ex.Message);
                Assert.True(sw.Elapsed >= TimeSpan.FromSeconds(8), $"Bounded timeout fired too early: {sw.Elapsed}");
                Assert.True(sw.Elapsed < TimeSpan.FromSeconds(18), $"Bounded timeout took too long: {sw.Elapsed}");
            }
            finally
            {
                releaseWork.Set();
            }
        }

        [Fact]
        public async Task TaskUtilities_StartTaskAndWait_PropagatesFaults()
        {
            InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                TaskUtilities.StartTaskAndWait(() => throw new InvalidOperationException("worker-fault"), 2));

            Assert.Equal("worker-fault", ex.Message);
        }

        [Fact]
        public void TaskUtilities_StartTaskAndWait_ConfigureAwaitFalse_ImmuneToBlockedSyncContext()
        {
            var syncCtx = new NonPumpingSyncContext();
            Exception threadException = null;
            bool completedWork = false;

            var thread = new Thread(() =>
            {
                SynchronizationContext.SetSynchronizationContext(syncCtx);
                try
                {
                    TaskUtilities.StartTaskAndWait(() =>
                    {
                        Thread.Sleep(25);
                        completedWork = true;
                    }, 2).GetAwaiter().GetResult();
                }
                catch (Exception ex)
                {
                    threadException = ex;
                }
                finally
                {
                    SynchronizationContext.SetSynchronizationContext(null);
                }
            })
            {
                IsBackground = true
            };

            thread.Start();
            bool joined = thread.Join(TimeSpan.FromSeconds(5));

            Assert.True(joined, "StartTaskAndWait deadlocked under a non-pumping SynchronizationContext.");
            Assert.Null(threadException);
            Assert.True(completedWork);
            Assert.Equal(0, syncCtx.PostCount);
            Assert.Equal(0, syncCtx.SendCount);
        }

        [Fact]
        public async Task ModernSettingsStore_Update_ConcurrentMutationsPreserveAllEdits()
        {
            string settingsPath = Path.Combine(_tempDir, "settings.json");
            var store = new ModernSettingsStore(settingsPath);
            ModernSettingsDocument initial = ModernSettingsStore.CreateDefaultDocument();
            initial.Language = "en";
            initial.CheckForUpdatesAutomatically = true;
            initial.EnabledLaunchers.Steam = true;
            initial.EnabledLaunchers.EpicGames = true;
            initial.EnabledLaunchers.GogGalaxy = true;
            store.Save(initial);

            for (int round = 0; round < 5; round++)
            {
                using var barrier = new Barrier(2);
                Task t1 = Task.Run(() =>
                {
                    barrier.SignalAndWait();
                    store.Update(doc =>
                    {
                        doc.Language = "pl";
                        doc.EnabledLaunchers.EpicGames = false;
                    });
                });

                Task t2 = Task.Run(() =>
                {
                    barrier.SignalAndWait();
                    store.Update(doc =>
                    {
                        doc.CheckForUpdatesAutomatically = false;
                        doc.EnabledLaunchers.GogGalaxy = false;
                    });
                });

                await Task.WhenAll(t1, t2);
            }

            ModernSettingsDocument finalDoc = store.Load();
            Assert.Equal("pl", finalDoc.Language);
            Assert.False(finalDoc.CheckForUpdatesAutomatically);
            Assert.True(finalDoc.EnabledLaunchers.Steam);
            Assert.False(finalDoc.EnabledLaunchers.EpicGames);
            Assert.False(finalDoc.EnabledLaunchers.GogGalaxy);
            Assert.Empty(Directory.GetFiles(_tempDir, "*.tmp.*"));
        }

        [Fact]
        public void ModernSettingsStore_MalformedJson_BacksUpCorruptFileAndRecovers()
        {
            string settingsPath = Path.Combine(_tempDir, "settings.json");
            string backupPath = settingsPath + ".corrupt.bak";
            const string malformed = "{ \"language\": \"en\", broken json ::: ";
            File.WriteAllText(settingsPath, malformed, new UTF8Encoding(false));

            var store = new ModernSettingsStore(settingsPath);
            ModernSettingsDocument recovered = store.Load();

            Assert.NotNull(recovered);
            Assert.Equal(ModernSettingsDocument.DefaultRepositorySlug, recovered.UpdateRepositorySlug);
            Assert.NotEmpty(recovered.Hotkeys);
            Assert.True(File.Exists(backupPath));
            Assert.Equal(malformed, File.ReadAllText(backupPath, Encoding.UTF8));

            using (JsonDocument.Parse(File.ReadAllText(settingsPath, Encoding.UTF8)))
            {
                // Recovered file on disk must be valid JSON
            }

            const string malformedSecond = "{ broken second time";
            File.WriteAllText(settingsPath, malformedSecond, new UTF8Encoding(false));
            ModernSettingsDocument updated = store.Update(doc => doc.Language = "ja");

            Assert.Equal("ja", updated.Language);
            Assert.Equal(malformedSecond, File.ReadAllText(backupPath, Encoding.UTF8));
            Assert.Equal("ja", store.Load().Language);
        }

        [Fact]
        public void SteamLibraryScannerService_FindsDepth3UE5ShippingExe_AndDoesNotExcludeCrashBandicoot()
        {
            string steamRoot = Path.Combine(_tempDir, "Steam");
            string steamApps = Path.Combine(steamRoot, "steamapps");
            Directory.CreateDirectory(steamApps);

            File.WriteAllText(Path.Combine(steamApps, "libraryfolders.vdf"), $@"
""libraryfolders""
{{
    ""0"" {{ ""path"" ""{steamRoot.Replace("\\", "\\\\")}"" }}
}}");

            // 1. Depth-3 UE5 binary: <root>\MyProject\Binaries\Win64\MyProject-Win64-Shipping.exe
            string ue5Root = Path.Combine(steamApps, "common", "My UE5 Game");
            string ue5BinDir = Path.Combine(ue5Root, "MyProject", "Binaries", "Win64");
            Directory.CreateDirectory(ue5BinDir);
            string shippingExe = Path.Combine(ue5BinDir, "MyProject-Win64-Shipping.exe");
            string crashReportExe = Path.Combine(ue5BinDir, "CrashReportClient.exe");
            File.WriteAllBytes(shippingExe, new byte[8192]);
            File.WriteAllBytes(crashReportExe, new byte[4096]);
            File.WriteAllText(Path.Combine(steamApps, "appmanifest_1234560.acf"), @"
""AppState"" { ""appid"" ""1234560"" ""name"" ""My UE5 Game"" ""installdir"" ""My UE5 Game"" ""StateFlags"" ""4"" }");

            // 2. Game title containing "Crash" must NOT be excluded, while CrashHandler.exe IS excluded
            string crashGameDir = Path.Combine(steamApps, "common", "Crash Bandicoot - N Sane Trilogy");
            Directory.CreateDirectory(crashGameDir);
            string crashGameExe = Path.Combine(crashGameDir, "CrashBandicootNSaneTrilogy.exe");
            string crashHandlerExe = Path.Combine(crashGameDir, "CrashHandler.exe");
            File.WriteAllBytes(crashGameExe, new byte[8192]);
            File.WriteAllBytes(crashHandlerExe, new byte[4096]);
            File.WriteAllText(Path.Combine(steamApps, "appmanifest_731490.acf"), @"
""AppState"" { ""appid"" ""731490"" ""name"" ""Crash Bandicoot N. Sane Trilogy"" ""installdir"" ""Crash Bandicoot - N Sane Trilogy"" ""StateFlags"" ""4"" }");

            var scanner = new SteamLibraryScannerService();
            var games = scanner.ScanInstalledGames(steamRoot, forceRefresh: true);

            Assert.Equal(2, games.Count);

            SteamGameInfo ue5Game = Assert.Single(games, g => g.AppId == 1234560);
            Assert.Equal("MyProject-Win64-Shipping.exe", ue5Game.PrimaryExecutableName);
            Assert.DoesNotContain(ue5Game.ExecutableCandidates, c =>
                string.Equals(c.FileName, "CrashReportClient.exe", StringComparison.OrdinalIgnoreCase));

            SteamGameInfo crashGame = Assert.Single(games, g => g.AppId == 731490);
            Assert.Equal("CrashBandicootNSaneTrilogy.exe", crashGame.PrimaryExecutableName);
            Assert.DoesNotContain(crashGame.ExecutableCandidates, c =>
                string.Equals(c.FileName, "CrashHandler.exe", StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public async Task XboxGamePassScannerService_DemotesGameLaunchHelper_AndUsesReadableFallbackTitle()
        {
            string fakeDrive = Path.Combine(_tempDir, "DriveX");
            string contentDir = Path.Combine(fakeDrive, "XboxGames", "Starfield", "Content");
            Directory.CreateDirectory(contentDir);

            // Make gamelaunchhelper.exe larger than the real game executable to verify explicit demotion
            string helperExe = Path.Combine(contentDir, "gamelaunchhelper.exe");
            string realExe = Path.Combine(contentDir, "Starfield.exe");
            File.WriteAllBytes(helperExe, new byte[65536]);
            File.WriteAllBytes(realExe, new byte[4096]);

            File.WriteAllText(Path.Combine(contentDir, "MicrosoftGame.config"), @"<?xml version=""1.0"" encoding=""utf-8""?>
<Game configVersion=""1"">
  <Identity Name=""BethesdaSoftworks.ProjectGold"" Publisher=""CN=Bethesda"" Version=""1.0.0.0"" />
  <ExecutableList>
    <Executable Name=""gamelaunchhelper.exe"" TargetDeviceFamily=""PC"" />
    <Executable Name=""Starfield.exe"" TargetDeviceFamily=""PC"" />
  </ExecutableList>
  <ShellVisuals DefaultDisplayName=""ms-resource:DisplayName"" />
  <StoreId>9NCX3WP8H9X1</StoreId>
</Game>");

            var scanner = new XboxGamePassScannerService(new[] { fakeDrive });
            IReadOnlyList<DiscoveredGame> games = await scanner.ScanAsync();

            DiscoveredGame game = Assert.Single(games);
            Assert.Equal("Starfield", game.Title);
            Assert.Equal(Path.GetFullPath(realExe), game.ExecutablePath, ignoreCase: true);
            Assert.Contains(game.AlternativeExecutables, p => p.EndsWith("gamelaunchhelper.exe", StringComparison.OrdinalIgnoreCase));

            SteamExecutableCandidate helperCandidate = Assert.Single(game.ExecutableCandidates, c =>
                string.Equals(c.FileName, "gamelaunchhelper.exe", StringComparison.OrdinalIgnoreCase));
            Assert.True(helperCandidate.Score <= -100);
            Assert.Equal("Starfield.exe", game.ExecutableCandidates[0].FileName);
        }

        [Theory]
        [InlineData(true, false)]
        [InlineData(false, true)]
        public async Task GitHubUpdateService_IgnoresPrereleaseAndDraftReleases(bool isPrerelease, bool isDraft)
        {
            var store = new ModernSettingsStore(Path.Combine(_tempDir, "settings.json"));
            DateTime fixedUtc = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
            string jsonPayload = $@"{{
                ""tag_name"": ""v99.0.0"",
                ""name"": ""v99.0.0 Preview"",
                ""prerelease"": {(isPrerelease ? "true" : "false")},
                ""draft"": {(isDraft ? "true" : "false")},
                ""html_url"": ""https://github.com/EmikoTabaka/BorderlessGaming-Modern/releases/tag/v99.0.0""
            }}";

            var handler = new StubHttpMessageHandler((req, ct) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(jsonPayload, Encoding.UTF8, "application/json")
                }));

            using var httpClient = new HttpClient(handler);
            var service = new GitHubUpdateService(
                store,
                httpClient,
                () => fixedUtc,
                new Version(1, 0, 0, 0));

            UpdateCheckResult result = await service.CheckForUpdatesAsync(force: true);

            Assert.Equal(UpdateCheckStatus.UpToDate, result.Status);
            Assert.False(result.IsUpdateAvailable);
        }

        [Fact]
        public void GitHubUpdateService_ReportsNeverCheckedBeforeFirstCheck()
        {
            var store = new ModernSettingsStore(Path.Combine(_tempDir, "settings.json"));
            var handler = new StubHttpMessageHandler((req, ct) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));

            using var httpClient = new HttpClient(handler);
            var updateService = new GitHubUpdateService(
                store,
                httpClient,
                currentVersionOverride: new Version(1, 0, 0, 0));

            Assert.Null(updateService.LastResult);
            Assert.Equal("NeverChecked", UpdateCheckStatus.NeverChecked.ToString());

            using var hostForm = new Form();
            using var steamScanner = new SteamLibraryScannerService();
            using var hotkeyService = new GlobalHotkeyService(store);
            var unifiedLibrary = new UnifiedGameLibraryService(Array.Empty<IGameLauncherScanner>(), extractIcons: false);
            var languageCatalog = new LanguageCatalogService();
            using var controller = new BorderlessController(
                hostForm,
                steamScanner: steamScanner,
                modernSettingsStore: store,
                hotkeyService: hotkeyService,
                updateService: updateService,
                unifiedLibraryService: unifiedLibrary,
                languageCatalog: languageCatalog);

            UpdateInfoDto info = controller.GetUpdateInfo();
            Assert.Equal("NeverChecked", info.status);
            Assert.False(info.isUpdateAvailable);
            Assert.Equal("1.0.0", info.currentVersion);
        }

        [Fact]
        public async Task GitHubUpdateService_NonForcedHttpOrNetworkFailure_PreservesCachedIsUpdateAvailable()
        {
            var store = new ModernSettingsStore(Path.Combine(_tempDir, "settings.json"));
            DateTime nowUtc = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
            int mode = 0;

            var handler = new StubHttpMessageHandler((req, ct) =>
            {
                if (mode == 0)
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(
                            @"{""tag_name"": ""v2.5.0"", ""name"": ""v2.5.0"", ""html_url"": ""https://github.com/EmikoTabaka/BorderlessGaming-Modern/releases/tag/v2.5.0""}",
                            Encoding.UTF8,
                            "application/json")
                    });
                }

                if (mode == 1)
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
                }

                throw new HttpRequestException("Simulated network outage");
            });

            using var httpClient = new HttpClient(handler);
            var service = new GitHubUpdateService(
                store,
                httpClient,
                () => nowUtc,
                new Version(1, 0, 0, 0));

            // 1. Successful check finds v2.5.0 update
            UpdateCheckResult initial = await service.CheckForUpdatesAsync(force: true);
            Assert.Equal(UpdateCheckStatus.UpdateAvailable, initial.Status);
            Assert.True(initial.IsUpdateAvailable);
            Assert.Equal("2.5.0", initial.LatestVersion);

            // 2. Non-forced refresh 25h later hits HTTP 503 -> preserves cached update availability
            nowUtc = nowUtc.AddHours(25);
            mode = 1;
            UpdateCheckResult httpFailNonForced = await service.CheckForUpdatesAsync(force: false);
            Assert.Equal(UpdateCheckStatus.OfflineOrError, httpFailNonForced.Status);
            Assert.True(httpFailNonForced.IsUpdateAvailable);
            Assert.Equal("2.5.0", httpFailNonForced.LatestVersion);
            Assert.NotNull(service.LastResult);
            Assert.True(service.LastResult.IsUpdateAvailable);
            Assert.Equal("2.5.0", service.LastResult.LatestVersion);

            // 3. Non-forced refresh 25h later hits network exception -> still preserves cached update availability
            nowUtc = nowUtc.AddHours(25);
            mode = 2;
            UpdateCheckResult networkFailNonForced = await service.CheckForUpdatesAsync(force: false);
            Assert.Equal(UpdateCheckStatus.OfflineOrError, networkFailNonForced.Status);
            Assert.True(networkFailNonForced.IsUpdateAvailable);
            Assert.Equal("2.5.0", networkFailNonForced.LatestVersion);
            Assert.True(service.LastResult.IsUpdateAvailable);

            // 4. Forced check that fails does not mask error with stale availability
            UpdateCheckResult forcedFail = await service.CheckForUpdatesAsync(force: true);
            Assert.Equal(UpdateCheckStatus.OfflineOrError, forcedFail.Status);
            Assert.False(forcedFail.IsUpdateAvailable);
        }

        [Fact]
        public void FavoriteId_AndKeepBothMerge_AssignDistinctIds()
        {
            var fav1 = new Favorite { Type = FavoriteType.Process, SearchText = "GameA", DisplayName = "Game A" };
            var fav2 = new Favorite { Type = FavoriteType.Process, SearchText = "GameB", DisplayName = "Game B" };

            Assert.False(string.IsNullOrWhiteSpace(fav1.Id));
            Assert.False(string.IsNullOrWhiteSpace(fav2.Id));
            Assert.NotEqual(fav1.Id, fav2.Id);

            string sharedId = fav1.Id;
            var existing = new List<Favorite> { fav1 };
            var incoming = new[]
            {
                new Favorite
                {
                    Id = sharedId,
                    Type = FavoriteType.Process,
                    SearchText = "GameA",
                    DisplayName = "Game A",
                    ClipCursor = true
                }
            };

            var serializer = new ProfileSerializationService();
            ProfileMergeResult merge = serializer.MergeImportedProfiles(existing, incoming, ProfileConflictResolution.KeepBoth);

            Assert.Equal(2, existing.Count);
            Assert.Equal(1, merge.KeptBothCount);
            Assert.False(string.IsNullOrWhiteSpace(existing[0].Id));
            Assert.False(string.IsNullOrWhiteSpace(existing[1].Id));
            Assert.NotEqual(existing[0].Id, existing[1].Id);
            Assert.Equal("Game A (Imported)", existing[1].DisplayName);
        }

        [Fact]
        public void ProfileSerialization_HandlesDottedExecutableNamesWithAndWithoutExeSuffix()
        {
            var service = new ProfileSerializationService();
            const string json = @"{
  ""schemaVersion"": 1,
  ""profiles"": [
    {
      ""title"": ""Dotted With Exe"",
      ""executableName"": ""game.v1.2.exe"",
      ""sizePositionMode"": ""FullScreen""
    },
    {
      ""title"": ""Dotted Without Exe"",
      ""executableName"": ""game.v1.2"",
      ""sizePositionMode"": ""FullScreen""
    }
  ]
}";

            ProfileImportResult imported = service.ImportFromJson(json);
            Assert.True(imported.Success);
            Assert.Equal(2, imported.Profiles.Count);
            Assert.Equal("game.v1.2", imported.Profiles[0].SearchText);
            Assert.Equal("game.v1.2", imported.Profiles[1].SearchText);
            Assert.True(imported.Profiles[0].Matches("game.v1.2.exe", "Title"));
            Assert.True(imported.Profiles[0].Matches("game.v1.2", "Title"));

            string reExported = service.ExportSingleProfile(imported.Profiles[0]);
            using (JsonDocument doc = JsonDocument.Parse(reExported))
            {
                Assert.Equal("game.v1.2.exe", doc.RootElement.GetProperty("profiles")[0].GetProperty("executableName").GetString());
            }
        }

        [Theory]
        [InlineData("Wildcard")]
        [InlineData("0")]
        [InlineData("99")]
        public void ProfileSerialization_RejectsInvalidMatchType(string invalidMatchType)
        {
            var service = new ProfileSerializationService();
            string json = $@"{{
  ""schemaVersion"": 1,
  ""profiles"": [
    {{
      ""title"": ""Bad MatchType"",
      ""matchType"": ""{invalidMatchType}"",
      ""searchText"": ""SomeGame"",
      ""sizePositionMode"": ""FullScreen""
    }}
  ]
}}";

            ProfileImportResult res = service.ImportFromJson(json);
            Assert.False(res.Success);
            Assert.Empty(res.Profiles);
            Assert.Contains(res.Errors, e => e.Contains("matchType", StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public void ProfileSerialization_RejectsInvalidRegexPattern()
        {
            var service = new ProfileSerializationService();
            const string json = @"{
  ""schemaVersion"": 1,
  ""profiles"": [
    {
      ""title"": ""Broken Regex"",
      ""matchType"": ""Regex"",
      ""searchText"": ""[unclosed"",
      ""sizePositionMode"": ""FullScreen""
    }
  ]
}";

            ProfileImportResult res = service.ImportFromJson(json);
            Assert.False(res.Success);
            Assert.Empty(res.Profiles);
            Assert.NotEmpty(res.Errors);
        }

        [Theory]
        [InlineData(@"{ ""title"": ""Missing Bounds"", ""executableName"": ""Game.exe"", ""sizePositionMode"": ""Custom"" }")]
        [InlineData(@"{ ""title"": ""Zero Width"", ""executableName"": ""Game.exe"", ""sizePositionMode"": ""Custom"", ""customBounds"": { ""x"": 0, ""y"": 0, ""width"": 0, ""height"": 1080 } }")]
        [InlineData(@"{ ""title"": ""Zero Height"", ""executableName"": ""Game.exe"", ""sizePositionMode"": ""Custom"", ""customBounds"": { ""x"": 0, ""y"": 0, ""width"": 1920, ""height"": 0 } }")]
        [InlineData(@"{ ""title"": ""Negative Width"", ""executableName"": ""Game.exe"", ""sizePositionMode"": ""Custom"", ""customBounds"": { ""x"": 0, ""y"": 0, ""width"": -640, ""height"": 480 } }")]
        [InlineData(@"{ ""title"": ""Negative FullScreen Bounds"", ""executableName"": ""Game.exe"", ""sizePositionMode"": ""FullScreen"", ""customBounds"": { ""x"": 0, ""y"": 0, ""width"": -1, ""height"": 480 } }")]
        public void ProfileSerialization_RejectsNonPositiveCustomBounds(string profileJson)
        {
            var service = new ProfileSerializationService();
            string bundleJson = $@"{{
  ""schemaVersion"": 1,
  ""profiles"": [ {profileJson} ]
}}";

            ProfileImportResult res = service.ImportFromJson(bundleJson);
            Assert.False(res.Success);
            Assert.Empty(res.Profiles);
            Assert.NotEmpty(res.Errors);
        }

        [Fact]
        public void ProfileSerialization_RejectsJsonWithoutSchemaVersion()
        {
            var service = new ProfileSerializationService();
            const string unversionedJson = @"{
  ""profiles"": [
    {
      ""title"": ""Legacy Unversioned"",
      ""executableName"": ""Game.exe"",
      ""sizePositionMode"": ""FullScreen""
    }
  ]
}";

            ProfileImportResult res = service.ImportFromJson(unversionedJson);
            Assert.False(res.Success);
            Assert.Equal(0, res.SchemaVersion);
            Assert.Empty(res.Profiles);
            Assert.Contains(res.Errors, e => e.Contains("schemaVersion", StringComparison.OrdinalIgnoreCase));
        }
    }
}
