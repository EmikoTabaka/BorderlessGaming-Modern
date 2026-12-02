// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Collections.Generic;
using System.IO;
using BorderlessGaming.Logic.Serialization;
using BorderlessGaming.Logic.Windows;
using Xunit;

namespace BorderlessGaming.Tests
{
    public class HotkeyValidationTests : IDisposable
    {
        private readonly string _tempDir;
        private readonly string _settingsFile;

        public HotkeyValidationTests()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "BG_HotkeyTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            _settingsFile = Path.Combine(_tempDir, "settings.json");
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
        [InlineData(GlobalHotkeyService.MOD_WIN, 0x75u, "Win + F6")]
        [InlineData(0u, 0x91u, "ScrollLock")]
        [InlineData(GlobalHotkeyService.MOD_CONTROL | GlobalHotkeyService.MOD_ALT, 0x42u, "Ctrl + Alt + B")]
        [InlineData(GlobalHotkeyService.MOD_SHIFT | GlobalHotkeyService.MOD_WIN, 0x7Bu, "Shift + Win + F12")]
        [InlineData(0u, 0u, "")]
        public void FormatHotkeyDisplay_FormatsModifiersAndKeysConsistently(uint mods, uint vk, string expected)
        {
            Assert.Equal(expected, GlobalHotkeyService.FormatHotkeyDisplay(mods, vk));
        }

        [Theory]
        [InlineData(0u, 0x11u, false)] // Lone Ctrl modifier
        [InlineData(0u, 0x5Bu, false)] // Lone Win modifier
        [InlineData(0u, 0x41u, false)] // Unmodified 'A' rejected
        [InlineData(0u, 0x75u, true)]  // Standalone F6 allowed
        [InlineData(0u, 0x91u, true)]  // Standalone ScrollLock allowed
        [InlineData(0u, 0x13u, true)]  // Standalone Pause allowed
        [InlineData(0u, 0x2Du, true)]  // Standalone Insert allowed
        [InlineData(GlobalHotkeyService.MOD_CONTROL, 0x41u, true)] // Ctrl + A allowed
        [InlineData(0u, 0x00u, true)]  // Unbound / cleared allowed
        public void ValidateBinding_EnforcesModifierAndStandaloneRules(uint mods, uint vk, bool expectedValid)
        {
            bool actual = GlobalHotkeyService.ValidateBinding(mods, vk, out string err);
            Assert.Equal(expectedValid, actual);
            if (!expectedValid)
            {
                Assert.Equal("invalid", err);
            }
        }

        [Fact]
        public void UpdateBinding_DetectsDuplicateAcrossActionsAndPersistsValidChanges()
        {
            var store = new ModernSettingsStore(_settingsFile);
            var registeredIds = new Dictionary<int, (uint Mods, uint Vk)>();

            bool MockRegister(IntPtr hwnd, int id, uint mods, uint vk, out int err)
            {
                err = 0;
                registeredIds[id] = (mods, vk);
                return true;
            }

            bool MockUnregister(IntPtr hwnd, int id)
            {
                registeredIds.Remove(id);
                return true;
            }

            using var svc = new GlobalHotkeyService(store, MockRegister, MockUnregister);
            IntPtr fakeHwnd = new IntPtr(0x1234);
            svc.RegisterAll(fakeHwnd);

            // Attempt to bind togglePauseEngine to ScrollLock (already owned by toggleCursorClip)
            HotkeyUpdateResult dupRes = svc.UpdateBinding(fakeHwnd, GlobalHotkeyService.TogglePauseEngine, 0, 0x91);
            Assert.False(dupRes.Ok);
            Assert.Equal("duplicate", dupRes.ErrorCode);
            Assert.Equal(GlobalHotkeyService.ToggleCursorClip, dupRes.ConflictingAction);

            // Valid update: Ctrl + Alt + P for togglePauseEngine
            HotkeyUpdateResult okRes = svc.UpdateBinding(
                fakeHwnd,
                GlobalHotkeyService.TogglePauseEngine,
                GlobalHotkeyService.MOD_CONTROL | GlobalHotkeyService.MOD_ALT,
                0x50);
            Assert.True(okRes.Ok);
            Assert.Equal("Ctrl + Alt + P", okRes.Bindings[GlobalHotkeyService.TogglePauseEngine].Display);

            // Verify persistence to settings.json
            ModernSettingsDocument reloaded = store.Load();
            Assert.Equal("Ctrl + Alt + P", reloaded.Hotkeys[GlobalHotkeyService.TogglePauseEngine].Display);
            Assert.Equal(0x50u, reloaded.Hotkeys[GlobalHotkeyService.TogglePauseEngine].VirtualKey);
        }

        [Fact]
        public void UpdateBinding_Win32Error1409_RollsBackPreviousBindingAndReturnsAlreadyRegistered()
        {
            var store = new ModernSettingsStore(_settingsFile);
            var active = new Dictionary<int, uint>();
            bool failNextRegister = false;

            bool MockRegister(IntPtr hwnd, int id, uint mods, uint vk, out int err)
            {
                if (failNextRegister && vk == 0x77) // F8 simulated taken by OS
                {
                    err = GlobalHotkeyService.ERROR_HOTKEY_ALREADY_REGISTERED;
                    return false;
                }
                err = 0;
                active[id] = vk;
                return true;
            }

            bool MockUnregister(IntPtr hwnd, int id)
            {
                active.Remove(id);
                return true;
            }

            using var svc = new GlobalHotkeyService(store, MockRegister, MockUnregister);
            IntPtr fakeHwnd = new IntPtr(0x5678);
            svc.RegisterAll(fakeHwnd);

            failNextRegister = true;
            HotkeyUpdateResult res = svc.UpdateBinding(fakeHwnd, GlobalHotkeyService.ToggleBorderless, GlobalHotkeyService.MOD_WIN, 0x77);

            Assert.False(res.Ok);
            Assert.Equal("alreadyRegistered", res.ErrorCode);
            // Rolled back to F6 (0x75)
            Assert.Equal(0x75u, res.Bindings[GlobalHotkeyService.ToggleBorderless].VirtualKey);
            Assert.Equal(0x75u, active[1001]);

            // ResetDefaults restores clean defaults
            failNextRegister = false;
            HotkeyUpdateResult reset = svc.ResetDefaults(fakeHwnd);
            Assert.True(reset.Ok);
            Assert.False(reset.Bindings[GlobalHotkeyService.TogglePauseEngine].IsBound);
        }
    }
}
