// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System.Collections.Generic;
using System.Text.Json;
using BorderlessGaming.Logic.Models;
using BorderlessGaming.Logic.Serialization;
using Xunit;

namespace BorderlessGaming.Tests
{
    public class ProfileSerializationTests
    {
        [Fact]
        public void ExportSingleAndImport_RoundTripsAllFieldsAndNormalizesExeSuffix()
        {
            var service = new ProfileSerializationService();
            var original = new Favorite
            {
                Type = FavoriteType.Process,
                SearchText = "RelicCOH",
                DisplayName = "Company of Heroes",
                SteamAppId = 228200,
                ExecutablePath = @"C:\Games\COH\RelicCOH.exe",
                IsEnabled = true,
                BorderlessMode = true,
                Size = FavoriteSize.FullScreen,
                ShouldMaximize = true,
                RemoveMenus = true,
                ClipCursor = true,
                MuteInBackground = true,
                DelaySeconds = 7,
                DelayBorderless = true
            };

            string json = service.ExportSingleProfile(original);
            using (JsonDocument doc = JsonDocument.Parse(json))
            {
                Assert.Equal(1, doc.RootElement.GetProperty("schemaVersion").GetInt32());
                var p0 = doc.RootElement.GetProperty("profiles")[0];
                Assert.Equal("RelicCOH.exe", p0.GetProperty("executableName").GetString());
                Assert.Equal("FullScreen", p0.GetProperty("sizePositionMode").GetString());
            }

            ProfileImportResult imported = service.ImportFromJson(json);
            Assert.True(imported.Success);
            Assert.Empty(imported.Errors);
            Assert.Single(imported.Profiles);

            Favorite restored = imported.Profiles[0];
            Assert.Equal("RelicCOH", restored.SearchText);
            Assert.Equal("Company of Heroes", restored.DisplayName);
            Assert.Equal(228200, restored.SteamAppId);
            Assert.True(restored.ClipCursor);
            Assert.True(restored.MuteInBackground);
            Assert.Equal(7, restored.DelaySeconds);
        }

        [Fact]
        public void ImportFromJson_ClampsOutOfRangeDelayAndEmitsWarning()
        {
            var service = new ProfileSerializationService();
            string json = @"{
  ""schemaVersion"": 1,
  ""profiles"": [
    {
      ""title"": ""TooHighDelay"",
      ""executableName"": ""GameA.exe"",
      ""sizePositionMode"": ""FullScreen"",
      ""borderlessDelaySeconds"": 500
    },
    {
      ""title"": ""NegativeDelay"",
      ""executableName"": ""GameB.exe"",
      ""sizePositionMode"": ""NoChange"",
      ""borderlessDelaySeconds"": -10
    }
  ]
}";
            ProfileImportResult res = service.ImportFromJson(json);
            Assert.True(res.Success);
            Assert.Equal(2, res.Profiles.Count);
            Assert.Equal(120, res.Profiles[0].DelaySeconds);
            Assert.Equal(0, res.Profiles[1].DelaySeconds);
            Assert.Equal(2, res.Warnings.Count);
        }

        [Fact]
        public void ImportFromJson_InvalidInputs_ReturnsCleanErrors()
        {
            var service = new ProfileSerializationService();

            Assert.False(service.ImportFromJson("").Success);
            Assert.False(service.ImportFromJson("{ bad json").Success);
            Assert.False(service.ImportFromJson(@"{ ""schemaVersion"": 99, ""profiles"": [] }").Success);
            Assert.False(service.ImportFromJson(@"{ ""schemaVersion"": 1, ""profiles"": [] }").Success);
            Assert.False(service.ImportFromJson(@"{ ""schemaVersion"": 1, ""profiles"": [ { ""title"": ""X"", ""sizePositionMode"": ""InvalidMode"" } ] }").Success);
        }

        [Theory]
        [InlineData(ProfileConflictResolution.Overwrite, 1, 1, 0, 0)]
        [InlineData(ProfileConflictResolution.KeepBoth, 2, 0, 1, 0)]
        [InlineData(ProfileConflictResolution.Skip, 1, 0, 0, 1)]
        public void MergeImportedProfiles_HandlesAllConflictResolutionStrategies(
            ProfileConflictResolution mode,
            int expectedCount,
            int expectedOverwritten,
            int expectedKeptBoth,
            int expectedSkipped)
        {
            var service = new ProfileSerializationService();
            var existing = new List<Favorite>
            {
                new Favorite
                {
                    Type = FavoriteType.Process,
                    SearchText = "OMORI",
                    DisplayName = "OMORI",
                    SteamAppId = 1150690,
                    ClipCursor = false,
                    DelaySeconds = 7
                }
            };

            var incoming = new[]
            {
                new Favorite
                {
                    Type = FavoriteType.Process,
                    SearchText = "OMORI",
                    DisplayName = "OMORI",
                    SteamAppId = 1150690,
                    ClipCursor = true,
                    DelaySeconds = 3
                }
            };

            ProfileMergeResult merge = service.MergeImportedProfiles(existing, incoming, mode);
            Assert.Single(merge.Conflicts);
            Assert.Equal(expectedCount, existing.Count);
            Assert.Equal(expectedOverwritten, merge.OverwrittenCount);
            Assert.Equal(expectedKeptBoth, merge.KeptBothCount);
            Assert.Equal(expectedSkipped, merge.SkippedCount);

            if (mode == ProfileConflictResolution.Overwrite)
            {
                Assert.True(existing[0].ClipCursor);
                Assert.Equal(3, existing[0].DelaySeconds);
            }
            else if (mode == ProfileConflictResolution.KeepBoth)
            {
                Assert.Contains(existing, f => f.DisplayName.Contains("Imported"));
            }
            else if (mode == ProfileConflictResolution.Skip)
            {
                Assert.False(existing[0].ClipCursor);
                Assert.Equal(7, existing[0].DelaySeconds);
            }
        }
    }
}
