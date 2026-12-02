// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Collections.Generic;
using System.IO;
using BorderlessGaming.Logic.Localization;
using BorderlessGaming.Logic.Models;
using BorderlessGaming.Logic.Serialization;
using BorderlessGaming.Logic.System;
using BorderlessGaming.Logic.Windows;
using BorderlessGaming.Services;
using Xunit;

namespace BorderlessGaming.Tests
{
    public class DomainLogicEdgeCaseTests : IDisposable
    {
        private readonly string _tempRoot;

        public DomainLogicEdgeCaseTests()
        {
            _tempRoot = Path.Combine(Path.GetTempPath(), "BG_DomainTests_" + Guid.NewGuid().ToString("N"));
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

        private static LanguageCatalogService CreateLoadedCatalog()
        {
            string langDir = LanguageCatalogService.ResolveDefaultBuiltInLanguagesDirectory();
            var catalog = new LanguageCatalogService(langDir, userLanguagesDir: string.Empty);
            catalog.DiscoverLanguages();
            return catalog;
        }

        [Fact]
        public void ProfileSerialization_ValidationErrorsAndWarnings_UseConfiguredLanguage()
        {
            LanguageCatalogService catalog = CreateLoadedCatalog();
            var enService = new ProfileSerializationService(catalog, () => "en");
            var plService = new ProfileSerializationService(catalog, () => "pl");

            // 1. Empty JSON
            ProfileImportResult enEmpty = enService.ImportFromJson("   ");
            ProfileImportResult plEmpty = plService.ImportFromJson("   ");
            Assert.False(enEmpty.Success);
            Assert.False(plEmpty.Success);
            Assert.Equal("JSON content is empty.", enEmpty.Errors[0]);
            Assert.Equal("Zawartość pliku JSON jest pusta.", plEmpty.Errors[0]);

            // 2. Invalid JSON
            ProfileImportResult enBadJson = enService.ImportFromJson("{ not valid");
            ProfileImportResult plBadJson = plService.ImportFromJson("{ not valid");
            Assert.Contains("Invalid JSON format:", enBadJson.Errors[0]);
            Assert.Contains("Nieprawidłowy format JSON:", plBadJson.Errors[0]);

            // 3. Unsupported schemaVersion
            string futureSchema = @"{ ""schemaVersion"": 99, ""profiles"": [] }";
            Assert.Contains("Unsupported 'schemaVersion': 99", enService.ImportFromJson(futureSchema).Errors[0]);
            Assert.Contains("Nieobsługiwana wersja schematu 'schemaVersion': 99", plService.ImportFromJson(futureSchema).Errors[0]);

            // 4. Missing profiles
            string noProfiles = @"{ ""schemaVersion"": 1, ""profiles"": [] }";
            Assert.Equal("The JSON file does not contain any profiles.", enService.ImportFromJson(noProfiles).Errors[0]);
            Assert.Equal("Plik JSON nie zawiera żadnych profili.", plService.ImportFromJson(noProfiles).Errors[0]);

            // 5. Missing identifier + invalid sizePositionMode
            string invalidItems = @"{
              ""schemaVersion"": 1,
              ""profiles"": [
                { ""enabled"": true },
                { ""title"": ""Test"", ""executableName"": ""test.exe"", ""sizePositionMode"": ""BogusMode"" }
              ]
            }";
            ProfileImportResult enItemErr = enService.ImportFromJson(invalidItems);
            ProfileImportResult plItemErr = plService.ImportFromJson(invalidItems);
            Assert.False(enItemErr.Success);
            Assert.Equal(2, enItemErr.Errors.Count);
            Assert.Contains("must specify 'title', 'executableName', or 'searchText'", enItemErr.Errors[0]);
            Assert.Contains("invalid 'sizePositionMode'", enItemErr.Errors[1]);
            Assert.Equal(2, plItemErr.Errors.Count);
            Assert.Contains("musi określać", plItemErr.Errors[0]);
            Assert.Contains("nieprawidłową wartość 'sizePositionMode'", plItemErr.Errors[1]);

            // 6. Clamped delay, invalid targetMonitor, Realtime blocked
            string warningsDoc = @"{
              ""schemaVersion"": 1,
              ""profiles"": [
                {
                  ""title"": ""MyGame"",
                  ""executableName"": ""mygame.exe"",
                  ""borderlessDelaySeconds"": 500,
                  ""useCurrentMonitor"": false,
                  ""targetMonitor"": ""not-a-rect"",
                  ""processPriority"": ""Realtime""
                }
              ]
            }";
            ProfileImportResult enWarn = enService.ImportFromJson(warningsDoc);
            ProfileImportResult plWarn = plService.ImportFromJson(warningsDoc);
            Assert.True(enWarn.Success);
            Assert.True(plWarn.Success);
            Assert.Equal(3, enWarn.Warnings.Count);
            Assert.Equal(3, plWarn.Warnings.Count);
            Assert.Contains("was clamped to 120", enWarn.Warnings[0]);
            Assert.Contains("została ograniczona do 120", plWarn.Warnings[0]);
            Assert.Contains("ignored invalid 'targetMonitor'", enWarn.Warnings[1]);
            Assert.Contains("zignorowano nieprawidłową wartość 'targetMonitor'", plWarn.Warnings[1]);
            Assert.Contains("'Realtime' priority is disabled", enWarn.Warnings[2]);
            Assert.Contains("ustawiono 'Normal'", plWarn.Warnings[2]);
            Assert.Equal(120, enWarn.Profiles[0].DelaySeconds);
            Assert.Equal(ProcessPriorityService.PriorityNormal, enWarn.Profiles[0].ProcessPriority);
            Assert.Null(enWarn.Profiles[0].FavScreen);
        }

