// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using BorderlessGaming.Logic.Localization;
using BorderlessGaming.Logic.Serialization;
using Xunit;

namespace BorderlessGaming.Tests
{
    public class LocalizationParityTests : IDisposable
    {
        private static readonly string[] RequiredBuiltInLanguages =
        {
            "en", "pl", "de", "es", "fr", "it", "ja", "ko", "ru", "sl", "zh-cn", "zh-tw"
        };

        private static readonly Regex PlaceholderPattern = new Regex(@"\{[A-Za-z0-9_]+\}", RegexOptions.Compiled);

        private readonly string _tempRoot;

        public LocalizationParityTests()
        {
            _tempRoot = Path.Combine(Path.GetTempPath(), "BG_LangTests_" + Guid.NewGuid().ToString("N"));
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

        private static string ResolveLanguagesDirectory()
        {
            string dir = LanguageCatalogService.ResolveDefaultBuiltInLanguagesDirectory();
            if (!Directory.Exists(dir))
            {
                throw new DirectoryNotFoundException($"Could not locate unified Languages directory: {dir}");
            }
            return dir;
        }

        private static Dictionary<string, string> FlattenJsonWithoutMeta(string jsonPath)
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            using var doc = JsonDocument.Parse(File.ReadAllText(jsonPath, Encoding.UTF8));
            foreach (JsonProperty prop in doc.RootElement.EnumerateObject())
            {
                if (string.Equals(prop.Name, "_meta", StringComparison.Ordinal))
                {
                    continue;
                }
                WalkElement(prop.Value, prop.Name, dict);
            }
            return dict;
        }

        private static void WalkElement(JsonElement el, string prefix, Dictionary<string, string> dict)
        {
            if (el.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty prop in el.EnumerateObject())
                {
                    WalkElement(prop.Value, $"{prefix}.{prop.Name}", dict);
                }
            }
            else if (el.ValueKind == JsonValueKind.String)
            {
                dict[prefix] = el.GetString() ?? string.Empty;
            }
            else
            {
                throw new InvalidOperationException($"Unexpected JSON value kind {el.ValueKind} at key '{prefix}'");
            }
        }

        private static List<string> ExtractPlaceholders(string text)
        {
            return PlaceholderPattern.Matches(text ?? string.Empty)
                .Select(m => m.Value)
                .OrderBy(v => v, StringComparer.Ordinal)
                .ToList();
        }

        [Fact]
        public void AllBuiltInLanguages_HaveCompleteMetadataAnd100PercentKeyAndPlaceholderParity()
        {
            string langDir = ResolveLanguagesDirectory();
            Assert.True(File.Exists(Path.Combine(langDir, "readme-how-to-translate.md")));

            var catalog = new LanguageCatalogService(langDir, userLanguagesDir: string.Empty);
            IReadOnlyList<LanguageDescriptor> discovered = catalog.DiscoverLanguages();
            HashSet<string> codes = discovered.Select(d => d.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (string required in RequiredBuiltInLanguages)
            {
                Assert.Contains(required, codes);
            }

            string enPath = Path.Combine(langDir, "en.json");
            Dictionary<string, string> enStrings = FlattenJsonWithoutMeta(enPath);
            Assert.True(enStrings.Count >= 100, $"Expected full localization dictionary, found {enStrings.Count}");

            foreach (string jsonFile in Directory.GetFiles(langDir, "*.json", SearchOption.TopDirectoryOnly))
            {
                string fileName = Path.GetFileName(jsonFile);
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(jsonFile, Encoding.UTF8));

                Assert.True(doc.RootElement.TryGetProperty("_meta", out JsonElement meta), $"{fileName} missing _meta");
                Assert.False(string.IsNullOrWhiteSpace(meta.GetProperty("code").GetString()), $"{fileName} missing _meta.code");
                Assert.False(string.IsNullOrWhiteSpace(meta.GetProperty("name").GetString()), $"{fileName} missing _meta.name");
                Assert.False(string.IsNullOrWhiteSpace(meta.GetProperty("locale").GetString()), $"{fileName} missing _meta.locale");

                Dictionary<string, string> candidate = FlattenJsonWithoutMeta(jsonFile);
                var missingKeys = enStrings.Keys.Except(candidate.Keys, StringComparer.Ordinal).ToList();
                var extraKeys = candidate.Keys.Except(enStrings.Keys, StringComparer.Ordinal).ToList();

                Assert.True(missingKeys.Count == 0, $"{fileName} is missing keys: {string.Join(", ", missingKeys)}");
                Assert.True(extraKeys.Count == 0, $"{fileName} has unexpected extra keys: {string.Join(", ", extraKeys)}");

                foreach (var kvp in candidate)
                {
                    Assert.False(string.IsNullOrWhiteSpace(kvp.Value), $"{fileName} has empty value for '{kvp.Key}'");
                    Assert.Equal(ExtractPlaceholders(enStrings[kvp.Key]), ExtractPlaceholders(kvp.Value));
                }
            }
        }

