// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using BorderlessGaming.Logic.Serialization;
using BorderlessGaming.Logic.System;

namespace BorderlessGaming.Logic.Localization
{
    public sealed class LanguageDescriptor
    {
        public string Code { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public string Locale { get; init; } = string.Empty;
        public string Author { get; init; } = string.Empty;
        public string FilePath { get; init; } = string.Empty;
        public bool IsUserOverride { get; init; }
    }

    public sealed class LanguageCatalogService
    {
        private sealed class CachedLanguagePack
        {
            public LanguageDescriptor Descriptor { get; init; }
            public Dictionary<string, string> Strings { get; init; }
            public DateTime LastWriteUtc { get; init; }
        }

        private readonly string _builtInLanguagesDir;
        private readonly string _userLanguagesDir;
        private readonly object _cacheLock = new object();

        private Dictionary<string, CachedLanguagePack> _builtInPacks =
            new Dictionary<string, CachedLanguagePack>(StringComparer.OrdinalIgnoreCase);
        private Dictionary<string, CachedLanguagePack> _userPacks =
            new Dictionary<string, CachedLanguagePack>(StringComparer.OrdinalIgnoreCase);
        private Dictionary<string, CachedLanguagePack> _cache =
            new Dictionary<string, CachedLanguagePack>(StringComparer.OrdinalIgnoreCase);
        private bool _hasDiscovered;

        public LanguageCatalogService(
            string builtInLanguagesDir = null,
            string userLanguagesDir = null)
        {
            _builtInLanguagesDir = string.IsNullOrWhiteSpace(builtInLanguagesDir)
                ? ResolveDefaultBuiltInLanguagesDirectory()
                : builtInLanguagesDir;

            _userLanguagesDir = userLanguagesDir == null
                ? AppEnvironment.LanguagePath
                : userLanguagesDir;
        }

        public string BuiltInLanguagesDirectory => _builtInLanguagesDir;

        public string UserLanguagesDirectory => _userLanguagesDir;

        private static readonly HashSet<string> ReservedLanguageCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "__proto__",
            "constructor",
            "prototype"
        };

        public static string SanitizeLanguageCode(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return null;
            }

            string trimmed = raw.Trim().ToLowerInvariant();
            if (trimmed.Length == 0 || trimmed.Length > 16 || ReservedLanguageCodes.Contains(trimmed))
            {
                return null;
            }

            foreach (char ch in trimmed)
            {
                bool valid = (ch >= 'a' && ch <= 'z') ||
                             (ch >= '0' && ch <= '9') ||
                             ch == '-' ||
                             ch == '_';
                if (!valid)
                {
                    return null;
                }
            }

            return trimmed;
        }

        public static string MapCultureToLanguageCode(CultureInfo culture)
        {
            if (culture == null)
            {
                return "en";
            }

            string fullName = (culture.Name ?? string.Empty).Trim().ToLowerInvariant();
            if (fullName.StartsWith("zh", StringComparison.Ordinal))
            {
                if (fullName.Contains("hant", StringComparison.Ordinal) ||
                    string.Equals(fullName, "zh-tw", StringComparison.Ordinal) ||
                    string.Equals(fullName, "zh-hk", StringComparison.Ordinal) ||
                    string.Equals(fullName, "zh-mo", StringComparison.Ordinal) ||
                    fullName.EndsWith("-tw", StringComparison.Ordinal) ||
                    fullName.EndsWith("-hk", StringComparison.Ordinal) ||
                    fullName.EndsWith("-mo", StringComparison.Ordinal))
                {
                    return "zh-tw";
                }

                return "zh-cn";
            }

            return SanitizeLanguageCode(culture.TwoLetterISOLanguageName) ?? "en";
        }

        public static string DetectSystemLanguageCode(CultureInfo culture = null)
        {
            return MapCultureToLanguageCode(culture ?? CultureInfo.CurrentUICulture);
        }

