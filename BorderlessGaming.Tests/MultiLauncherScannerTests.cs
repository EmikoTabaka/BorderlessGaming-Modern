// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BorderlessGaming.Logic.Launchers;
using BorderlessGaming.Logic.Serialization;
using BorderlessGaming.Logic.System;
using Xunit;

namespace BorderlessGaming.Tests
{
    public class MultiLauncherScannerTests : IDisposable
    {
        private readonly string _tempRoot;

        public MultiLauncherScannerTests()
        {
            _tempRoot = Path.Combine(Path.GetTempPath(), "BG_LauncherTests_" + Guid.NewGuid().ToString("N"));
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
        public void AppEnvironment_ResolveWebView2UserDataFolder_SwitchesBetweenPortableAndLocalAppData()
        {
            string baseDir = @"C:\Games\BorderlessGaming";
            string localAppData = @"C:\Users\Tester\AppData\Local";

            string portablePath = AppEnvironment.ResolveWebView2UserDataFolder(true, baseDir, localAppData);
            string installedPath = AppEnvironment.ResolveWebView2UserDataFolder(false, baseDir, localAppData);

            Assert.Equal(Path.Combine(baseDir, "data", "WebView2"), portablePath);
            Assert.Equal(Path.Combine(localAppData, AppEnvironment.AppFolderName, "WebView2"), installedPath);
        }

        [Fact]
        public async Task EpicGamesScanner_ParsesValidManifests_AndFiltersIncompleteAndEngineEntries()
        {
            string manifestsDir = Path.Combine(_tempRoot, "EpicManifests");
            string validGameDir = Path.Combine(_tempRoot, "EpicGames", "AlanWake2");
            string incompleteDir = Path.Combine(_tempRoot, "EpicGames", "IncompleteGame");
            string engineDir = Path.Combine(_tempRoot, "EpicGames", "UE_5.4");
            Directory.CreateDirectory(manifestsDir);
            Directory.CreateDirectory(validGameDir);
            Directory.CreateDirectory(incompleteDir);
            Directory.CreateDirectory(Path.Combine(engineDir, "Engine", "Binaries"));

            string mainExe = Path.Combine(validGameDir, "AlanWake2.exe");
            string altExe = Path.Combine(validGameDir, "AlanWake2Benchmark.exe");
            File.WriteAllBytes(mainExe, new byte[4096]);
            File.WriteAllBytes(altExe, new byte[2048]);
            File.WriteAllBytes(Path.Combine(incompleteDir, "Incomplete.exe"), new byte[1024]);
            File.WriteAllBytes(Path.Combine(engineDir, "Engine", "Binaries", "UnrealEditor.exe"), new byte[1024]);

            File.WriteAllText(Path.Combine(manifestsDir, "valid.item"), $@"{{
                ""AppName"": ""Kestrel"",
                ""MainGameAppName"": ""Kestrel"",
                ""DisplayName"": ""Alan Wake 2"",
                ""InstallLocation"": ""{validGameDir.Replace("\\", "\\\\")}"",
                ""LaunchExecutable"": ""AlanWake2.exe"",
                ""bIsIncompleteInstall"": false,
                ""AppCategories"": [""games""]
            }}");

            File.WriteAllText(Path.Combine(manifestsDir, "incomplete.item"), $@"{{
                ""AppName"": ""HalfInstalled"",
                ""MainGameAppName"": ""HalfInstalled"",
                ""DisplayName"": ""Incomplete Title"",
                ""InstallLocation"": ""{incompleteDir.Replace("\\", "\\\\")}"",
                ""LaunchExecutable"": ""Incomplete.exe"",
                ""bIsIncompleteInstall"": true,
                ""AppCategories"": [""games""]
            }}");

            File.WriteAllText(Path.Combine(manifestsDir, "ue5.item"), $@"{{
                ""AppName"": ""UE_5.4"",
                ""MainGameAppName"": ""UE_5.4"",
                ""DisplayName"": ""Unreal Engine 5.4"",
                ""InstallLocation"": ""{engineDir.Replace("\\", "\\\\")}"",
                ""LaunchExecutable"": ""Engine/Binaries/UnrealEditor.exe"",
                ""bIsIncompleteInstall"": false,
                ""AppCategories"": [""engines""]
            }}");

            var scanner = new EpicGamesScannerService(manifestsDir);
            IReadOnlyList<DiscoveredGame> games = await scanner.ScanAsync();

