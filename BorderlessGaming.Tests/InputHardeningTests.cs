// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using BorderlessGaming.Forms;
using BorderlessGaming.Logic.Core;
using BorderlessGaming.Logic.Launchers;
using BorderlessGaming.Logic.Localization;
using BorderlessGaming.Logic.Models;
using BorderlessGaming.Logic.Serialization;
using BorderlessGaming.Logic.Windows;
using BorderlessGaming.Logic.Windows.Audio;
using Microsoft.Web.WebView2.Core;
using Xunit;

namespace BorderlessGaming.Tests
{
    public class InputHardeningTests : IDisposable
    {
        private readonly string _tempDir;

        public InputHardeningTests()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "BG_InputHardeningTests_" + Guid.NewGuid().ToString("N"));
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

        [Theory]
        [InlineData("__proto__", null)]
        [InlineData(" __PROTO__ ", null)]
        [InlineData("constructor", null)]
        [InlineData("Constructor", null)]
        [InlineData("prototype", null)]
        [InlineData("PROTOTYPE", null)]
        [InlineData("en", "en")]
        [InlineData("pt-BR", "pt-br")]
        [InlineData("zh_tw", "zh_tw")]
        public void LanguageCatalogService_SanitizeLanguageCode_RejectsPrototypePollutionKeys(string input, string expected)
        {
            Assert.Equal(expected, LanguageCatalogService.SanitizeLanguageCode(input));
        }

