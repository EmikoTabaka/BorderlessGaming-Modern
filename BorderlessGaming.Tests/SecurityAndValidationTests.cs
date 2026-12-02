// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using BorderlessGaming.Logic.Models;
using BorderlessGaming.Logic.Serialization;
using BorderlessGaming.Logic.System;
using BorderlessGaming.Logic.Updates;
using BorderlessGaming.Logic.Windows;
using Xunit;

namespace BorderlessGaming.Tests
{
    public class SecurityAndValidationTests : IDisposable
    {
        private readonly string _tempDir;

        public SecurityAndValidationTests()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "BG_SecurityValidationTests_" + Guid.NewGuid().ToString("N"));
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

        private sealed class StubHttpHandler : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

            public Uri LastRequestUri { get; private set; }

            public StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
            {
                _responder = responder;
            }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                LastRequestUri = request.RequestUri;
                return Task.FromResult(_responder(request));
            }
        }

        [Fact]
        public void Config_ExcludeProcessAndIsHidden_IsCaseInsensitiveNullSafeAndDeduplicated()
        {
            var cfg = new Config();

            cfg.ExcludeProcess(null, persist: false);
            cfg.ExcludeProcess("   ", persist: false);
            Assert.Empty(cfg.HiddenProcesses);

            cfg.ExcludeProcess("  Discord  ", persist: false);
            cfg.ExcludeProcess("discord", persist: false);
            cfg.ExcludeProcess("DISCORD", persist: false);

            Assert.Single(cfg.HiddenProcesses);
            Assert.Equal("Discord", cfg.HiddenProcesses[0].Name);
            Assert.True(cfg.IsHidden("Discord"));
            Assert.True(cfg.IsHidden("discord"));
            Assert.True(cfg.IsHidden("  DISCORD "));
            Assert.False(cfg.IsHidden((string)null));
            Assert.False(cfg.IsHidden(string.Empty));
            Assert.False(cfg.IsHidden((Process)null));
        }

        [Fact]
        public void ProfileSerialization_ZeroSecondDelayRoundTripsWithoutRevertingToSeven()
        {
            var service = new ProfileSerializationService();
            var zeroDelayProfile = new Favorite
            {
                Type = FavoriteType.Process,
                SearchText = "InstantGame",
                DisplayName = "Instant Game",
                DelaySeconds = 0,
                DelayBorderless = false
            };

            string json = service.ExportSingleProfile(zeroDelayProfile);
            using (JsonDocument doc = JsonDocument.Parse(json))
            {
                var p0 = doc.RootElement.GetProperty("profiles")[0];
                Assert.Equal(0, p0.GetProperty("borderlessDelaySeconds").GetInt32());
            }

            ProfileImportResult imported = service.ImportFromJson(json);
            Assert.True(imported.Success);
            Assert.Single(imported.Profiles);
            Assert.Equal(0, imported.Profiles[0].DelaySeconds);
            Assert.False(imported.Profiles[0].DelayBorderless);

            // Legacy DelaySeconds = 0 + DelayBorderless = true must still export as 10s.
            var legacyDelayProfile = new Favorite
            {
                Type = FavoriteType.Process,
                SearchText = "LegacyDelayedGame",
                DisplayName = "Legacy Delayed",
                DelaySeconds = 0,
                DelayBorderless = true
            };

            string legacyJson = service.ExportSingleProfile(legacyDelayProfile);
            using (JsonDocument legacyDoc = JsonDocument.Parse(legacyJson))
            {
                var p0 = legacyDoc.RootElement.GetProperty("profiles")[0];
                Assert.Equal(10, p0.GetProperty("borderlessDelaySeconds").GetInt32());
            }
        }

        [Fact]
        public void Favorite_RegexTimeoutPreventsReDoS_AndFromWindowHandlesNull()
        {
            var redosProfile = new Favorite
            {
                Type = FavoriteType.Regex,
                SearchText = "^(a+)+$"
            };

            var sw = Stopwatch.StartNew();
            bool matched = redosProfile.Matches("TestProc", "aaaaaaaaaaaaaaaaaaaaaaaaaaaa!");
            sw.Stop();

            Assert.False(matched);
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2), $"Regex timeout took unexpectedly long: {sw.Elapsed}");

            Favorite fromNull = Favorite.FromWindow(null);
            Assert.NotNull(fromNull);
            Assert.Equal(string.Empty, fromNull.SearchText);
        }

        [Theory]
        [InlineData("../evil")]
        [InlineData("onlyonepart")]
        [InlineData("owner/repo/extra")]
        [InlineData("owner/..")]
        public async Task GitHubUpdateService_SanitizesInvalidRepositorySlugs(string invalidSlug)
        {
            string settingsPath = Path.Combine(_tempDir, $"settings_{Guid.NewGuid():N}.json");
            var store = new ModernSettingsStore(settingsPath);
            var doc = store.Load();
            doc.UpdateRepositorySlug = invalidSlug;
            store.Save(doc);

            string payload = @"{
                ""tag_name"": ""v1.0.0"",
                ""name"": ""v1.0.0"",
                ""html_url"": ""https://github.com/EmikoTabaka/BorderlessGaming-Modern/releases/tag/v1.0.0""
            }";

            var handler = new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            });

            using var client = new HttpClient(handler);
            var updateService = new GitHubUpdateService(store, client);

            Assert.Equal(ModernSettingsDocument.DefaultRepositorySlug, updateService.RepositorySlug);
            await updateService.CheckForUpdatesAsync(force: true);
            Assert.Equal(
                $"https://api.github.com/repos/{ModernSettingsDocument.DefaultRepositorySlug}/releases/latest",
                handler.LastRequestUri?.ToString());
        }

        [Theory]
        [InlineData("http://github.com/EmikoTabaka/BorderlessGaming-Modern/releases")]
        [InlineData("https://evil.example/release")]
        [InlineData("ftp://github.com/EmikoTabaka/BorderlessGaming-Modern")]
        public async Task GitHubUpdateService_RejectsInsecureOrNonGitHubReleaseUrls(string maliciousUrl)
        {
            string settingsPath = Path.Combine(_tempDir, $"settings_{Guid.NewGuid():N}.json");
            var store = new ModernSettingsStore(settingsPath);
            string payload = $@"{{
                ""tag_name"": ""v2.0.0"",
                ""name"": ""v2.0.0"",
                ""html_url"": ""{maliciousUrl}""
            }}";

            var handler = new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            });

            using var client = new HttpClient(handler);
            var updateService = new GitHubUpdateService(store, client, currentVersionOverride: new Version(1, 0, 0));

            UpdateCheckResult result = await updateService.CheckForUpdatesAsync(force: true);
            Assert.Equal(UpdateCheckStatus.UpdateAvailable, result.Status);
            Assert.Equal(
                $"https://github.com/{ModernSettingsDocument.DefaultRepositorySlug}/releases",
                result.ReleaseUrl);
        }

        [Fact]
        public void Security_LoadConfigFile_BacksUpCorruptJsonAndPreservesLockedConfigFile()
        {
            string configPath = Path.Combine(_tempDir, "config.json");
            const string corruptJson = "{ broken-json";
            File.WriteAllText(configPath, corruptJson, new UTF8Encoding(false));

            Config recovered = Security.LoadConfigFile(configPath);
            Assert.NotNull(recovered);
            Assert.True(File.Exists(configPath + ".corrupt.bak"));
            Assert.Equal(corruptJson, File.ReadAllText(configPath + ".corrupt.bak"));

            // Now save a real favorite, lock config.json exclusively, and verify LoadConfigFile does not wipe it.
            var validCfg = new Config
            {
                Favorites = new List<Favorite>
                {
                    new Favorite { Type = FavoriteType.Process, SearchText = "ProtectedGame", DisplayName = "Protected Game" }
                }
            };
            Security.SaveConfig(validCfg, configPath);

            using (var lockStream = new FileStream(configPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Config duringLock = Security.LoadConfigFile(configPath);
                Assert.NotNull(duringLock);
            }

            Config reloadedAfterUnlock = Security.LoadConfigFile(configPath);
            Assert.Single(reloadedAfterUnlock.Favorites);
            Assert.Equal("ProtectedGame", reloadedAfterUnlock.Favorites[0].SearchText);
        }

        [Fact]
        public void CursorClipService_ReevaluateFocusWithInactiveTargets_DoesNotMarkClipped()
        {
            using var clipService = new CursorClipService();
            IntPtr trackedGame = new IntPtr(0x12345);
            IntPtr unrelatedApp = new IntPtr(0x54321);

            clipService.RegisterProfileTarget(trackedGame);
            Assert.False(clipService.IsClipped);

            // Focusing an unrelated window while no clip is active must not throw or falsely mark clipped.
            clipService.ReevaluateFocus(unrelatedApp);
            Assert.False(clipService.IsClipped);
            Assert.Equal(IntPtr.Zero, clipService.CurrentClippedWindow);
        }

        [Fact]
        public void AppEnvironment_SeparatesElevatedAndStandardWebView2UserDataFolders()
        {
            string standard = AppEnvironment.ResolveWebView2UserDataFolder(false, localAppData: @"C:\Local", isElevated: false);
            string admin = AppEnvironment.ResolveWebView2UserDataFolder(false, localAppData: @"C:\Local", isElevated: true);
            Assert.NotEqual(standard, admin);
            Assert.EndsWith("WebView2", standard, StringComparison.OrdinalIgnoreCase);
            Assert.EndsWith("WebView2-Admin", admin, StringComparison.OrdinalIgnoreCase);

            string portableStd = AppEnvironment.ResolveWebView2UserDataFolder(true, baseDirectory: @"D:\BG", isElevated: false);
            string portableAdmin = AppEnvironment.ResolveWebView2UserDataFolder(true, baseDirectory: @"D:\BG", isElevated: true);
            Assert.NotEqual(portableStd, portableAdmin);
        }
    }
}