        [Fact]
        public void LanguageCatalogService_SupportsDropInFanTranslations_UserOverrides_AndBrokenJsonSafety()
        {
            string builtInDir = Path.Combine(_tempRoot, "BuiltIn");
            string userDir = Path.Combine(_tempRoot, "User");
            Directory.CreateDirectory(builtInDir);
            Directory.CreateDirectory(userDir);

            File.WriteAllText(Path.Combine(builtInDir, "en.json"), @"{
              ""_meta"": { ""code"": ""en"", ""name"": ""English"", ""locale"": ""en-US"" },
              ""window"": { ""close"": ""Close"", ""minimize"": ""Minimize"" },
              ""native"": { ""trayExit"": ""Exit"" }
            }");
            File.WriteAllText(Path.Combine(builtInDir, "pl.json"), @"{
              ""_meta"": { ""code"": ""pl"", ""name"": ""Polski"", ""locale"": ""pl-PL"" },
              ""window"": { ""close"": ""Zamknij"", ""minimize"": ""Minimalizuj"" }
            }");

            // 1. Minimal fan translation without _meta and missing keys falls back to en
            File.WriteAllText(Path.Combine(builtInDir, "pt-br.json"), @"{
              ""window"": { ""close"": ""Fechar"" }
            }");

            // 2. Broken JSON is ignored safely without throwing
            File.WriteAllText(Path.Combine(userDir, "broken.json"), @"{ invalid json /// comment");

            // 3. User override replaces built-in pl cleanly
            File.WriteAllText(Path.Combine(userDir, "pl.json"), @"{
              ""_meta"": { ""code"": ""pl"", ""name"": ""Polski (Fan Fix)"", ""locale"": ""pl-PL"", ""author"": ""Fan"" },
              ""window"": { ""close"": ""Zamknij Teraz"" }
            }");

            var catalog = new LanguageCatalogService(builtInDir, userDir);
            IReadOnlyList<LanguageDescriptor> list = catalog.DiscoverLanguages();

            Assert.Equal(3, list.Count);
            LanguageDescriptor plDesc = list.First(l => l.Code == "pl");
            Assert.True(plDesc.IsUserOverride);
            Assert.Equal("Polski (Fan Fix)", plDesc.Name);

            LanguageDescriptor ptDesc = list.First(l => l.Code == "pt-br");
            Assert.Equal("PT-BR", ptDesc.Name);

            Dictionary<string, string> ptMerged = catalog.GetMergedTranslations("pt-br");
            Assert.Equal("Fechar", ptMerged["window.close"]);
            Assert.Equal("Minimize", ptMerged["window.minimize"]); // English fallback
            Assert.Equal("Exit", catalog.GetString("pt-br", "native.trayExit"));

            Dictionary<string, string> plMerged = catalog.GetMergedTranslations("pl");
            Assert.Equal("Zamknij Teraz", plMerged["window.close"]);
            Assert.Equal("Minimalizuj", plMerged["window.minimize"]); // English fallback when partial user override omits key

            Assert.Equal("pt-br", ModernSettingsStore.NormalizeLanguage("  PT-BR "));
            Assert.Equal("en", ModernSettingsStore.NormalizeLanguage("../evil"));
        }

        [Theory]
        [InlineData("zh-TW", "zh-tw")]
        [InlineData("zh-HK", "zh-tw")]
        [InlineData("zh-MO", "zh-tw")]
        [InlineData("zh-Hant", "zh-tw")]
        [InlineData("zh-Hant-TW", "zh-tw")]
        [InlineData("zh-CN", "zh-cn")]
        [InlineData("zh-SG", "zh-cn")]
        [InlineData("zh-Hans", "zh-cn")]
        [InlineData("zh", "zh-cn")]
        [InlineData("pl-PL", "pl")]
        [InlineData("en-US", "en")]
        [InlineData("de-DE", "de")]
        [InlineData("ja-JP", "ja")]
        [InlineData("sv-SE", "sv")]
        public void LanguageCatalogService_MapCultureToLanguageCode_HandlesChineseVariantsAndFallbacks(
            string cultureName,
            string expectedLanguage)
        {
            var culture = CultureInfo.GetCultureInfo(cultureName);
            Assert.Equal(expectedLanguage, LanguageCatalogService.MapCultureToLanguageCode(culture));
            Assert.Equal(expectedLanguage, LanguageCatalogService.DetectSystemLanguageCode(culture));
        }

