// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using BorderlessGaming.Forms;
using BorderlessGaming.Logic.Models;
using BorderlessGaming.Logic.Windows;
using Xunit;

namespace BorderlessGaming.Tests
{
    public class ConfigPersistenceAndRegionTests : IDisposable
    {
        private readonly string _tempDir;
        private readonly string _configPath;

        public ConfigPersistenceAndRegionTests()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "BG_CfgTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            _configPath = Path.Combine(_tempDir, "config.json");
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
        public void Security_SaveAndLoadConfig_RoundTripsAllModelsAndIgnoresRuntimeFields()
        {
            var cfg = new Config
            {
                Favorites = new List<Favorite>
                {
                    new Favorite
                    {
                        Type = FavoriteType.Regex,
                        Size = FavoriteSize.SpecificSize,
                        SearchText = "Cyberpunk.*",
                        DisplayName = "Cyberpunk 2077",
                        FavScreen = PRectangle.ToPRectangle(new Rectangle(-1920, 0, 1920, 1080)),
                        PositionX = 100,
                        PositionY = 50,
                        PositionW = 1600,
                        PositionH = 900,
                        TopMost = true,
                        MuteInBackground = true,
                        ClipCursor = true,
                        PreventDisplaySleep = true,
                        ProcessPriority = "High",
                        IsRunning = true,
                        RunningId = 4242
                    }
                },
                HiddenProcesses = new List<HiddenProcess>
                {
                    new HiddenProcess { Name = "discord" }
                },
                AppSettings = new AppSettings
                {
                    CloseToTray = true,
                    StartMinimized = true,
                    HideBalloonTips = true,
                    DefaultCulture = "pl-PL"
                }
            };

            Security.SaveConfig(cfg, _configPath);
            string json = File.ReadAllText(_configPath);
            Assert.DoesNotContain("\"IsRunning\"", json);
            Assert.DoesNotContain("\"RunningId\"", json);
            Assert.DoesNotContain("\"StartupOptions\"", json);

            Config loaded = Security.LoadConfigFile(_configPath);
            Assert.Single(loaded.Favorites);
            Favorite fav = loaded.Favorites[0];
            Assert.Equal(FavoriteType.Regex, fav.Type);
            Assert.Equal(FavoriteSize.SpecificSize, fav.Size);
            Assert.Equal("Cyberpunk 2077", fav.DisplayName);
            Assert.Equal(new PRectangle { X = -1920, Y = 0, Width = 1920, Height = 1080 }, fav.FavScreen);
            Assert.Equal("High", fav.ProcessPriority);
            Assert.False(fav.IsRunning);
            Assert.Equal(0, fav.RunningId);
            Assert.Single(loaded.HiddenProcesses);
            Assert.Equal("discord", loaded.HiddenProcesses[0].Name);
            Assert.True(loaded.AppSettings.CloseToTray);
            Assert.Equal("pl-PL", loaded.AppSettings.DefaultCulture);
        }

        [Fact]
        public void Security_LoadConfigFile_RecoversCleanlyFromMissingOrCorruptJson()
        {
            Config createdFromMissing = Security.LoadConfigFile(_configPath);
            Assert.True(File.Exists(_configPath));
            Assert.Empty(createdFromMissing.Favorites);
            Assert.NotNull(createdFromMissing.AppSettings);

            File.WriteAllText(_configPath, "{ not-valid-json !!!");
            Config recovered = Security.LoadConfigFile(_configPath);
            Assert.Empty(recovered.Favorites);
            Assert.NotNull(recovered.HiddenProcesses);
            Assert.NotNull(recovered.AppSettings);
            Assert.DoesNotContain("not-valid-json", File.ReadAllText(_configPath));
        }

        [Fact]
        public void ScreenRegionSelector_NormalizeAndVirtualBounds_HandlesReverseDragsAndNegativeMonitors()
        {
            Rectangle normalized = ScreenRegionSelectorForm.NormalizeSelection(
                new Point(900, 700),
                new Point(200, 150));
            Assert.Equal(new Rectangle(200, 150, 700, 550), normalized);

            var virtualDesktop = new Rectangle(-1920, -120, 4480, 1560);
            (Point topLeft, Point bottomRight) = ScreenRegionSelectorForm.ToVirtualScreenBounds(
                normalized,
                virtualDesktop);

            Assert.Equal(new Point(-1720, 30), topLeft);
            Assert.Equal(new Point(-1020, 580), bottomRight);
        }
    }
}
