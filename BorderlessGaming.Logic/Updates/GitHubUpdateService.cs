// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using BorderlessGaming.Logic.Serialization;

namespace BorderlessGaming.Logic.Updates
{
    public sealed class GitHubUpdateService : IGitHubUpdateService
    {
        public static readonly TimeSpan AutoCheckInterval = TimeSpan.FromHours(24);
        public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);

        private static readonly Regex ValidSlugRegex = new Regex(@"^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$", RegexOptions.Compiled);
        private static readonly HttpClient SharedHttpClient = CreateSharedHttpClient();

        private readonly ModernSettingsStore _settingsStore;
        private readonly HttpClient _httpClient;
        private readonly Func<DateTime> _utcNowProvider;
        private readonly Version _currentVersion;
        private readonly TimeSpan _requestTimeout;
        private readonly object _stateLock = new object();

        private UpdateCheckResult _lastResult;

        public GitHubUpdateService(
            ModernSettingsStore settingsStore = null,
            HttpClient httpClient = null,
            Func<DateTime> utcNowProvider = null,
            Version currentVersionOverride = null,
            TimeSpan? requestTimeout = null)
        {
            _settingsStore = settingsStore ?? new ModernSettingsStore();
            _httpClient = httpClient ?? SharedHttpClient;
            _utcNowProvider = utcNowProvider ?? (() => DateTime.UtcNow);
            _currentVersion = NormalizeVersion(currentVersionOverride ?? ResolveAssemblyVersion());
            _requestTimeout = requestTimeout ?? DefaultTimeout;
        }

        public Version CurrentVersion => _currentVersion;

        public UpdateCheckResult LastResult
        {
            get
            {
                lock (_stateLock)
                {
                    return _lastResult;
                }
            }
        }

        public bool CheckForUpdatesAutomatically => _settingsStore.Load().CheckForUpdatesAutomatically;

        public DateTime? LastUpdateCheckUtc => _settingsStore.Load().LastUpdateCheckUtc;

        public string RepositorySlug
        {
            get
            {
                return SanitizeRepositorySlug(_settingsStore.Load().UpdateRepositorySlug);
            }
        }

        public void SetAutoCheck(bool enabled)
        {
            _settingsStore.Update(doc =>
            {
                doc.CheckForUpdatesAutomatically = enabled;
            });
        }

        public bool ShouldAutoCheck(DateTime? utcNow = null)
        {
            var doc = _settingsStore.Load();
            if (!doc.CheckForUpdatesAutomatically)
            {
                return false;
            }

            if (!doc.LastUpdateCheckUtc.HasValue)
            {
                return true;
            }

            DateTime now = EnsureUtc(utcNow ?? _utcNowProvider());
            DateTime last = EnsureUtc(doc.LastUpdateCheckUtc.Value);
            return now - last >= AutoCheckInterval;
        }

        public async Task<UpdateCheckResult> CheckForUpdatesAsync(
            bool force = false,
            CancellationToken cancellationToken = default)
        {
            DateTime now = EnsureUtc(_utcNowProvider());
            var doc = _settingsStore.Load();
            string slug = SanitizeRepositorySlug(doc.UpdateRepositorySlug);
            string currentVerStr = FormatVersion(_currentVersion);

            if (!force && !ShouldAutoCheck(now))
            {
                UpdateCheckResult throttled = CreateBaseResult(
                    UpdateCheckStatus.Throttled,
                    currentVerStr,
                    doc.LastUpdateCheckUtc);
                lock (_stateLock)
                {
                    if (_lastResult != null && _lastResult.Status != UpdateCheckStatus.Throttled)
                    {
                        return _lastResult;
                    }
                    _lastResult = throttled;
                }
                return throttled;
            }

            string endpoint = $"https://api.github.com/repos/{slug}/releases/latest";

            try
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                if (_requestTimeout > TimeSpan.Zero)
                {
                    timeoutCts.CancelAfter(_requestTimeout);
                }

                using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
                request.Headers.TryAddWithoutValidation("User-Agent", $"BorderlessGaming-Modern/{currentVerStr}");
                request.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");

                using HttpResponseMessage response = await _httpClient
                    .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token)
                    .ConfigureAwait(false);

