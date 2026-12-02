// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using BorderlessGaming.Logic.Core;
using BorderlessGaming.Logic.Models;
using BorderlessGaming.Logic.Serialization;
using BorderlessGaming.Logic.Windows;
using Xunit;

namespace BorderlessGaming.Tests
{
    public class ProGamingFeaturesTests : IDisposable
    {
        private readonly string _tempDir;

        public ProGamingFeaturesTests()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "BG_ProGamingTests_" + Guid.NewGuid().ToString("N"));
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
        public void DisplaySleepService_ActivatesOnForegroundFocus_ResetsOnBlurPauseAndDispose()
        {
            var recordedCalls = new List<ExecutionState>();
            IntPtr gameHwnd = new IntPtr(0x1010);
            IntPtr browserHwnd = new IntPtr(0x2020);
            IntPtr currentForeground = browserHwnd;

            using var hookService = new WinEventHookService();
            using var sleepService = new DisplaySleepService(
                hookService,
                flags => recordedCalls.Add(flags),
                () => currentForeground);

            sleepService.RegisterTarget(gameHwnd);
            Assert.False(sleepService.IsPreventingSleep);
            Assert.Empty(recordedCalls);

            // Switch focus to tracked game window
            currentForeground = gameHwnd;
            sleepService.ReevaluateFocus(gameHwnd);
            Assert.True(sleepService.IsPreventingSleep);
            Assert.Single(recordedCalls);
            Assert.Equal(
                ExecutionState.ES_CONTINUOUS | ExecutionState.ES_DISPLAY_REQUIRED | ExecutionState.ES_SYSTEM_REQUIRED,
                recordedCalls[0]);

            // Focus leaves game window -> resets immediately to ES_CONTINUOUS
            currentForeground = browserHwnd;
            sleepService.ReevaluateFocus(browserHwnd);
            Assert.False(sleepService.IsPreventingSleep);
            Assert.Equal(2, recordedCalls.Count);
            Assert.Equal(ExecutionState.ES_CONTINUOUS, recordedCalls[1]);

            // Focus returns -> reactivates
            currentForeground = gameHwnd;
            sleepService.ReevaluateFocus(gameHwnd);
            Assert.True(sleepService.IsPreventingSleep);
            Assert.Equal(3, recordedCalls.Count);

            // Pausing engine resets display sleep state; resuming restores it
            sleepService.IsPaused = true;
            Assert.False(sleepService.IsPreventingSleep);
            Assert.Equal(ExecutionState.ES_CONTINUOUS, recordedCalls[3]);

            sleepService.IsPaused = false;
            Assert.True(sleepService.IsPreventingSleep);
            Assert.Equal(5, recordedCalls.Count);

            // Dispose releases continuously held execution state
            sleepService.Dispose();
            Assert.False(sleepService.IsPreventingSleep);
            Assert.Equal(ExecutionState.ES_CONTINUOUS, recordedCalls[recordedCalls.Count - 1]);
        }

        [Theory]
        [InlineData(null, "Normal")]
        [InlineData("", "Normal")]
        [InlineData("Normal", "Normal")]
        [InlineData("abovenormal", "AboveNormal")]
        [InlineData("Above Normal", "AboveNormal")]
        [InlineData("high", "High")]
        [InlineData("Realtime", "Normal")]
        [InlineData("RealTime", "Normal")]
        [InlineData("Idle", "Normal")]
        public void ProcessPriorityService_NormalizesAndExcludesRealtime(string input, string expected)
        {
            Assert.Equal(expected, ProcessPriorityService.NormalizePriority(input));
        }

        [Fact]
        public void ProcessPriorityService_HandlesNullAndExitedProcessSafely()
        {
            using var priorityService = new ProcessPriorityService();

            Assert.False(priorityService.ApplyPriority(null, "High"));
            Assert.False(priorityService.RestorePriority(0));
            Assert.False(priorityService.RestorePriority(-1));

            // Create and dispose a detached dummy Process object with invalid PID handling
            using var dummy = new Process();
            Assert.False(priorityService.ApplyPriority(dummy, "AboveNormal"));
        }

        [Fact]
        public void ProfileSerialization_RoundTripsProGamingOptions_AndDefaultsLegacyJsonGracefully()
        {
            var serializer = new ProfileSerializationService();
            var profile = new Favorite
            {
                Type = FavoriteType.Process,
                SearchText = "eldenring",
                DisplayName = "Elden Ring",
                PreventDisplaySleep = false,
                ProcessPriority = "High",
                IsEnabled = true,
                BorderlessMode = true
            };

            string exportedJson = serializer.ExportSingleProfile(profile);
            ProfileImportResult roundTrip = serializer.ImportFromJson(exportedJson);

            Assert.True(roundTrip.Success);
            Favorite restored = Assert.Single(roundTrip.Profiles);
            Assert.False(restored.PreventDisplaySleep);
            Assert.Equal("High", restored.ProcessPriority);

            // Legacy JSON without preventDisplaySleep / processPriority fields
            string legacyJson = @"{
  ""schemaVersion"": 1,
  ""profiles"": [
    {
      ""title"": ""Legacy Game"",
      ""executableName"": ""LegacyGame.exe"",
      ""sizePositionMode"": ""FullScreen"",
      ""advancedOptions"": {
        ""clipCursor"": true
      }
    }
  ]
}";
            ProfileImportResult legacyImport = serializer.ImportFromJson(legacyJson);
            Assert.True(legacyImport.Success);
            Favorite legacyFav = Assert.Single(legacyImport.Profiles);
            Assert.True(legacyFav.PreventDisplaySleep);
            Assert.Equal("Normal", legacyFav.ProcessPriority);

