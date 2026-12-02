// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;
using BorderlessGaming.Forms;
using BorderlessGaming.Logic.Models;
using BorderlessGaming.Logic.System;
using BorderlessGaming.Logic.Windows;
using BorderlessGaming.Logic.Windows.Audio;
using Xunit;

namespace BorderlessGaming.Tests
{
    public class AudioAndUacInteropTests : IDisposable
    {
        private readonly string _tempDir;

        public AudioAndUacInteropTests()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "BG_AudioUacTests_" + Guid.NewGuid().ToString("N"));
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

        [Fact]
        public void Config_SchemaVersion_WritesVersionOneAndLoadsLegacyConfigWithoutSchemaVersion()
        {
            string configPath = Path.Combine(_tempDir, "config.json");
            var cfg = new Config
            {
                Favorites = new List<Favorite>
                {
                    new Favorite { Type = FavoriteType.Process, SearchText = "SomeGame", DisplayName = "Some Game" }
                }
            };

            Security.SaveConfig(cfg, configPath);
            using (JsonDocument doc = JsonDocument.Parse(File.ReadAllText(configPath, Encoding.UTF8)))
            {
                Assert.True(doc.RootElement.TryGetProperty("schemaVersion", out JsonElement verElem));
                Assert.Equal(Config.CurrentSchemaVersion, verElem.GetInt32());
                Assert.Equal(1, verElem.GetInt32());
            }

            const string legacyWithoutSchema = @"{
  ""Favorites"": [
    {
      ""Type"": ""Title"",
      ""SearchText"": ""Legacy Game Window"",
      ""DisplayName"": ""Legacy Game""
    }
  ],
  ""AppSettings"": {
    ""CloseToTray"": true
  }
}";
            File.WriteAllText(configPath, legacyWithoutSchema, new UTF8Encoding(false));
            Config loadedLegacy = Security.LoadConfigFile(configPath);
            Assert.Equal(Config.CurrentSchemaVersion, loadedLegacy.SchemaVersion);
            Assert.Single(loadedLegacy.Favorites);
            Assert.Equal("Legacy Game Window", loadedLegacy.Favorites[0].SearchText);
            Assert.True(loadedLegacy.AppSettings.CloseToTray);