        private static string ResolveRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int depth = 0; depth < 8 && dir != null; depth++)
            {
                if (File.Exists(Path.Combine(dir.FullName, "BorderlessGaming.sln")))
                {
                    return dir.FullName;
                }
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException($"Could not locate repository root starting from {AppContext.BaseDirectory}");
        }

        [Fact]
        public void LanguageCatalogService_ResolveEffectiveLanguage_AutoDetectsBlankConfig()
        {
            string langDir = ResolveLanguagesDirectory();
            var catalog = new LanguageCatalogService(langDir, userLanguagesDir: string.Empty);
            catalog.DiscoverLanguages();

            Assert.Equal("zh-tw", catalog.ResolveEffectiveLanguage(string.Empty, CultureInfo.GetCultureInfo("zh-TW")));
            Assert.Equal("zh-cn", catalog.ResolveEffectiveLanguage(string.Empty, CultureInfo.GetCultureInfo("zh-CN")));
            Assert.Equal("pl", catalog.ResolveEffectiveLanguage(null, CultureInfo.GetCultureInfo("pl-PL")));
            Assert.Equal("en", catalog.ResolveEffectiveLanguage("  ", CultureInfo.GetCultureInfo("sv-SE")));
            Assert.Equal("de", catalog.ResolveEffectiveLanguage("de", CultureInfo.GetCultureInfo("pl-PL")));
        }

        [Fact]
        public void AllCodebaseLocalizationKeys_ExistInEnglishPack_AndNoDeadKeysRemain()
        {
            string repoRoot = ResolveRepoRoot();
            string langDir = Path.Combine(repoRoot, "Languages");

            Dictionary<string, string> enStrings = FlattenJsonWithoutMeta(Path.Combine(langDir, "en.json"));
            var referenced = new HashSet<string>(StringComparer.Ordinal);

            string htmlPath = Path.Combine(repoRoot, "BorderlessGaming", "UI", "index.html");
            string jsPath = Path.Combine(repoRoot, "BorderlessGaming", "UI", "app.js");
            string nativeStringsPath = Path.Combine(repoRoot, "BorderlessGaming", "Services", "NativeStrings.cs");
            string serializerPath = Path.Combine(repoRoot, "BorderlessGaming.Logic", "Serialization", "ProfileSerializationService.cs");
            string controllerPath = Path.Combine(repoRoot, "BorderlessGaming", "Services", "BorderlessController.cs");

            string html = File.ReadAllText(htmlPath, Encoding.UTF8);
            foreach (Match m in Regex.Matches(html, @"data-i18n(?:-[a-z-]+)?=""([a-zA-Z0-9_.]+)"""))
            {
                referenced.Add(m.Groups[1].Value);
            }

            string js = File.ReadAllText(jsPath, Encoding.UTF8);
            foreach (Match m in Regex.Matches(js, @"\btr\(\s*'([a-zA-Z0-9_.]+)'"))
            {
                referenced.Add(m.Groups[1].Value);
            }
            foreach (Match m in Regex.Matches(js, @"data-i18n(?:-[a-z-]+)?=""([a-zA-Z0-9_.]+)"""))
            {
                referenced.Add(m.Groups[1].Value);
            }

            // Expand dynamic template literal keys in app.js
            foreach (string actionId in new[] { "toggleBorderless", "toggleCursorClip", "toggleMuteGame", "togglePauseEngine", "cycleMonitor" })
            {
                referenced.Add($"hotkeys.actions.{actionId}");
            }
            foreach (string launcher in new[] { "Steam", "EpicGames", "GogGalaxy", "XboxGamePass" })
            {
                referenced.Add($"launchers.short{launcher}");
            }

            string nativeCs = File.ReadAllText(nativeStringsPath, Encoding.UTF8);
            foreach (Match m in Regex.Matches(nativeCs, @"""(native\.[a-zA-Z0-9_]+)"""))
            {
                referenced.Add(m.Groups[1].Value);
            }

            string serializerCs = File.ReadAllText(serializerPath, Encoding.UTF8);
            foreach (Match m in Regex.Matches(serializerCs, @"""(profileErrors\.[a-zA-Z0-9_]+)"""))
            {
                referenced.Add(m.Groups[1].Value);
            }

            string controllerCs = File.ReadAllText(controllerPath, Encoding.UTF8);
            foreach (Match m in Regex.Matches(controllerCs, @"""(profileErrors\.[a-zA-Z0-9_]+)"""))
            {
                referenced.Add(m.Groups[1].Value);
            }

            var missingFromEn = referenced.Except(enStrings.Keys, StringComparer.Ordinal).OrderBy(k => k).ToList();
            var unusedInEn = enStrings.Keys.Except(referenced, StringComparer.Ordinal).OrderBy(k => k).ToList();

            Assert.True(missingFromEn.Count == 0, $"Keys referenced in codebase missing from en.json: {string.Join(", ", missingFromEn)}");
            Assert.True(unusedInEn.Count == 0, $"Dead keys in en.json not referenced by codebase: {string.Join(", ", unusedInEn)}");
        }
    }
}
