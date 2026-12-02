// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.IO;
using System.Text;
using System.Windows.Forms;
using BorderlessGaming.Logic.Launchers;
using BorderlessGaming.Logic.Models;
using BorderlessGaming.Logic.Serialization;
using BorderlessGaming.Logic.Windows;
using Xunit;

namespace BorderlessGaming.Tests
{
    public class WindowFilteringAndDiagnosticsTests : IDisposable
    {
        private readonly string _tempDir;

        public WindowFilteringAndDiagnosticsTests()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "BG_DiagnosticsTests_" + Guid.NewGuid().ToString("N"));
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
        [InlineData("msedgewebview2")]
        [InlineData("applicationframehost")]
        [InlineData("textinputhost")]
        [InlineData("shellexperiencehost")]
        [InlineData("searchhost")]
        [InlineData("lockapp")]
        public void HiddenProcess_AlwaysHiddenProcesses_ExcludesWindowsShellBackgroundHosts(string processName)
        {
            Assert.Contains(processName, HiddenProcess.AlwaysHiddenProcesses, StringComparer.OrdinalIgnoreCase);

            var cfg = new Config();
            Assert.True(cfg.IsHidden(processName));
            Assert.True(cfg.IsHidden(processName.ToUpperInvariant()));
        }

        [Fact]
        public void LauncherIconUtility_NormalizePathSafe_HandlesRootsQuotesSlashesAndInvalidInputs()
        {
            Assert.Equal(@"C:\", LauncherIconUtility.NormalizePathSafe(@"C:\"));
            Assert.Equal(@"C:\", LauncherIconUtility.NormalizePathSafe("C:/"));
            Assert.Equal(@"C:\Games\MyGame", LauncherIconUtility.NormalizePathSafe(@" ""C:/Games/MyGame/"" "));
            Assert.Equal(string.Empty, LauncherIconUtility.NormalizePathSafe("   ", nullOnEmptyOrInvalid: false));
            Assert.Null(LauncherIconUtility.NormalizePathSafe("   ", nullOnEmptyOrInvalid: true));
            Assert.Null(LauncherIconUtility.NormalizePathSafe("bad\0path", nullOnEmptyOrInvalid: true));
            Assert.Equal("bad\0path", LauncherIconUtility.NormalizePathSafe("  bad\0path  ", nullOnEmptyOrInvalid: false));
            Assert.Null(LauncherIconUtility.TryExtractIconPngBytes(Path.Combine(_tempDir, "missing.exe")));
        }

        [Fact]
        public void DiagnosticLog_RotatesAt256KbCap_AndTruncatesOversizedEntriesWithoutBom()
        {
            Assert.Equal(256 * 1024, DiagnosticLog.MaxFileBytes);

            string logPath = Path.Combine(_tempDir, "Logs", "modern.log");
            string backupPath = logPath + ".1";
            Directory.CreateDirectory(Path.GetDirectoryName(logPath)!);

            // Seed log just under 256 KB so the next entry triggers rotation to modern.log.1
            byte[] seedBytes = Encoding.UTF8.GetBytes(new string('A', (int)DiagnosticLog.MaxFileBytes - 16) + Environment.NewLine);
            File.WriteAllBytes(logPath, seedBytes);

            string oversizedMsg = new string('Z', 5000);
            DiagnosticLog.LogWarning("DiagnosticsTest", oversizedMsg, new InvalidOperationException("rot-test"), logPath);

            Assert.True(File.Exists(backupPath), "Expected rotated backup modern.log.1 to be created.");
            Assert.Equal(seedBytes.Length, new FileInfo(backupPath).Length);

            byte[] activeBytes = File.ReadAllBytes(logPath);
            Assert.True(activeBytes.Length > 0 && activeBytes.Length < DiagnosticLog.MaxFileBytes);
            // Verify UTF-8 without BOM
            Assert.False(activeBytes.Length >= 3 && activeBytes[0] == 0xEF && activeBytes[1] == 0xBB && activeBytes[2] == 0xBF);

            string activeText = Encoding.UTF8.GetString(activeBytes);
            Assert.Contains("[WARN] [DiagnosticsTest]", activeText);
            Assert.Contains("...(truncated)", activeText);
        }

        [Fact]
        public void Native_IsWindowCloakedAndIsToolWindow_GuardZeroHandlesAndDetectToolWindowStyle()
        {
            Assert.False(Native.IsWindowCloaked(IntPtr.Zero));
            Assert.False(Native.IsToolWindow(IntPtr.Zero));

            using var normalForm = new Form
            {
                FormBorderStyle = FormBorderStyle.Sizable,
                ShowInTaskbar = false
            };
            using var toolForm = new Form
            {
                FormBorderStyle = FormBorderStyle.FixedToolWindow,
                ShowInTaskbar = false
            };

            IntPtr normalHandle = normalForm.Handle;
            IntPtr toolHandle = toolForm.Handle;

            Assert.False(Native.IsToolWindow(normalHandle));
            Assert.True(Native.IsToolWindow(toolHandle));
            Assert.False(Native.IsWindowCloaked(normalHandle));
        }
    }
}
