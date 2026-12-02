// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BorderlessGaming.Logic.Serialization;
using BorderlessGaming.Logic.Updates;
using Xunit;

namespace BorderlessGaming.Tests
{
    public class GitHubUpdateServiceTests : IDisposable
    {
        private readonly string _tempDir;
        private readonly string _settingsPath;

        public GitHubUpdateServiceTests()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "BG_UpdateTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            _settingsPath = Path.Combine(_tempDir, "settings.json");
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

        private sealed class StubHttpMessageHandler : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;

            public int CallCount { get; private set; }
            public string LastUserAgent { get; private set; }

            public StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
            {
                _handler = handler;
            }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                CallCount++;
                LastUserAgent = request.Headers.UserAgent?.ToString() ?? string.Empty;
                return _handler(request, cancellationToken);
            }
        }

        [Theory]
        [InlineData("v9.7.0", "9.6.0", UpdateCheckStatus.UpdateAvailable, true)]
        [InlineData("v9.6.0", "9.6.0", UpdateCheckStatus.UpToDate, false)]
        [InlineData("9.6.0.0", "9.6.0", UpdateCheckStatus.UpToDate, false)]
        [InlineData("v9.5.9", "9.6.0", UpdateCheckStatus.UpToDate, false)]
        [InlineData("not-a-version", "9.6.0", UpdateCheckStatus.OfflineOrError, false)]
        public async Task CheckForUpdatesAsync_ComparesSemanticVersionsAccurately(
            string remoteTag,
            string currentVer,
            UpdateCheckStatus expectedStatus,
            bool expectedAvailable)
        {
            var store = new ModernSettingsStore(_settingsPath);
            DateTime fixedUtc = new DateTime(2026, 11, 26, 12, 0, 0, DateTimeKind.Utc);
            string jsonPayload = $@"{{
                ""tag_name"": ""{remoteTag}"",
                ""name"": ""Release {remoteTag}"",
                ""html_url"": ""https://github.com/EmikoTabaka/BorderlessGaming-Modern/releases/tag/{remoteTag}"",
                ""published_at"": ""2026-11-25T10:00:00Z""
            }}";

            var handler = new StubHttpMessageHandler((req, ct) =>
            {
                var resp = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(jsonPayload, Encoding.UTF8, "application/json")
                };
                return Task.FromResult(resp);
            });

            using var httpClient = new HttpClient(handler);
            var service = new GitHubUpdateService(
                store,
                httpClient,
                () => fixedUtc,
                Version.Parse(currentVer));

            UpdateCheckResult result = await service.CheckForUpdatesAsync(force: true);

            Assert.Equal(expectedStatus, result.Status);
            Assert.Equal(expectedAvailable, result.IsUpdateAvailable);
            Assert.Equal(1, handler.CallCount);
            Assert.StartsWith("BorderlessGaming-Modern/", handler.LastUserAgent);
            Assert.Equal("EmikoTabaka/BorderlessGaming-Modern", service.RepositorySlug);
        }

        [Fact]
        public async Task CheckForUpdatesAsync_Enforces24HourThrottleAndRespectsForceOverride()
        {
            var store = new ModernSettingsStore(_settingsPath);
            DateTime currentUtc = new DateTime(2026, 11, 26, 12, 0, 0, DateTimeKind.Utc);

            var handler = new StubHttpMessageHandler((req, ct) =>
            {
                var resp = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        @"{""tag_name"": ""v9.8.0"", ""name"": ""v9.8.0"", ""html_url"": ""https://github.com/EmikoTabaka/BorderlessGaming-Modern/releases/tag/v9.8.0""}",
                        Encoding.UTF8,
                        "application/json")
                };
                return Task.FromResult(resp);
            });

            using var httpClient = new HttpClient(handler);
            var service = new GitHubUpdateService(
                store,
                httpClient,
                () => currentUtc,
                new Version(9, 6, 0, 0));

            // Initial auto check runs because LastUpdateCheckUtc is null
            UpdateCheckResult first = await service.CheckForUpdatesAsync(force: false);
            Assert.Equal(UpdateCheckStatus.UpdateAvailable, first.Status);
            Assert.Equal(1, handler.CallCount);

            // Second service instance 4 hours later sees persisted LastUpdateCheckUtc and throttles
            currentUtc = currentUtc.AddHours(4);
            var serviceLaterSameDay = new GitHubUpdateService(
                store,
                httpClient,
                () => currentUtc,
                new Version(9, 6, 0, 0));

            Assert.False(serviceLaterSameDay.ShouldAutoCheck());
            UpdateCheckResult throttled = await serviceLaterSameDay.CheckForUpdatesAsync(force: false);
            Assert.Equal(UpdateCheckStatus.Throttled, throttled.Status);
            Assert.Equal(1, handler.CallCount);

            // Forced manual check bypasses throttle
            UpdateCheckResult forced = await serviceLaterSameDay.CheckForUpdatesAsync(force: true);
            Assert.Equal(UpdateCheckStatus.UpdateAvailable, forced.Status);
            Assert.Equal(2, handler.CallCount);

            // After 24+ hours, auto check is allowed again
            currentUtc = currentUtc.AddHours(24);
            Assert.True(serviceLaterSameDay.ShouldAutoCheck());
            UpdateCheckResult nextDay = await serviceLaterSameDay.CheckForUpdatesAsync(force: false);
            Assert.Equal(UpdateCheckStatus.UpdateAvailable, nextDay.Status);
            Assert.Equal(3, handler.CallCount);

            // When auto-check disabled, ShouldAutoCheck returns false
            serviceLaterSameDay.SetAutoCheck(false);
            currentUtc = currentUtc.AddHours(48);
            Assert.False(serviceLaterSameDay.ShouldAutoCheck());
        }

        [Fact]
        public async Task CheckForUpdatesAsync_HandlesHttpErrorsAndTimeoutsWithoutThrowing()
        {
            var store = new ModernSettingsStore(_settingsPath);

            var rateLimitedHandler = new StubHttpMessageHandler((req, ct) =>
                Task.FromResult(new HttpResponseMessage((HttpStatusCode)429)));
            using (var client429 = new HttpClient(rateLimitedHandler))
            {
                var svc = new GitHubUpdateService(store, client429, currentVersionOverride: new Version(9, 6, 0, 0));
                UpdateCheckResult res429 = await svc.CheckForUpdatesAsync(force: true);
                Assert.Equal(UpdateCheckStatus.OfflineOrError, res429.Status);
                Assert.False(res429.IsUpdateAvailable);
                Assert.Contains("429", res429.ErrorMessage);
            }

            var timeoutHandler = new StubHttpMessageHandler(async (req, ct) =>
            {
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
                return new HttpResponseMessage(HttpStatusCode.OK);
            });
            using (var timeoutClient = new HttpClient(timeoutHandler))
            {
                var svcTimeout = new GitHubUpdateService(
                    store,
                    timeoutClient,
                    currentVersionOverride: new Version(9, 6, 0, 0),
                    requestTimeout: TimeSpan.FromMilliseconds(80));
                UpdateCheckResult resTimeout = await svcTimeout.CheckForUpdatesAsync(force: true);
                Assert.Equal(UpdateCheckStatus.OfflineOrError, resTimeout.Status);
                Assert.False(resTimeout.IsUpdateAvailable);
            }
        }
    }
}