            DiscoveredGame game = Assert.Single(games);
            Assert.Equal(GameLauncher.EpicGames, game.Launcher);
            Assert.Equal("Alan Wake 2", game.Title);
            Assert.Equal("Kestrel", game.AppId);
            Assert.Equal(Path.GetFullPath(mainExe), game.ExecutablePath, ignoreCase: true);
            Assert.Contains(game.AlternativeExecutables, p => p.EndsWith("AlanWake2Benchmark.exe", StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public async Task GogGalaxyScanner_MapsGamesAndExcludesDlcSubEntries()
        {
            string witcherDir = Path.Combine(_tempRoot, "GOG", "Witcher3");
            string binDir = Path.Combine(witcherDir, "bin", "x64");
            string dlcDir = Path.Combine(_tempRoot, "GOG", "Witcher3_DLC");
            Directory.CreateDirectory(binDir);
            Directory.CreateDirectory(dlcDir);

            string witcherExe = Path.Combine(binDir, "witcher3.exe");
            string dlcExe = Path.Combine(dlcDir, "dlc.exe");
            File.WriteAllBytes(witcherExe, new byte[8192]);
            File.WriteAllBytes(dlcExe, new byte[1024]);

            var entries = new[]
            {
                new GogRegistryGameEntry
                {
                    GameId = "1207664643",
                    GameName = "The Witcher 3: Wild Hunt",
                    InstallPath = witcherDir,
                    ExePath = witcherExe,
                    DependsOn = string.Empty
                },
                new GogRegistryGameEntry
                {
                    GameId = "1207664643",
                    GameName = "The Witcher 3: Wild Hunt",
                    InstallPath = witcherDir,
                    ExePath = witcherExe,
                    DependsOn = string.Empty
                },
                new GogRegistryGameEntry
                {
                    GameId = "1207664655",
                    GameName = "The Witcher 3: Hearts of Stone DLC",
                    InstallPath = dlcDir,
                    ExePath = dlcExe,
                    DependsOn = "1207664643"
                }
            };

            var scanner = new GogGalaxyScannerService(() => entries);
            IReadOnlyList<DiscoveredGame> games = await scanner.ScanAsync();

            DiscoveredGame game = Assert.Single(games);
            Assert.Equal(GameLauncher.GogGalaxy, game.Launcher);
            Assert.Equal("1207664643", game.AppId);
            Assert.Equal("The Witcher 3: Wild Hunt", game.Title);
            Assert.Equal(Path.GetFullPath(witcherExe), game.ExecutablePath, ignoreCase: true);
        }

        [Fact]
        public async Task XboxGamePassScanner_ReadsGamingRootAndXmlManifests()
        {
            string fakeDrive = Path.Combine(_tempRoot, "FakeDriveX");
            string xboxLibrary = Path.Combine(fakeDrive, "XboxGames");
            string gameContent = Path.Combine(xboxLibrary, "ForzaHorizon5", "Content");
            string appxContent = Path.Combine(xboxLibrary, "HollowKnight", "Content");
            Directory.CreateDirectory(gameContent);
            Directory.CreateDirectory(appxContent);

            // Build binary .GamingRoot file ("RGBX" + 4 zero bytes + UTF-16LE "XboxGames\0")
            byte[] header = { (byte)'R', (byte)'G', (byte)'B', (byte)'X', 1, 0, 0, 0 };
            byte[] pathBytes = Encoding.Unicode.GetBytes("XboxGames\0");
            byte[] gamingRootBytes = header.Concat(pathBytes).ToArray();
            File.WriteAllBytes(Path.Combine(fakeDrive, ".GamingRoot"), gamingRootBytes);

            Assert.Equal("XboxGames", XboxGamePassScannerService.ParseGamingRootFile(gamingRootBytes));

            string forzaExe = Path.Combine(gameContent, "ForzaHorizon5.exe");
            File.WriteAllBytes(forzaExe, new byte[4096]);
            File.WriteAllText(Path.Combine(gameContent, "MicrosoftGame.config"), @"<?xml version=""1.0"" encoding=""utf-8""?>
<Game configVersion=""1"">
  <Identity Name=""Microsoft.624F8B84B80"" Publisher=""CN=Microsoft"" Version=""1.0.0.0"" />
  <ExecutableList>
    <Executable Name=""ForzaHorizon5.exe"" TargetDeviceFamily=""PC"" />
  </ExecutableList>
  <ShellVisuals DefaultDisplayName=""Forza Horizon 5"" />
  <StoreId>9NNX1VVR3KNQ</StoreId>
</Game>");

            string hkExe = Path.Combine(appxContent, "hollow_knight.exe");
            File.WriteAllBytes(hkExe, new byte[4096]);
            File.WriteAllText(Path.Combine(appxContent, "AppxManifest.xml"), @"<?xml version=""1.0"" encoding=""utf-8""?>
<Package xmlns=""http://schemas.microsoft.com/appx/manifest/foundation/windows10"">
  <Identity Name=""TeamCherry.HollowKnight"" Publisher=""CN=TeamCherry"" Version=""1.0.0.0"" />
  <Properties>
    <DisplayName>Hollow Knight</DisplayName>
  </Properties>
  <Applications>
    <Application Id=""App"" Executable=""hollow_knight.exe"" EntryPoint=""Windows.FullTrustApplication"" />
  </Applications>
</Package>");

            var scanner = new XboxGamePassScannerService(new[] { fakeDrive });
            IReadOnlyList<DiscoveredGame> games = await scanner.ScanAsync();

            Assert.Equal(2, games.Count);
            DiscoveredGame forza = Assert.Single(games, g => g.AppId == "9NNX1VVR3KNQ");
            Assert.Equal("Forza Horizon 5", forza.Title);
            Assert.Equal(Path.GetFullPath(forzaExe), forza.ExecutablePath, ignoreCase: true);

            DiscoveredGame hk = Assert.Single(games, g => g.AppId == "TeamCherry.HollowKnight");
            Assert.Equal("Hollow Knight", hk.Title);
            Assert.Equal(Path.GetFullPath(hkExe), hk.ExecutablePath, ignoreCase: true);
        }

        private sealed class FakeLauncherScanner : IGameLauncherScanner
        {
            private readonly DiscoveredGame[] _games;
            public GameLauncher Launcher { get; }

            public FakeLauncherScanner(GameLauncher launcher, params DiscoveredGame[] games)
            {
                Launcher = launcher;
                _games = games;
            }

            public Task<IReadOnlyList<DiscoveredGame>> ScanAsync(bool forceRefresh = false, CancellationToken cancellationToken = default)
            {
                return Task.FromResult<IReadOnlyList<DiscoveredGame>>(_games);
            }
        }

        [Fact]
        public async Task UnifiedGameLibraryService_DeduplicatesByExePath_AndRespectsEnabledLaunchers()
        {
            string sharedExe = Path.Combine(_tempRoot, "Cyberpunk2077.exe");
            string epicOnlyExe = Path.Combine(_tempRoot, "Control.exe");
            string gogOnlyExe = Path.Combine(_tempRoot, "Baldur.exe");

            var steamScanner = new FakeLauncherScanner(GameLauncher.Steam, new DiscoveredGame
            {
                Title = "Cyberpunk 2077",
                Launcher = GameLauncher.Steam,
                AppId = "1091500",
                ExecutablePath = sharedExe
            });

            var epicScanner = new FakeLauncherScanner(GameLauncher.EpicGames,
                new DiscoveredGame
                {
                    Title = "Cyberpunk 2077 (Epic Duplicate)",
                    Launcher = GameLauncher.EpicGames,
                    AppId = "EpicCP",
                    ExecutablePath = sharedExe.ToUpperInvariant()
                },
                new DiscoveredGame
                {
                    Title = "Control",
                    Launcher = GameLauncher.EpicGames,
                    AppId = "EpicControl",
                    ExecutablePath = epicOnlyExe
                });

            var gogScanner = new FakeLauncherScanner(GameLauncher.GogGalaxy, new DiscoveredGame
            {
                Title = "Baldur's Gate 3",
                Launcher = GameLauncher.GogGalaxy,
                AppId = "1456460669",
                ExecutablePath = gogOnlyExe
            });

            var unified = new UnifiedGameLibraryService(
                new IGameLauncherScanner[] { gogScanner, epicScanner, steamScanner },
                extractIcons: false);

            // All enabled: duplicate sharedExe keeps Steam priority
            IReadOnlyList<DiscoveredGame> all = await unified.ScanAllAsync(new EnabledLaunchersSettings());
            Assert.Equal(3, all.Count);
            DiscoveredGame cp = Assert.Single(all, g => g.Title.StartsWith("Cyberpunk"));
            Assert.Equal(GameLauncher.Steam, cp.Launcher);

            // Disable EpicGames: Control disappears cleanly
            IReadOnlyList<DiscoveredGame> withoutEpic = await unified.ScanAllAsync(new EnabledLaunchersSettings
            {
                Steam = true,
                EpicGames = false,
                GogGalaxy = true,
                XboxGamePass = true
            });
            Assert.Equal(2, withoutEpic.Count);
            Assert.DoesNotContain(withoutEpic, g => g.Launcher == GameLauncher.EpicGames);
        }
    }
}
