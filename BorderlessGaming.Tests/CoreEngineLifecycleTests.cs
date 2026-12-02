// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using BorderlessGaming.Logic.Core;
using BorderlessGaming.Logic.Windows;
using BorderlessGaming.Logic.Windows.Audio;
using BorderlessGaming.Services;
using Xunit;

namespace BorderlessGaming.Tests
{
    [Collection("IconHelperCache")]
    public class CoreEngineLifecycleTests
    {
        [Theory]
        [InlineData(100, 96u, 100)]
        [InlineData(100, 120u, 125)]
        [InlineData(100, 144u, 150)]
        [InlineData(1920, 192u, 3840)]
        public void DpiHelper_ScaleLogicalToPhysicalAndBack_IsAccurate(int logical, uint dpi, int expectedPhysical)
        {
            int actualPhysical = DpiHelper.ScaleLogicalToPhysical(logical, dpi);
            Assert.Equal(expectedPhysical, actualPhysical);
            Assert.Equal(logical, DpiHelper.ScalePhysicalToLogical(actualPhysical, dpi));
        }

        [Fact]
        public void DpiHelper_ComputeVirtualDesktopBoundsAndBorderlessOffsets_HandlesMixedMonitorLayout()
        {
            var monitors = new List<PhysicalMonitorInfo>
            {
                new PhysicalMonitorInfo { Bounds = new Rectangle(-1920, 120, 1920, 1080), DpiX = 96 },
                new PhysicalMonitorInfo { Bounds = new Rectangle(0, 0, 3840, 2160), DpiX = 144, IsPrimary = true }
            };

            Rectangle union = DpiHelper.ComputeVirtualDesktopBounds(monitors);
            Assert.Equal(new Rectangle(-1920, 0, 5760, 2160), union);

            Rectangle adjusted = DpiHelper.ComputeBorderlessTargetRect(
                new Rectangle(0, 0, 1920, 1080),
                offsetL: 10,
                offsetT: 20,
                offsetR: -10,
                offsetB: -20);
            Assert.Equal(new Rectangle(10, 20, 1900, 1040), adjusted);
        }

        [Fact]
        public void IconHelper_BoundedLruCacheAndFallbackPng_AreValidAndEvictOldest()
        {
            IconHelper.ClearCache();
            byte[] fallback = IconHelper.GetFallbackPngBytes();
            Assert.NotNull(fallback);
            Assert.True(fallback.Length >= 32);
            Assert.Equal(0x89, fallback[0]);
            Assert.Equal(0x50, fallback[1]); // 'P'
            Assert.Equal(0x4E, fallback[2]); // 'N'
            Assert.Equal(0x47, fallback[3]); // 'G'

            int total = IconHelper.MaxCacheEntries + 25;
            for (int i = 0; i < total; i++)
            {
                IconHelper.PutInCache($"k_{i}", fallback);
            }

            Assert.Equal(IconHelper.MaxCacheEntries, IconHelper.CacheCount);
            Assert.False(IconHelper.TryGetIconPngBytes("k_0", out _));
            Assert.True(IconHelper.TryGetIconPngBytes($"k_{total - 1}", out _));

            IconHelper.ClearCache();
        }

        [Fact]
        public void Uac_IsProcessElevated_MatchesCurrentProcessAndSafelyHandlesInvalidPids()
        {
            int selfPid = Process.GetCurrentProcess().Id;
            Assert.Equal(Uac.Elevated, Uac.IsProcessElevated(selfPid));
            Assert.False(Uac.IsProcessElevated(-1));
            _ = Uac.IsProcessElevated(0);
            _ = Uac.IsProcessElevated(9999999);
        }

        [Fact]
        public void CoreServices_DisposeIsIdempotentAndReleasesHooksAndAudioCallbacks()
        {
            var hookService = new WinEventHookService();
            var cursorService = new CursorClipService(hookService);
            var audioService = new WasapiAudioService(hookService);

            try
            {
                hookService.Start();
                Assert.True(hookService.ActiveHookCount >= 4);
                Assert.True(audioService.IsNotificationClientRegistered);

                int beforeRefresh = audioService.EndpointRefreshCount;
                audioService.RefreshDefaultDeviceAndReapplyMute();
                Assert.Equal(beforeRefresh + 1, audioService.EndpointRefreshCount);

                // First Dispose
                audioService.Dispose();
                cursorService.Dispose();
                hookService.Dispose();

                Assert.False(audioService.IsNotificationClientRegistered);
                Assert.Equal(0, audioService.MutedProcessCount);
                Assert.False(cursorService.IsClipped);
                Assert.Equal(0, hookService.ActiveHookCount);

                // Second Dispose must be safely idempotent
                audioService.Dispose();
                cursorService.Dispose();
                hookService.Dispose();
            }
            finally
            {
                audioService.Dispose();
                cursorService.Dispose();
                hookService.Dispose();
            }
        }
    }
}