        [Fact]
        public void ProfileSerialization_CustomBoundsOffsetsAndKeepBothNumbering_RoundTripCorrectly()
        {
            var service = new ProfileSerializationService();
            var original = new Favorite
            {
                Type = FavoriteType.Process,
                SearchText = "cybergame",
                DisplayName = "Cyber Game",
                Size = FavoriteSize.SpecificSize,
                ShouldMaximize = false,
                PositionX = 120,
                PositionY = 80,
                PositionW = 1600,
                PositionH = 900,
                OffsetL = 4,
                OffsetT = 8,
                OffsetR = -4,
                OffsetB = -8,
                IsEnabled = true,
                BorderlessMode = true
            };

            string json = service.ExportSingleProfile(original);
            ProfileImportResult parsed = service.ImportFromJson(json);
            Assert.True(parsed.Success);
            Favorite loaded = Assert.Single(parsed.Profiles);
            Assert.Equal(FavoriteSize.SpecificSize, loaded.Size);
            Assert.Equal(120, loaded.PositionX);
            Assert.Equal(80, loaded.PositionY);
            Assert.Equal(1600, loaded.PositionW);
            Assert.Equal(900, loaded.PositionH);
            Assert.Equal(4, loaded.OffsetL);
            Assert.Equal(8, loaded.OffsetT);
            Assert.Equal(-4, loaded.OffsetR);
            Assert.Equal(-8, loaded.OffsetB);

            var existing = new List<Favorite>
            {
                new Favorite { Type = FavoriteType.Process, SearchText = "cybergame", DisplayName = "Cyber Game" }
            };

            ProfileMergeResult firstMerge = service.MergeImportedProfiles(
                existing,
                new[] { new Favorite { Type = FavoriteType.Process, SearchText = "cybergame", DisplayName = "Cyber Game" } },
                ProfileConflictResolution.KeepBoth);
            ProfileMergeResult secondMerge = service.MergeImportedProfiles(
                existing,
                new[] { new Favorite { Type = FavoriteType.Process, SearchText = "cybergame", DisplayName = "Cyber Game" } },
                ProfileConflictResolution.KeepBoth);

            Assert.Equal(1, firstMerge.KeptBothCount);
            Assert.Equal(1, secondMerge.KeptBothCount);
            Assert.Equal(3, existing.Count);
            Assert.Equal("Cyber Game (Imported)", existing[1].DisplayName);
            Assert.Equal("Cyber Game (Imported 2)", existing[2].DisplayName);
        }