        public static string ResolveDefaultBuiltInLanguagesDirectory()
        {
            string fromBase = Path.Combine(AppContext.BaseDirectory, "Languages");
            if (Directory.Exists(fromBase))
            {
                return fromBase;
            }

            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int depth = 0; depth < 6 && dir != null; depth++)
            {
                string candidate = Path.Combine(dir.FullName, "Languages");
                if (Directory.Exists(candidate))
                {
                    return candidate;
                }
                dir = dir.Parent;
            }

            return fromBase;
        }

        public IReadOnlyList<LanguageDescriptor> DiscoverLanguages()
        {
            lock (_cacheLock)
            {
                var builtIn = new Dictionary<string, CachedLanguagePack>(StringComparer.OrdinalIgnoreCase);
                var user = new Dictionary<string, CachedLanguagePack>(StringComparer.OrdinalIgnoreCase);

                ScanDirectory(_builtInLanguagesDir, isUserOverride: false, builtIn, _builtInPacks);
                ScanDirectory(_userLanguagesDir, isUserOverride: true, user, _userPacks);

                var discovered = new Dictionary<string, CachedLanguagePack>(builtIn, StringComparer.OrdinalIgnoreCase);
                foreach (var kvp in user)
                {
                    discovered[kvp.Key] = kvp.Value;
                }

                _builtInPacks = builtIn;
                _userPacks = user;
                _cache = discovered;
                _hasDiscovered = true;

                return discovered.Values
                    .Select(entry => entry.Descriptor)
                    .OrderBy(GetSortRank)
                    .ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(d => d.Code, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
        }

        public string ResolveEffectiveLanguage(string requestedCode, CultureInfo systemCulture = null)
        {
            lock (_cacheLock)
            {
                if (!_hasDiscovered)
                {
                    DiscoverLanguages();
                }

                string sanitized = SanitizeLanguageCode(requestedCode);
                if (!string.IsNullOrEmpty(sanitized))
                {
                    if (_cache.TryGetValue(sanitized, out CachedLanguagePack exact))
                    {
                        return exact.Descriptor.Code;
                    }

                    string normalizedTag = sanitized.Replace('_', '-');
                    if (!string.Equals(normalizedTag, sanitized, StringComparison.Ordinal) &&
                        _cache.TryGetValue(normalizedTag, out CachedLanguagePack normPack))
                    {
                        return normPack.Descriptor.Code;
                    }

                    if (normalizedTag.StartsWith("zh-", StringComparison.Ordinal) ||
                        string.Equals(normalizedTag, "zh", StringComparison.Ordinal))
                    {
                        string mappedZh = (normalizedTag.Contains("hant", StringComparison.Ordinal) ||
                                           normalizedTag.EndsWith("-tw", StringComparison.Ordinal) ||
                                           normalizedTag.EndsWith("-hk", StringComparison.Ordinal) ||
                                           normalizedTag.EndsWith("-mo", StringComparison.Ordinal))
                            ? "zh-tw"
                            : "zh-cn";
                        if (_cache.TryGetValue(mappedZh, out CachedLanguagePack zhPack))
                        {
                            return zhPack.Descriptor.Code;
                        }
                    }

                    int dashIdx = normalizedTag.IndexOf('-');
                    if (dashIdx > 0)
                    {
                        string baseCode = normalizedTag.Substring(0, dashIdx);
                        if (_cache.TryGetValue(baseCode, out CachedLanguagePack basePack))
                        {
                            return basePack.Descriptor.Code;
                        }
                    }
                }

                if (string.IsNullOrWhiteSpace(requestedCode))
                {
                    string detected = DetectSystemLanguageCode(systemCulture);
                    if (!string.IsNullOrEmpty(detected) && _cache.ContainsKey(detected))
                    {
                        return _cache[detected].Descriptor.Code;
                    }
                }

                if (_cache.ContainsKey("en"))
                {
                    return "en";
                }

                if (_cache.ContainsKey("pl"))
                {
                    return "pl";
                }

                LanguageDescriptor first = _cache.Values
                    .Select(v => v.Descriptor)
                    .OrderBy(GetSortRank)
                    .ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
                    .FirstOrDefault();

                return first?.Code ?? sanitized ?? "en";
            }
        }

        public string GetLanguageLocale(string requestedCode)
        {
            lock (_cacheLock)
            {
                if (!_hasDiscovered)
                {
                    DiscoverLanguages();
                }

                string effective = ResolveEffectiveLanguage(requestedCode);
                if (_cache.TryGetValue(effective, out CachedLanguagePack pack) &&
                    !string.IsNullOrWhiteSpace(pack.Descriptor.Locale))
                {
                    return pack.Descriptor.Locale;
                }

                return string.Equals(effective, "pl", StringComparison.OrdinalIgnoreCase) ? "pl-PL" : "en-US";
            }
        }

        public Dictionary<string, string> GetMergedTranslations(string requestedCode)
        {
            lock (_cacheLock)
            {
                if (!_hasDiscovered)
                {
                    DiscoverLanguages();
                }

                var merged = new Dictionary<string, string>(StringComparer.Ordinal);
                string effective = ResolveEffectiveLanguage(requestedCode);

                // Layer order: built-in EN -> user EN override -> built-in target -> user target override.
                MergePackStrings(merged, _builtInPacks, "en");
                MergePackStrings(merged, _userPacks, "en");

                if (!string.Equals(effective, "en", StringComparison.OrdinalIgnoreCase))
                {
                    MergePackStrings(merged, _builtInPacks, effective);
                    MergePackStrings(merged, _userPacks, effective);
                }

                return merged;
            }
        }

        public string GetString(string requestedCode, string key, string fallback = "")
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                return fallback ?? string.Empty;
            }

            lock (_cacheLock)
            {
                if (!_hasDiscovered)
                {
                    DiscoverLanguages();
                }

                string effective = ResolveEffectiveLanguage(requestedCode);
                if (TryGetPackString(_userPacks, effective, key, out string val) ||
                    TryGetPackString(_builtInPacks, effective, key, out val) ||
                    (!string.Equals(effective, "en", StringComparison.OrdinalIgnoreCase) &&
                     (TryGetPackString(_userPacks, "en", key, out val) ||
                      TryGetPackString(_builtInPacks, "en", key, out val))))
                {
                    return val;
                }

                return fallback ?? string.Empty;
            }
        }

        private static void MergePackStrings(
            Dictionary<string, string> destination,
            IReadOnlyDictionary<string, CachedLanguagePack> sourcePacks,
            string code)
        {
            if (!sourcePacks.TryGetValue(code, out CachedLanguagePack pack))
            {
                return;
            }

            foreach (var kvp in pack.Strings)
            {
                if (!string.IsNullOrWhiteSpace(kvp.Value))
                {
                    destination[kvp.Key] = kvp.Value;
                }
            }
        }

        private static bool TryGetPackString(
            IReadOnlyDictionary<string, CachedLanguagePack> sourcePacks,
            string code,
            string key,
            out string value)
        {
            if (sourcePacks.TryGetValue(code, out CachedLanguagePack pack) &&
                pack.Strings.TryGetValue(key, out string candidate) &&
                !string.IsNullOrWhiteSpace(candidate))
            {
                value = candidate;
                return true;
            }

            value = null;
            return false;
        }

        private static int GetSortRank(LanguageDescriptor d)
        {
            if (string.Equals(d.Code, "en", StringComparison.OrdinalIgnoreCase))
            {
                return 0;
            }
            if (string.Equals(d.Code, "pl", StringComparison.OrdinalIgnoreCase))
            {
                return 1;
            }
            return 2;
        }

        private void ScanDirectory(
            string directoryPath,
            bool isUserOverride,
            Dictionary<string, CachedLanguagePack> target,
            IReadOnlyDictionary<string, CachedLanguagePack> previousPacks)
        {
            if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
            {
                return;
            }

            string[] files;
            try
            {
                files = Directory.GetFiles(directoryPath, "*.json", SearchOption.TopDirectoryOnly);
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception ex)
            {
                DiagnosticLog.LogWarning("LanguageCatalogService", $"Failed to scan language directory '{directoryPath}'", ex);
                return;
            }

            foreach (string file in files)
            {
                CachedLanguagePack parsed = TryLoadPack(file, isUserOverride, previousPacks);
                if (parsed != null)
                {
                    target[parsed.Descriptor.Code] = parsed;
                }
            }
        }

        private CachedLanguagePack TryLoadPack(
            string filePath,
            bool isUserOverride,
            IReadOnlyDictionary<string, CachedLanguagePack> previousPacks)
        {
            try
            {
                DateTime lastWrite = File.GetLastWriteTimeUtc(filePath);
                foreach (CachedLanguagePack existing in previousPacks.Values)
                {
                    if (string.Equals(existing.Descriptor.FilePath, filePath, StringComparison.OrdinalIgnoreCase) &&
                        existing.Descriptor.IsUserOverride == isUserOverride &&
                        existing.LastWriteUtc == lastWrite)
                    {
                        return existing;
                    }
                }

                string raw = File.ReadAllText(filePath, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(raw))
                {
                    return null;
                }

                using var doc = JsonDocument.Parse(raw);
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    return null;
                }

                string stemCode = SanitizeLanguageCode(Path.GetFileNameWithoutExtension(filePath));
                string metaCode = null;
                string metaName = null;
                string metaLocale = null;
                string metaAuthor = string.Empty;

                if (doc.RootElement.TryGetProperty("_meta", out JsonElement metaEl) &&
                    metaEl.ValueKind == JsonValueKind.Object)
                {
                    metaCode = SanitizeLanguageCode(TryGetString(metaEl, "code"));
                    metaName = TryGetString(metaEl, "name");
                    metaLocale = TryGetString(metaEl, "locale");
                    metaAuthor = TryGetString(metaEl, "author") ?? string.Empty;
                }

                string effectiveCode = metaCode ?? stemCode;
                if (string.IsNullOrEmpty(effectiveCode))
                {
                    return null;
                }

                string effectiveName = !string.IsNullOrWhiteSpace(metaName)
                    ? metaName.Trim()
                    : effectiveCode.ToUpperInvariant();

                string effectiveLocale = !string.IsNullOrWhiteSpace(metaLocale)
                    ? metaLocale.Trim()
                    : effectiveCode;

                var flat = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (JsonProperty prop in doc.RootElement.EnumerateObject())
                {
                    if (string.Equals(prop.Name, "_meta", StringComparison.Ordinal))
                    {
                        continue;
                    }
                    FlattenJson(prop.Value, prop.Name, flat);
                }

                var descriptor = new LanguageDescriptor
                {
                    Code = effectiveCode,
                    Name = effectiveName,
                    Locale = effectiveLocale,
                    Author = metaAuthor.Trim(),
                    FilePath = filePath,
                    IsUserOverride = isUserOverride
                };

                return new CachedLanguagePack
                {
                    Descriptor = descriptor,
                    Strings = flat,
                    LastWriteUtc = lastWrite
                };
            }
            catch (Exception ex)
            {
                // Fault-tolerant: malformed community JSON files are skipped cleanly.
                DiagnosticLog.LogWarning("LanguageCatalogService", $"Skipped malformed language pack '{filePath}'", ex);
                return null;
            }
        }

        private static string TryGetString(JsonElement obj, string propertyName)
        {
            if (obj.TryGetProperty(propertyName, out JsonElement val) && val.ValueKind == JsonValueKind.String)
            {
                return val.GetString();
            }
            return null;
        }

        private static void FlattenJson(JsonElement element, string prefix, Dictionary<string, string> output)
        {
            if (element.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty prop in element.EnumerateObject())
                {
                    string nextKey = string.IsNullOrEmpty(prefix) ? prop.Name : $"{prefix}.{prop.Name}";
                    FlattenJson(prop.Value, nextKey, output);
                }
            }
            else if (element.ValueKind == JsonValueKind.String)
            {
                output[prefix] = element.GetString() ?? string.Empty;
            }
        }
    }
}