        [Fact]
        public void LanguageCatalogService_DiscoverLanguages_IgnoresReservedPrototypeFiles()
        {
            string builtInDir = Path.Combine(_tempDir, "BuiltInLang");
            string userDir = Path.Combine(_tempDir, "UserLang");
            Directory.CreateDirectory(builtInDir);
            Directory.CreateDirectory(userDir);

            File.WriteAllText(Path.Combine(builtInDir, "en.json"), @"{
              ""_meta"": { ""code"": ""en"", ""name"": ""English"", ""locale"": ""en-US"" },
              ""window"": { ""close"": ""Close"" }
            }");
            File.WriteAllText(Path.Combine(userDir, "__proto__.json"), @"{
              ""_meta"": { ""code"": ""__proto__"", ""name"": ""Evil"", ""locale"": ""en-US"" },
              ""window"": { ""close"": ""Polluted"" }
            }");
            File.WriteAllText(Path.Combine(userDir, "constructor.json"), @"{
              ""window"": { ""close"": ""Polluted2"" }
            }");
            File.WriteAllText(Path.Combine(userDir, "prototype.json"), @"{
              ""_meta"": { ""code"": ""prototype"", ""name"": ""Prototype"", ""locale"": ""en-US"" },
              ""window"": { ""close"": ""Polluted3"" }
            }");
            File.WriteAllText(Path.Combine(userDir, "spoof.json"), @"{
              ""_meta"": { ""code"": ""prototype"", ""name"": ""Spoof"", ""locale"": ""en-US"" },
              ""window"": { ""close"": ""NotPrototype"" }
            }");

            var catalog = new LanguageCatalogService(builtInDir, userDir);
            IReadOnlyList<LanguageDescriptor> discovered = catalog.DiscoverLanguages();

            Assert.DoesNotContain(discovered, d =>
                string.Equals(d.Code, "__proto__", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(d.Code, "constructor", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(d.Code, "prototype", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(discovered, d => string.Equals(d.Code, "en", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(discovered, d => string.Equals(d.Code, "spoof", StringComparison.OrdinalIgnoreCase));
            Assert.Equal("Close", catalog.GetString("en", "window.close"));
        }

        [Fact]
        public void XboxGamePassScannerService_BlocksDtdAndXxePayloadsSafely()
        {
            string fakeDrive = Path.Combine(_tempDir, "FakeXboxDrive");
            string xboxLibrary = Path.Combine(fakeDrive, "XboxGames");
            string dtdGameDir = Path.Combine(xboxLibrary, "XboxDtdGame", "Content");
            string dtdAppxDir = Path.Combine(xboxLibrary, "XboxDtdAppx", "Content");
            string validGameDir = Path.Combine(xboxLibrary, "ValidXboxGame", "Content");
            Directory.CreateDirectory(dtdGameDir);
            Directory.CreateDirectory(dtdAppxDir);
            Directory.CreateDirectory(validGameDir);

            byte[] header = { (byte)'R', (byte)'G', (byte)'B', (byte)'X', 1, 0, 0, 0 };
            byte[] pathBytes = Encoding.Unicode.GetBytes("XboxGames\0");
            File.WriteAllBytes(Path.Combine(fakeDrive, ".GamingRoot"), header.Concat(pathBytes).ToArray());

            File.WriteAllBytes(Path.Combine(dtdGameDir, "DtdGame.exe"), new byte[2048]);
            File.WriteAllText(Path.Combine(dtdGameDir, "MicrosoftGame.config"), @"<?xml version=""1.0"" encoding=""utf-8""?>
<!DOCTYPE Game [
  <!ENTITY xxe SYSTEM ""file:///C:/Windows/win.ini"">
]>
<Game configVersion=""1"">
  <Identity Name=""Test.DtdGame"" Publisher=""CN=Test"" Version=""1.0.0.0"" />
  <ShellVisuals DefaultDisplayName=""&xxe;"" />
</Game>");

            File.WriteAllBytes(Path.Combine(dtdAppxDir, "AppxGame.exe"), new byte[2048]);
            File.WriteAllText(Path.Combine(dtdAppxDir, "AppxManifest.xml"), @"<?xml version=""1.0"" encoding=""utf-8""?>
<!DOCTYPE Package [
  <!ENTITY test ""ExpandedValue"">
]>
<Package xmlns=""http://schemas.microsoft.com/appx/manifest/foundation/windows10"">
  <Identity Name=""Test.DtdAppx"" Publisher=""CN=Test"" Version=""1.0.0.0"" />
  <Properties>
    <DisplayName>&test;</DisplayName>
  </Properties>
</Package>");

            string validExe = Path.Combine(validGameDir, "ValidGame.exe");
            File.WriteAllBytes(validExe, new byte[2048]);
            File.WriteAllText(Path.Combine(validGameDir, "MicrosoftGame.config"), @"<?xml version=""1.0"" encoding=""utf-8""?>
<Game configVersion=""1"">
  <Identity Name=""Test.ValidGame"" Publisher=""CN=Test"" Version=""1.0.0.0"" />
  <ExecutableList>
    <Executable Name=""ValidGame.exe"" TargetDeviceFamily=""PC"" />
  </ExecutableList>
  <ShellVisuals DefaultDisplayName=""Valid Xbox Game"" />
  <StoreId>9VALIDXBOXID</StoreId>
</Game>");

            var scanner = new XboxGamePassScannerService(new[] { fakeDrive });
            IReadOnlyList<DiscoveredGame> games = scanner.Scan();

            DiscoveredGame validOnly = Assert.Single(games);
            Assert.Equal("9VALIDXBOXID", validOnly.AppId);
            Assert.Equal("Valid Xbox Game", validOnly.Title);
        }

        [Fact]
        public void ProfileSerializationService_ImportFromFile_RejectsFilesOver10Mb()
        {
            string oversizedPath = Path.Combine(_tempDir, "oversized-profiles.json");
            using (var fs = new FileStream(oversizedPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.SetLength(ProfileSerializationService.MaxImportFileBytes + 1);
            }

            var service = new ProfileSerializationService();
            ProfileImportResult fileResult = service.ImportFromFile(oversizedPath);

            Assert.False(fileResult.Success);
            Assert.NotEmpty(fileResult.Errors);
            Assert.Contains("10 MB", fileResult.Errors[0], StringComparison.OrdinalIgnoreCase);

            string oversizedJson = new string(' ', (int)ProfileSerializationService.MaxImportFileBytes + 1);
            ProfileImportResult jsonResult = service.ImportFromJson(oversizedJson);
            Assert.False(jsonResult.Success);
            Assert.NotEmpty(jsonResult.Errors);
        }

        [Fact]
        public void WasapiAudioService_PostDisposeCallsAreSafeNoOps()
        {
            var hookService = new WinEventHookService();
            var audioService = new WasapiAudioService(hookService);

            try
            {
                int initialRefreshCount = audioService.EndpointRefreshCount;
                audioService.Dispose();
                Assert.False(audioService.IsNotificationClientRegistered);

                audioService.RegisterTarget(new IntPtr(12345), 999999, "dummygame");
                audioService.UnregisterTarget(new IntPtr(12345));
                audioService.UnregisterProcess(999999);
                audioService.MuteProcess(999999);
                audioService.UnmuteProcess(999999);
                audioService.RefreshDefaultDeviceAndReapplyMute();
                audioService.UnmuteAll();

                Assert.Equal(initialRefreshCount, audioService.EndpointRefreshCount);
                Assert.Equal(0, audioService.MutedProcessCount);
                Assert.False(audioService.IsNotificationClientRegistered);
            }
            finally
            {
                audioService.Dispose();
                hookService.Dispose();
            }
        }

        [Theory]
        [InlineData(FavoriteSize.FullScreen, true, 1280, 720, 0, 0, 0, 0, true)]
        [InlineData(FavoriteSize.FullScreen, true, 0, 0, 0, 0, 0, 0, true)]
        [InlineData(FavoriteSize.FullScreen, false, 0, 0, 0, 0, 0, 0, false)]
        [InlineData(FavoriteSize.FullScreen, true, 0, 0, 8, 0, 0, 0, false)]
        [InlineData(FavoriteSize.SpecificSize, true, 0, 0, 0, 0, 0, 0, false)]
        [InlineData(FavoriteSize.SpecificSize, true, 1280, 720, 0, 0, 0, 0, false)]
        [InlineData(FavoriteSize.NoChange, true, 0, 0, 0, 0, 0, 0, false)]
        public void Manipulation_ShouldAutoMaximize_IgnoresStaleCustomSizeWhenFullScreenSelected(
            FavoriteSize size,
            bool shouldMaximize,
            int posW,
            int posH,
            int offsetL,
            int offsetT,
            int offsetR,
            int offsetB,
            bool expected)
        {
            var fav = new Favorite
            {
                Size = size,
                ShouldMaximize = shouldMaximize,
                PositionW = posW,
                PositionH = posH,
                OffsetL = offsetL,
                OffsetT = offsetT,
                OffsetR = offsetR,
                OffsetB = offsetB
            };

            Assert.Equal(expected, Manipulation.ShouldAutoMaximize(fav));
        }

        [Fact]
        public async Task Manipulation_LiveReapply_UpdatesGeometryAndTopMostWithoutOverwritingOriginalSnapshot()
        {
            using var form = new Form
            {
                ShowInTaskbar = false,
                FormBorderStyle = FormBorderStyle.Sizable,
                StartPosition = FormStartPosition.Manual,
                Bounds = new Rectangle(120, 140, 480, 320)
            };

            IntPtr hwnd = form.Handle;
            Assert.NotEqual(IntPtr.Zero, hwnd);
            Assert.True(Native.GetWindowRect(hwnd, out Native.Rect rawInitialRect));
            Rectangle initialRect = rawInitialRect;
            WindowStyleFlags initialStyle = Native.GetWindowLong(hwnd, WindowLongIndex.Style);
            WindowStyleFlags initialExStyle = Native.GetWindowLong(hwnd, WindowLongIndex.ExtendedStyle);

            using var pd = new ProcessDetails(Process.GetProcessById(Environment.ProcessId), hwnd);

            var initialFav = new Favorite
            {
                Size = FavoriteSize.SpecificSize,
                ShouldMaximize = false,
                PositionX = 160,
                PositionY = 180,
                PositionW = 500,
                PositionH = 340,
                TopMost = true
            };

            await Manipulation.MakeWindowBorderless(
                pd,
                null,
                hwnd,
                Rectangle.Empty,
                initialFav,
                CancellationToken.None,
                overrideTimeout: false);

            Assert.True(pd.MadeBorderless);
            Assert.True(pd.HasSavedOriginalState);
            Assert.Equal(initialRect, pd.OriginalLocation);
            Assert.Equal(initialStyle, pd.OriginalStyleFlagsStandard);
            Assert.Equal(initialExStyle, pd.OriginalStyleFlagsExtended);
            Assert.NotEqual(0u, (uint)(Native.GetWindowLong(hwnd, WindowLongIndex.ExtendedStyle) & WindowStyleFlags.ExtendedTopmost));

            Assert.True(Native.GetWindowRect(hwnd, out Native.Rect firstBorderlessRect));
            Assert.Equal(500, firstBorderlessRect.Width);
            Assert.Equal(340, firstBorderlessRect.Height);

            // Background/non-override re-application respects the already-borderless failsafe
            var ignoredReapply = new Favorite
            {
                Size = FavoriteSize.SpecificSize,
                ShouldMaximize = false,
                PositionX = 220,
                PositionY = 240,
                PositionW = 620,
                PositionH = 420,
                TopMost = false
            };
            await Manipulation.MakeWindowBorderless(
                pd,
                null,
                hwnd,
                Rectangle.Empty,
                ignoredReapply,
                CancellationToken.None,
                overrideTimeout: false);

            Assert.True(Native.GetWindowRect(hwnd, out Native.Rect afterSkippedReapplyRect));
            Assert.Equal(500, afterSkippedReapplyRect.Width);
            Assert.Equal(340, afterSkippedReapplyRect.Height);
            Assert.NotEqual(0u, (uint)(Native.GetWindowLong(hwnd, WindowLongIndex.ExtendedStyle) & WindowStyleFlags.ExtendedTopmost));

            // Explicit overrideTimeout: true updates geometry & clears WS_EX_TOPMOST live while preserving OriginalLocation
            await Manipulation.MakeWindowBorderless(
                pd,
                null,
                hwnd,
                Rectangle.Empty,
                ignoredReapply,
                CancellationToken.None,
                overrideTimeout: true);

            Assert.True(pd.MadeBorderless);
            Assert.Equal(initialRect, pd.OriginalLocation);
            Assert.Equal(initialStyle, pd.OriginalStyleFlagsStandard);
            Assert.Equal(initialExStyle, pd.OriginalStyleFlagsExtended);
            Assert.Equal(0u, (uint)(Native.GetWindowLong(hwnd, WindowLongIndex.ExtendedStyle) & WindowStyleFlags.ExtendedTopmost));

            Assert.True(Native.GetWindowRect(hwnd, out Native.Rect reappliedRect));
            Assert.Equal(220, reappliedRect.Left);
            Assert.Equal(240, reappliedRect.Top);
            Assert.Equal(620, reappliedRect.Width);
            Assert.Equal(420, reappliedRect.Height);

            // RestoreWindow still restores original frame and styles
            Manipulation.RestoreWindow(pd);
            Assert.False(pd.MadeBorderless);
            Assert.True(Native.GetWindowRect(hwnd, out Native.Rect restoredRect));
            Assert.Equal(initialRect, (Rectangle)restoredRect);
            Assert.NotEqual(0u, (uint)(Native.GetWindowLong(hwnd, WindowLongIndex.Style) & WindowStyleFlags.Caption));
        }

        [Theory]
        [InlineData(CoreWebView2ProcessFailedKind.BrowserProcessExited, true)]
        [InlineData(CoreWebView2ProcessFailedKind.RenderProcessExited, true)]
        [InlineData(CoreWebView2ProcessFailedKind.FrameRenderProcessExited, false)]
        [InlineData(CoreWebView2ProcessFailedKind.GpuProcessExited, false)]
        [InlineData(CoreWebView2ProcessFailedKind.UtilityProcessExited, false)]
        [InlineData(CoreWebView2ProcessFailedKind.SandboxHelperProcessExited, false)]
        [InlineData(CoreWebView2ProcessFailedKind.RenderProcessUnresponsive, false)]
        [InlineData(CoreWebView2ProcessFailedKind.UnknownProcessExited, false)]
        public void MainWindow_IsFatalProcessFailureKind_IgnoresNonFatalChildExits(
            CoreWebView2ProcessFailedKind kind,
            bool expectedFatal)
        {
            Assert.Equal(expectedFatal, MainWindow.IsFatalProcessFailureKind(kind));
        }
    }
}