        [Theory]
        [InlineData(0u, 0u, true)]     // Clear
        [InlineData(0u, 0x70u, true)]  // F1
        [InlineData(0u, 0x7Bu, true)]  // F12
        [InlineData(0u, 0x91u, true)]  // ScrollLock
        [InlineData(0u, 0x13u, true)]  // Pause
        [InlineData(0u, 0x2Du, true)]  // Insert
        [InlineData(0u, 0x24u, true)]  // Home
        [InlineData(0u, 0x23u, true)]  // End
        [InlineData(0u, 0x41u, false)] // Standalone 'A' not allowed without modifier
        [InlineData(0x02u, 0x41u, true)] // Ctrl+A
        [InlineData(0x02u, 0x11u, false)] // Modifier-only Ctrl
        [InlineData(0x08u, 0x5Bu, false)] // Modifier-only LWin
        [InlineData(0x02u, 0xFFu, false)] // Out-of-range VK
        public void GlobalHotkeyService_ValidateBinding_EnforcesPureValidationRules(
            uint modifiers,
            uint vk,
            bool expectedValid)
        {
            bool ok = GlobalHotkeyService.ValidateBinding(modifiers, vk, out string errCode);
            Assert.Equal(expectedValid, ok);
            if (!expectedValid)
            {
                Assert.Equal("invalid", errCode);
            }
        }

        [Fact]
        public void GlobalHotkeyService_DetectsConflictsAndHandlesCorruptUnknownSettingsJson()
        {
            string settingsPath = Path.Combine(_tempRoot, "settings.json");

            // 1. Corrupt non-JSON falls back cleanly to defaults
            File.WriteAllText(settingsPath, "{ broken json ###");
            var store = new ModernSettingsStore(settingsPath);
            ModernSettingsDocument recovered = store.Load();
            Assert.NotNull(recovered);
            Assert.False(string.IsNullOrWhiteSpace(recovered.Language));
            Assert.True(recovered.Hotkeys.ContainsKey(GlobalHotkeyService.ToggleBorderless));

            // 2. Unknown hotkey action keys are ignored and cleared bindings normalize
            File.WriteAllText(settingsPath, @"{
              ""language"": ""en"",
              ""hotkeys"": {
                ""unknownFutureAction"": { ""modifiers"": 2, ""virtualKey"": 70, ""display"": ""Ctrl+F"" },
                ""togglePauseEngine"": { ""modifiers"": 4, ""virtualKey"": 0, ""display"": ""stale"" }
              }
            }");
            ModernSettingsDocument cleaned = store.Load();
            Assert.False(cleaned.Hotkeys.ContainsKey("unknownFutureAction"));
            Assert.Equal(0u, cleaned.Hotkeys[GlobalHotkeyService.TogglePauseEngine].Modifiers);
            Assert.Equal(string.Empty, cleaned.Hotkeys[GlobalHotkeyService.TogglePauseEngine].Display);

            // 3. Duplicate and Windows error 1409 handling without touching real OS hooks
            bool simulateAlreadyRegistered = false;
            using var service = new GlobalHotkeyService(
                store,
                registerFunc: (IntPtr h, int id, uint m, uint vk, out int err) =>
                {
                    if (simulateAlreadyRegistered)
                    {
                        err = GlobalHotkeyService.ERROR_HOTKEY_ALREADY_REGISTERED;
                        return false;
                    }
                    err = 0;
                    return true;
                },
                unregisterFunc: (IntPtr h, int id) => true);

            HotkeyUpdateResult dup = service.UpdateBinding(
                new IntPtr(1),
                GlobalHotkeyService.CycleMonitor,
                GlobalHotkeyService.MOD_WIN,
                0x75u); // already bound to toggleBorderless by default
            Assert.False(dup.Ok);
            Assert.Equal("duplicate", dup.ErrorCode);
            Assert.Equal(GlobalHotkeyService.ToggleBorderless, dup.ConflictingAction);

            simulateAlreadyRegistered = true;
            HotkeyUpdateResult osConflict = service.UpdateBinding(
                new IntPtr(1),
                GlobalHotkeyService.CycleMonitor,
                GlobalHotkeyService.MOD_CONTROL | GlobalHotkeyService.MOD_ALT,
                0x4Du);
            Assert.False(osConflict.Ok);
            Assert.Equal("alreadyRegistered", osConflict.ErrorCode);
        }