                if (!response.IsSuccessStatusCode)
                {
                    var failed = CreateOfflineResult(
                        currentVerStr,
                        doc.LastUpdateCheckUtc,
                        $"HTTP {(int)response.StatusCode}");
                    StoreLastResult(failed, preserveCachedUpdateOnError: !force);
                    return failed;
                }

                string json = await ReadResponseBoundedAsync(response.Content, 2 * 1024 * 1024, timeoutCts.Token)
                    .ConfigureAwait(false);

                if (string.IsNullOrWhiteSpace(json))
                {
                    var empty = CreateOfflineResult(currentVerStr, doc.LastUpdateCheckUtc, "Empty response");
                    StoreLastResult(empty, preserveCachedUpdateOnError: !force);
                    return empty;
                }

                using JsonDocument parsed = JsonDocument.Parse(json);
                JsonElement root = parsed.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    var invalidJson = CreateOfflineResult(currentVerStr, doc.LastUpdateCheckUtc, "Invalid release payload");
                    StoreLastResult(invalidJson, preserveCachedUpdateOnError: !force);
                    return invalidJson;
                }

                if (TryGetJsonBool(root, "draft") || TryGetJsonBool(root, "prerelease"))
                {
                    var ignoredPrerelease = CreateBaseResult(
                        UpdateCheckStatus.UpToDate,
                        currentVerStr,
                        now);
                    try
                    {
                        _settingsStore.Update(updatedDoc => updatedDoc.LastUpdateCheckUtc = now);
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                    {
                        DiagnosticLog.LogWarning("GitHubUpdateService", "Could not persist LastUpdateCheckUtc after prerelease check", ex);
                    }
                    StoreLastResult(ignoredPrerelease, preserveCachedUpdateOnError: false);
                    return ignoredPrerelease;
                }

                string tagName = TryGetJsonString(root, "tag_name");
                if (!TryParseSemanticVersion(tagName, out Version latestVersion))
                {
                    var badTag = CreateOfflineResult(currentVerStr, doc.LastUpdateCheckUtc, "Unrecognized release tag");
                    StoreLastResult(badTag, preserveCachedUpdateOnError: !force);
                    return badTag;
                }

                string releaseName = TryGetJsonString(root, "name");
                if (string.IsNullOrWhiteSpace(releaseName))
                {
                    releaseName = tagName ?? FormatVersion(latestVersion);
                }

                string htmlUrl = TryGetJsonString(root, "html_url");
                if (string.IsNullOrWhiteSpace(htmlUrl) ||
                    !Uri.TryCreate(htmlUrl, UriKind.Absolute, out Uri releaseUri) ||
                    releaseUri.Scheme != Uri.UriSchemeHttps ||
                    (!string.Equals(releaseUri.Host, "github.com", StringComparison.OrdinalIgnoreCase) &&
                     !releaseUri.Host.EndsWith(".github.com", StringComparison.OrdinalIgnoreCase)))
                {
                    htmlUrl = $"https://github.com/{slug}/releases";
                }

                DateTime? publishedAtUtc = null;
                string publishedRaw = TryGetJsonString(root, "published_at");
                if (!string.IsNullOrWhiteSpace(publishedRaw) &&
                    DateTime.TryParse(
                        publishedRaw,
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal,
                        out DateTime parsedDate))
                {
                    publishedAtUtc = parsedDate;
                }

                // Persist timestamp atomically on successful release query
                try
                {
                    _settingsStore.Update(updatedDoc =>
                    {
                        updatedDoc.LastUpdateCheckUtc = now;
                    });
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    DiagnosticLog.LogWarning("GitHubUpdateService", "Could not persist LastUpdateCheckUtc", ex);
                }

                bool isNewer = CompareVersions(latestVersion, _currentVersion) > 0;
                var result = new UpdateCheckResult
                {
                    Status = isNewer ? UpdateCheckStatus.UpdateAvailable : UpdateCheckStatus.UpToDate,
                    IsUpdateAvailable = isNewer,
                    CurrentVersion = currentVerStr,
                    LatestVersion = FormatVersion(latestVersion),
                    ReleaseName = releaseName,
                    ReleaseUrl = htmlUrl,
                    PublishedAtUtc = publishedAtUtc,
                    CheckedAtUtc = now,
                    ErrorMessage = string.Empty
                };

                StoreLastResult(result, preserveCachedUpdateOnError: false);
                return result;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                var cancelled = CreateOfflineResult(currentVerStr, doc.LastUpdateCheckUtc, "Cancelled");
                StoreLastResult(cancelled, preserveCachedUpdateOnError: !force);
                return cancelled;
            }
            catch (Exception ex)
            {
                DiagnosticLog.LogWarning("GitHubUpdateService", "GitHub update check failed", ex);
                var offline = CreateOfflineResult(currentVerStr, doc.LastUpdateCheckUtc, ex.Message);
                StoreLastResult(offline, preserveCachedUpdateOnError: !force);
                return offline;
            }
        }

        public static bool TryParseSemanticVersion(string raw, out Version version)
        {
            version = null;
            if (string.IsNullOrWhiteSpace(raw))
            {
                return false;
            }

            string cleaned = raw.Trim();
            if (cleaned.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            {
                cleaned = cleaned.Substring(1).Trim();
            }

            int dashIdx = cleaned.IndexOf('-');
            if (dashIdx >= 0)
            {
                cleaned = cleaned.Substring(0, dashIdx);
            }

            int plusIdx = cleaned.IndexOf('+');
            if (plusIdx >= 0)
            {
                cleaned = cleaned.Substring(0, plusIdx);
            }

            cleaned = cleaned.Trim();
            if (string.IsNullOrEmpty(cleaned))
            {
                return false;
            }

            if (!cleaned.Contains('.') && int.TryParse(cleaned, NumberStyles.Integer, CultureInfo.InvariantCulture, out int singleMajor) && singleMajor >= 0)
            {
                version = new Version(singleMajor, 0, 0, 0);
                return true;
            }

            if (!Version.TryParse(cleaned, out Version parsed))
            {
                return false;
            }

            version = NormalizeVersion(parsed);
            return true;
        }

        public static int CompareVersions(Version left, Version right)
        {
            Version a = NormalizeVersion(left);
            Version b = NormalizeVersion(right);
            return a.CompareTo(b);
        }

        public static Version NormalizeVersion(Version version)
        {
            if (version == null)
            {
                return new Version(0, 0, 0, 0);
            }

            return new Version(
                Math.Max(0, version.Major),
                Math.Max(0, version.Minor),
                Math.Max(0, version.Build),
                Math.Max(0, version.Revision));
        }

        public static string FormatVersion(Version version)
        {
            Version norm = NormalizeVersion(version);
            return norm.Revision > 0
                ? $"{norm.Major}.{norm.Minor}.{norm.Build}.{norm.Revision}"
                : $"{norm.Major}.{norm.Minor}.{norm.Build}";
        }

        private static Version ResolveAssemblyVersion()
        {
            Assembly entry = Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();
            return entry?.GetName()?.Version ?? new Version(1, 0, 0, 0);
        }

        private static HttpClient CreateSharedHttpClient()
        {
            return new HttpClient
            {
                Timeout = Timeout.InfiniteTimeSpan
            };
        }

        private static string SanitizeRepositorySlug(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return ModernSettingsDocument.DefaultRepositorySlug;
            }

            string trimmed = raw.Trim();
            if (!ValidSlugRegex.IsMatch(trimmed))
            {
                return ModernSettingsDocument.DefaultRepositorySlug;
            }

            string[] parts = trimmed.Split('/');
            if (parts.Length != 2 ||
                parts[0] == "." || parts[0] == ".." ||
                parts[1] == "." || parts[1] == "..")
            {
                return ModernSettingsDocument.DefaultRepositorySlug;
            }

            return trimmed;
        }

        private static DateTime EnsureUtc(DateTime dt)
        {
            return dt.Kind == DateTimeKind.Utc ? dt : dt.ToUniversalTime();
        }

        private static string TryGetJsonString(JsonElement obj, string propertyName)
        {
            if (obj.TryGetProperty(propertyName, out JsonElement prop) && prop.ValueKind == JsonValueKind.String)
            {
                return prop.GetString();
            }
            return null;
        }

        private static bool TryGetJsonBool(JsonElement obj, string propertyName)
        {
            if (obj.TryGetProperty(propertyName, out JsonElement prop))
            {
                if (prop.ValueKind == JsonValueKind.True)
                {
                    return true;
                }
                if (prop.ValueKind == JsonValueKind.False)
                {
                    return false;
                }
                if (prop.ValueKind == JsonValueKind.String && bool.TryParse(prop.GetString(), out bool parsed))
                {
                    return parsed;
                }
            }
            return false;
        }

        private static async Task<string> ReadResponseBoundedAsync(
            HttpContent content,
            int maxBytes,
            CancellationToken cancellationToken)
        {
            if (content == null)
            {
                return string.Empty;
            }

            if (content.Headers.ContentLength.HasValue && content.Headers.ContentLength.Value > maxBytes)
            {
                throw new InvalidDataException($"Update response exceeds {maxBytes} bytes.");
            }

            using Stream stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var ms = new MemoryStream();
            var buffer = new byte[8192];
            int totalRead = 0;
            while (true)
            {
                int read = await stream.ReadAsync(buffer, 0, buffer.Length, cancellationToken).ConfigureAwait(false);
                if (read <= 0)
                {
                    break;
                }

                totalRead += read;
                if (totalRead > maxBytes)
                {
                    throw new InvalidDataException($"Update response exceeds {maxBytes} bytes.");
                }

                ms.Write(buffer, 0, read);
            }

            return Encoding.UTF8.GetString(ms.ToArray());
        }

        private static UpdateCheckResult CreateBaseResult(
            UpdateCheckStatus status,
            string currentVersion,
            DateTime? checkedAtUtc)
        {
            return new UpdateCheckResult
            {
                Status = status,
                IsUpdateAvailable = false,
                CurrentVersion = currentVersion,
                LatestVersion = currentVersion,
                CheckedAtUtc = checkedAtUtc
            };
        }

        private static UpdateCheckResult CreateOfflineResult(
            string currentVersion,
            DateTime? lastCheckedAtUtc,
            string errorMessage)
        {
            return new UpdateCheckResult
            {
                Status = UpdateCheckStatus.OfflineOrError,
                IsUpdateAvailable = false,
                CurrentVersion = currentVersion,
                LatestVersion = string.Empty,
                CheckedAtUtc = lastCheckedAtUtc,
                ErrorMessage = errorMessage ?? string.Empty
            };
        }

        private void StoreLastResult(UpdateCheckResult result, bool preserveCachedUpdateOnError)
        {
            lock (_stateLock)
            {
                if (preserveCachedUpdateOnError &&
                    result != null &&
                    result.Status == UpdateCheckStatus.OfflineOrError &&
                    _lastResult != null &&
                    _lastResult.IsUpdateAvailable)
                {
                    result.IsUpdateAvailable = true;
                    result.LatestVersion = _lastResult.LatestVersion;
                    result.ReleaseName = _lastResult.ReleaseName;
                    result.ReleaseUrl = _lastResult.ReleaseUrl;
                    result.PublishedAtUtc = _lastResult.PublishedAtUtc;
                    return;
                }

                _lastResult = result;
            }
        }
    }
}