            const string zeroSchemaJson = @"{ ""schemaVersion"": 0, ""Favorites"": [] }";
            File.WriteAllText(configPath, zeroSchemaJson, new UTF8Encoding(false));
            Config normalizedZero = Security.LoadConfigFile(configPath);
            Assert.Equal(Config.CurrentSchemaVersion, normalizedZero.SchemaVersion);
        }

        [Fact]
        public void WasapiAudioService_DoesSessionMatchTarget_MatchesExactChildGrandchildNormalizedNameAndGuardsCycles()
        {
            var parentByPid = new Dictionary<int, int>
            {
                { 1000, 500 },   // Bootstrapper/Game parent (500 = Steam)
                { 1050, 1000 },  // Direct child audio/worker process
                { 1080, 1050 },  // Grandchild audio process
                { 600, 500 },    // Sibling launcher process
                { 10, 20 },      // Cycle A
                { 20, 10 }       // Cycle B
            };

            var processNameByPid = new Dictionary<int, string>
            {
                { 500, "steam" },
                { 1000, "mygame-win64-shipping" },
                { 1050, "mygame_audio_helper" },
                { 1080, "ue5_renderer" },
                { 2000, "MyGame-Win64-Shipping.exe" },
                { 600, "steamwebhelper" }
            };

            Assert.True(WasapiAudioService.DoesSessionMatchTarget(
                1000, 1000, "MyGame-Win64-Shipping", parentByPid, processNameByPid));

            Assert.True(WasapiAudioService.DoesSessionMatchTarget(
                1050, 1000, "MyGame-Win64-Shipping", parentByPid, processNameByPid));

            Assert.True(WasapiAudioService.DoesSessionMatchTarget(
                1080, 1000, "MyGame-Win64-Shipping", parentByPid, processNameByPid));

            // Sibling and parent launcher processes must NOT be muted alongside the game
            Assert.False(WasapiAudioService.DoesSessionMatchTarget(
                500, 1000, "MyGame-Win64-Shipping", parentByPid, processNameByPid));
            Assert.False(WasapiAudioService.DoesSessionMatchTarget(
                600, 1000, "MyGame-Win64-Shipping", parentByPid, processNameByPid));

            // Cyclic parent references must terminate safely
            Assert.False(WasapiAudioService.DoesSessionMatchTarget(
                10, 1000, "MyGame-Win64-Shipping", parentByPid, processNameByPid));

            // Normalized executable name match handles path + .exe + casing
            Assert.True(WasapiAudioService.DoesSessionMatchTarget(
                2000, 1000, @"C:\Games\MyGame\MyGame-Win64-Shipping.exe", parentByPid, processNameByPid));

            Assert.False(WasapiAudioService.DoesSessionMatchTarget(0, 1000, "game", parentByPid, processNameByPid));
            Assert.False(WasapiAudioService.DoesSessionMatchTarget(1000, 0, "game", parentByPid, processNameByPid));
        }

        [Fact]
        public void WasapiAudioService_Dispose_AlwaysUnmutesTrackedSessions()
        {
            var muteCalls = new List<(int Pid, bool Muted)>();
            var sessionMuteState = new Dictionary<int, bool>();

            var snapshot = new WasapiAudioService.ProcessSnapshot(
                new Dictionary<int, int>
                {
                    { 1050, 1000 }
                },
                new Dictionary<int, string>
                {
                    { 1000, "gamebootstrapper" },
                    { 1050, "unreal_audio_child" },
                    { 9999, "explorer" }
                });

            var audioService = new WasapiAudioService(
                hookService: null,
                sessionMuteOverride: (pid, mute) =>
                {
                    muteCalls.Add((pid, mute));
                    sessionMuteState[pid] = mute;
                    return true;
                },
                snapshotProvider: () => snapshot);

            IntPtr fakeGameHwnd = new IntPtr(0xABC123);
            audioService.RegisterTarget(fakeGameHwnd, 1000, "GameBootstrapper.exe");

            // Switching focus to unrelated process mutes parent & child session PIDs
            audioService.EvaluateFocusWithPid(9999);
            Assert.True(audioService.IsProcessMuted(1000));
            Assert.True(sessionMuteState.GetValueOrDefault(1050));

            // Focusing child process unmutes both
            audioService.EvaluateFocusWithPid(1050);
            Assert.False(audioService.IsProcessMuted(1000));
            Assert.False(sessionMuteState.GetValueOrDefault(1050));

            // Moving focus back away re-mutes child audio before Dispose
            audioService.EvaluateFocusWithPid(9999);
            Assert.True(sessionMuteState.GetValueOrDefault(1050));

            audioService.Dispose();

            Assert.Equal(0, audioService.MutedProcessCount);
            Assert.Equal(0, audioService.MutedSessionCount);
            Assert.False(sessionMuteState.GetValueOrDefault(1050));
            Assert.False(sessionMuteState.GetValueOrDefault(1000));
            Assert.Contains((1050, false), muteCalls);
        }

        [Theory]
        [InlineData(false, false, false, false)]
        [InlineData(false, true, false, true)]
        [InlineData(false, false, true, true)]
        [InlineData(false, true, true, true)]
        [InlineData(true, false, false, false)]
        [InlineData(true, true, false, false)]
        [InlineData(true, true, true, false)]
        public void Uac_RequiresAdminElevationAndAccessDeniedHelpers_WorkCorrectly(
            bool isAppElevated,
            bool targetIsElevated,
            bool accessDeniedObserved,
            bool expectedRequiresAdmin)
        {
            Assert.Equal(
                expectedRequiresAdmin,
                Uac.RequiresAdminElevation(isAppElevated, targetIsElevated, accessDeniedObserved));
        }

        [Fact]
        public void Uac_AccessDeniedErrorHelpers_ValidateWin32ErrorCodes()
        {
            Assert.True(Uac.IsAccessDenied(5));
            Assert.False(Uac.IsAccessDenied(0));
            Assert.True(Uac.IsAccessDeniedException(new Win32Exception(5)));
            Assert.False(Uac.IsAccessDeniedException(new Win32Exception(2)));
            Assert.False(Uac.IsAccessDeniedException(null));
            Assert.False(Uac.IsWindowProcessElevated(IntPtr.Zero));
        }

        [Fact]
        public void SingleInstanceService_AllowActivationMessageForWindow_HandlesInvalidAndValidHandles()
        {
            string suffix = Guid.NewGuid().ToString("N");
            using var service = new SingleInstanceService(
                $@"Local\BG_UipiTest_{suffix}",
                $"BG_UipiMsg_{suffix}");

            Assert.False(service.AllowActivationMessageForWindow(IntPtr.Zero));

            var window = new NativeWindow();
            window.CreateHandle(new CreateParams());
            try
            {
                Assert.NotEqual(IntPtr.Zero, window.Handle);
                Assert.True(service.AllowActivationMessageForWindow(window.Handle));
            }
            finally
            {
                window.DestroyHandle();
            }
        }

        [Fact]
        public void IsolationIdentifiers_DoNotCollideWithOriginal960()
        {
            string localData = AppEnvironment.ResolveDataPath(false, localAppData: @"C:\Local");
            Assert.Equal(Path.Combine(@"C:\Local", "BorderlessGamingModern"), localData);

            string webViewFolder = AppEnvironment.ResolveWebView2UserDataFolder(
                isPortable: false,
                localAppData: @"C:\Local",
                isElevated: false);
            Assert.Equal(Path.Combine(@"C:\Local", "BorderlessGamingModern", "WebView2"), webViewFolder);

            Assert.Equal("BorderlessGamingModern", AutoStart.TaskName);
            Assert.Equal("BorderlessGamingModern", AutoStart.ValueName);
            Assert.Contains("Modern", SingleInstanceService.DefaultMutexName, StringComparison.Ordinal);
            Assert.Contains("Modern", SingleInstanceService.DefaultActivateMessageName, StringComparison.Ordinal);
        }

        [Fact]
        public void ScreenRegionSelectorForm_UsesAutoScaleModeNone()
        {
            using var form = new ScreenRegionSelectorForm("en");
            Assert.Equal(AutoScaleMode.None, form.AutoScaleMode);
        }
    }
}