        [Fact]
        public void Favorite_Matches_HandlesExeNormalizationTrimmedTitleInvalidRegexAndBlankTarget()
        {
            var procFav = new Favorite { Type = FavoriteType.Process, SearchText = "MyGame" };
            Assert.True(procFav.Matches("mygame.EXE", "Window"));
            Assert.True(procFav.Matches("MYGAME", "Window"));
            Assert.False(procFav.Matches(null, "MyGame"));
            Assert.False(procFav.Matches("othergame.exe", "Window"));

            var titleFav = new Favorite { Type = FavoriteType.Title, SearchText = "  Elden Ring  " };
            Assert.True(titleFav.Matches("eldenring", "elden ring"));
            Assert.False(titleFav.Matches("eldenring", "Elden Ring DLC"));

            var invalidRegex = new Favorite { Type = FavoriteType.Regex, SearchText = "[unclosed" };
            Assert.False(invalidRegex.Matches("game", "Any Window Title"));

            var blankFav = new Favorite { Type = FavoriteType.Process, SearchText = "   " };
            Assert.False(blankFav.Matches("game", "Game"));
        }
    }

    [Collection("IconHelperCache")]
    public class IconHelperNegativeCacheTests : IDisposable
    {
        public IconHelperNegativeCacheTests()
        {
            IconHelper.ClearCache();
        }

        public void Dispose()
        {
            IconHelper.ClearCache();
        }

        [Fact]
        public void IconHelper_NegativeCache_RespectsTtlPutInvalidationAndBoundedCapacity()
        {
            DateTime t0 = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
            IconHelper.RecordNegativeCache("missing_app", t0);

            Assert.True(IconHelper.IsNegativelyCached("MISSING_APP", t0.AddMinutes(IconHelper.NegativeCacheTtlMinutes - 1)));
            Assert.False(IconHelper.IsNegativelyCached("missing_app", t0.AddMinutes(IconHelper.NegativeCacheTtlMinutes + 1)));

            IconHelper.RecordNegativeCache("late_loaded_app", t0);
            Assert.True(IconHelper.IsNegativelyCached("late_loaded_app", t0.AddSeconds(5)));

            IconHelper.PutInCache("late_loaded_app", IconHelper.GetFallbackPngBytes());
            Assert.False(IconHelper.IsNegativelyCached("late_loaded_app", t0.AddSeconds(10)));

            // Overfill beyond MaxCacheEntries; earliest timestamps should be evicted cleanly
            int total = IconHelper.MaxCacheEntries + 20;
            for (int i = 0; i < total; i++)
            {
                IconHelper.RecordNegativeCache($"neg_{i}", t0.AddSeconds(i));
            }

            Assert.False(IconHelper.IsNegativelyCached("neg_0", t0.AddSeconds(total)));
            Assert.True(IconHelper.IsNegativelyCached($"neg_{total - 1}", t0.AddSeconds(total)));
        }
    }
}