            // Clamping explicit Realtime in JSON emits warning and clamps to Normal
            string realtimeJson = @"{
  ""schemaVersion"": 1,
  ""profiles"": [
    {
      ""title"": ""Unsafe Priority Game"",
      ""executableName"": ""Game.exe"",
      ""sizePositionMode"": ""FullScreen"",
      ""advancedOptions"": {
        ""processPriority"": ""Realtime""
      }
    }
  ]
}";
            ProfileImportResult clamped = serializer.ImportFromJson(realtimeJson);
            Assert.True(clamped.Success);
            Assert.NotEmpty(clamped.Warnings);
            Assert.Equal("Normal", Assert.Single(clamped.Profiles).ProcessPriority);
        }

        [Fact]
        public void DpiHelper_CycleMonitor_OrdersDeterministicallyAndWrapsAround()
        {
            var monitors = new[]
            {
                new PhysicalMonitorInfo { DeviceName = @"\\.\DISPLAY3", Bounds = new Rectangle(2560, 0, 1920, 1080) },
                new PhysicalMonitorInfo { DeviceName = @"\\.\DISPLAY2", Bounds = new Rectangle(0, 0, 2560, 1440), IsPrimary = true },
                new PhysicalMonitorInfo { DeviceName = @"\\.\DISPLAY1", Bounds = new Rectangle(-1920, 0, 1920, 1080) }
            };

            List<PhysicalMonitorInfo> ordered = DpiHelper.OrderMonitorsDeterministically(monitors);
            Assert.Equal(@"\\.\DISPLAY1", ordered[0].DeviceName); // X = -1920
            Assert.Equal(@"\\.\DISPLAY2", ordered[1].DeviceName); // X = 0
            Assert.Equal(@"\\.\DISPLAY3", ordered[2].DeviceName); // X = 2560

            // Window on left monitor (-1920..0) cycles -> middle monitor (DISPLAY2)
            PhysicalMonitorInfo next1 = DpiHelper.GetNextMonitorForWindowRect(new Rectangle(-1600, 100, 1280, 720), monitors);
            Assert.NotNull(next1);
            Assert.Equal(@"\\.\DISPLAY2", next1.DeviceName);

            // Window on middle monitor cycles -> right monitor (DISPLAY3)
            PhysicalMonitorInfo next2 = DpiHelper.GetNextMonitorForWindowRect(new Rectangle(100, 100, 1920, 1080), monitors);
            Assert.NotNull(next2);
            Assert.Equal(@"\\.\DISPLAY3", next2.DeviceName);

            // Window on right monitor wraps around -> left monitor (DISPLAY1)
            PhysicalMonitorInfo next3 = DpiHelper.GetNextMonitorForWindowRect(new Rectangle(2600, 50, 1600, 900), monitors);
            Assert.NotNull(next3);
            Assert.Equal(@"\\.\DISPLAY1", next3.DeviceName);

            // Single monitor returns null
            Assert.Null(DpiHelper.GetNextMonitorForWindowRect(new Rectangle(0, 0, 800, 600), new[] { monitors[1] }));
        }

        [Fact]
        public void GlobalHotkeyService_IncludesCycleMonitorAction_UnboundByDefaultAndPersistable()
        {
            string settingsPath = Path.Combine(_tempDir, "settings.json");
            var store = new ModernSettingsStore(settingsPath);
            using var hotkeys = new GlobalHotkeyService(store, (IntPtr _, int _, uint _, uint _, out int err) => { err = 0; return true; }, (_, _) => true);

            var snapshot = hotkeys.GetBindingsSnapshot();
            Assert.True(snapshot.ContainsKey(GlobalHotkeyService.CycleMonitor));
            Assert.False(snapshot[GlobalHotkeyService.CycleMonitor].IsBound);

            HotkeyUpdateResult updated = hotkeys.UpdateBinding(
                new IntPtr(0x9999),
                GlobalHotkeyService.CycleMonitor,
                GlobalHotkeyService.MOD_WIN | GlobalHotkeyService.MOD_SHIFT,
                0x27); // Right Arrow

            Assert.True(updated.Ok);
            Assert.Equal("Shift + Win + Right", updated.Bindings[GlobalHotkeyService.CycleMonitor].Display);

            ModernSettingsDocument reloaded = store.Load();
            Assert.Equal(0x27u, reloaded.Hotkeys[GlobalHotkeyService.CycleMonitor].VirtualKey);
        }
    }
}
