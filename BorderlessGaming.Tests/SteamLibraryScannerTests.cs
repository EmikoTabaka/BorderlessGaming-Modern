// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.IO;
using System.Linq;
using BorderlessGaming.Logic.Steam;
using Xunit;

namespace BorderlessGaming.Tests
{
    public class SteamLibraryScannerTests : IDisposable
    {
        private readonly string _tempRoot;

        public SteamLibraryScannerTests()
        {
            _tempRoot = Path.Combine(Path.GetTempPath(), "BG_SteamScannerTests_" + Guid.NewGuid().ToString("N"));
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

        [Fact]
        public void ScanInstalledGames_FiltersUninstalledAndRedistributables_AndRanksExecutables()
        {
            string steamRoot = Path.Combine(_tempRoot, "SteamMain");
            string libDrive2 = Path.Combine(_tempRoot, "DriveD_Steam");
            string steamApps1 = Path.Combine(steamRoot, "steamapps");
            string steamApps2 = Path.Combine(libDrive2, "steamapps");
            Directory.CreateDirectory(steamApps1);
            Directory.CreateDirectory(steamApps2);

            File.WriteAllText(Path.Combine(steamApps1, "libraryfolders.vdf"), $@"
""libraryfolders""
{{
    ""0"" {{ ""path"" ""{steamRoot.Replace("\\", "\\\\")}"" }}
    ""1"" {{ ""path"" ""{libDrive2.Replace("\\", "\\\\")}"" }}
}}");

            // 1. Steamworks Common Redistributables (228980) -> MUST be excluded
            File.WriteAllText(Path.Combine(steamApps1, "appmanifest_228980.acf"), @"
""AppState"" { ""appid"" ""228980"" ""name"" ""Steamworks Common Redistributables"" ""installdir"" ""Steamworks Shared"" ""StateFlags"" ""4"" }");
            Directory.CreateDirectory(Path.Combine(steamApps1, "common", "Steamworks Shared"));

            // 2. Installed game with helpers + launcher + primary game binary
            string cohDir = Path.Combine(steamApps2, "common", "Company of Heroes Relaunch");
            Directory.CreateDirectory(Path.Combine(cohDir, "Bin"));
            File.WriteAllText(Path.Combine(steamApps2, "appmanifest_228200.acf"), @"
""AppState"" { ""appid"" ""228200"" ""name"" ""Company of Heroes"" ""installdir"" ""Company of Heroes Relaunch"" ""StateFlags"" ""4"" }");
            File.WriteAllBytes(Path.Combine(cohDir, "unins000.exe"), new byte[120000]);
            File.WriteAllBytes(Path.Combine(cohDir, "GameLauncher.exe"), new byte[90000]);
            File.WriteAllBytes(Path.Combine(cohDir, "Bin", "RelicCOH.exe"), new byte[240000]);
            File.WriteAllBytes(Path.Combine(cohDir, "CrashReport.exe"), new byte[80000]);

            // 3. Downloading / incomplete title (StateFlags = 2, bit 4 not set) -> MUST be excluded
            File.WriteAllText(Path.Combine(steamApps2, "appmanifest_999999.acf"), @"
""AppState"" { ""appid"" ""999999"" ""name"" ""Incomplete Download"" ""installdir"" ""Incomplete"" ""StateFlags"" ""2"" }");
            Directory.CreateDirectory(Path.Combine(steamApps2, "common", "Incomplete"));

            // 4. appid_* manifest name fallback to installdir + sole launcher fallback
            string kspDir = Path.Combine(steamApps1, "common", "Kerbal Space Program");
            Directory.CreateDirectory(kspDir);
            File.WriteAllText(Path.Combine(steamApps1, "appmanifest_220200.acf"), @"
""AppState"" { ""appid"" ""220200"" ""name"" ""appid_220200"" ""installdir"" ""Kerbal Space Program"" ""StateFlags"" ""4"" }");
            File.WriteAllBytes(Path.Combine(kspDir, "KSP_Launcher.exe"), new byte[4096]);

            var scanner = new SteamLibraryScannerService();
            var games = scanner.ScanInstalledGames(steamRoot);

            Assert.DoesNotContain(games, g => g.AppId == 228980);
            Assert.DoesNotContain(games, g => g.AppId == 999999);
            Assert.Equal(2, games.Count);

            var coh = games.First(g => g.AppId == 228200);
            Assert.Equal("RelicCOH.exe", coh.PrimaryExecutableName);
            Assert.DoesNotContain(coh.ExecutableCandidates, c =>
                c.FileName.Contains("unins") || c.FileName.Contains("CrashReport") || c.FileName.Contains("Launcher"));

            var ksp = games.First(g => g.AppId == 220200);
            Assert.Equal("Kerbal Space Program", ksp.Name);
            Assert.Equal("KSP_Launcher.exe", ksp.PrimaryExecutableName);
        }

        [Fact]
        public void ScanInstalledGames_MissingSteamInstallation_ReturnsEmptyGracefully()
        {
            string nonexistent = Path.Combine(_tempRoot, "DoesNotExist");
            var scanner = new SteamLibraryScannerService();
            var games = scanner.ScanInstalledGames(nonexistent);
            Assert.NotNull(games);
            Assert.Empty(games);
        }
    }
}
