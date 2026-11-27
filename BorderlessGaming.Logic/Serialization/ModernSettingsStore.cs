// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using BorderlessGaming.Logic.Localization;
using BorderlessGaming.Logic.System;
using BorderlessGaming.Logic.Windows;

namespace BorderlessGaming.Logic.Serialization
{
    public sealed class HotkeyBinding
    {
        public uint Modifiers { get; set; }
        public uint VirtualKey { get; set; }
        public string Display { get; set; } = string.Empty;

        [JsonIgnore]
        public bool IsBound => VirtualKey != 0;

        public HotkeyBinding Clone()
        {
            return new HotkeyBinding
            {
                Modifiers = Modifiers,
                VirtualKey = VirtualKey,
                Display = Display ?? string.Empty
            };
        }
    }

    public sealed class EnabledLaunchersSettings
    {
        public bool Steam { get; set; } = true;
        public bool EpicGames { get; set; } = true;
        public bool GogGalaxy { get; set; } = true;
        public bool XboxGamePass { get; set; } = true;

        public EnabledLaunchersSettings Clone()
        {
            return new EnabledLaunchersSettings
            {
                Steam = Steam,
                EpicGames = EpicGames,
                GogGalaxy = GogGalaxy,
                XboxGamePass = XboxGamePass
            };
        }
    }

    public sealed class ModernSettingsDocument
    {
        public const string DefaultRepositorySlug = "EmikoTabaka/BorderlessGaming-Modern";

        public string Language { get; set; } = string.Empty;

        public bool CheckForUpdatesAutomatically { get; set; } = true;

        public DateTime? LastUpdateCheckUtc { get; set; }

        public string UpdateRepositorySlug { get; set; } = DefaultRepositorySlug;

        public EnabledLaunchersSettings EnabledLaunchers { get; set; } = new EnabledLaunchersSettings();

        public Dictionary<string, HotkeyBinding> Hotkeys { get; set; } =
            new Dictionary<string, HotkeyBinding>(StringComparer.OrdinalIgnoreCase);
    }

    public sealed class ModernSettingsStore
    {
        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true
        };

        private readonly string _filePath;
        private readonly object _ioLock = new object();

        public ModernSettingsStore(string settingsFilePath = null)
        {
            _filePath = string.IsNullOrWhiteSpace(settingsFilePath)
                ? Path.Combine(AppEnvironment.DataPath, "settings.json")
                : settingsFilePath;
        }

        public string FilePath => _filePath;

        public static string NormalizeLanguage(string language)
        {
            return LanguageCatalogService.SanitizeLanguageCode(language) ?? "en";
        }

        public static ModernSettingsDocument CreateDefaultDocument(CultureInfo culture = null)
        {
            return new ModernSettingsDocument
            {
                Language = LanguageCatalogService.DetectSystemLanguageCode(culture),
                CheckForUpdatesAutomatically = true,
                LastUpdateCheckUtc = null,
                UpdateRepositorySlug = ModernSettingsDocument.DefaultRepositorySlug,
                EnabledLaunchers = new EnabledLaunchersSettings(),
                Hotkeys = GlobalHotkeyService.CreateDefaultBindings()
            };
        }

        public ModernSettingsDocument Load()
        {
            lock (_ioLock)
            {
                return LoadInternal(throwOnIoFailure: false);
            }
        }

        public ModernSettingsDocument Update(Action<ModernSettingsDocument> mutator)
        {
            if (mutator == null)
            {
                throw new ArgumentNullException(nameof(mutator));
            }

            lock (_ioLock)
            {
                ModernSettingsDocument doc = LoadInternal(throwOnIoFailure: true);
                mutator(doc);
                SaveInternal(doc);
                return doc;
            }
        }

        public void Save(ModernSettingsDocument doc)
        {
            if (doc == null)
            {
                throw new ArgumentNullException(nameof(doc));
            }

            lock (_ioLock)
            {
                SaveInternal(doc);
            }
        }

        private ModernSettingsDocument LoadInternal(bool throwOnIoFailure)
        {
            ModernSettingsDocument doc = null;
            if (File.Exists(_filePath))
            {
                string raw = null;
                try
                {
                    raw = ReadFileWithRetry(_filePath);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    DiagnosticLog.LogWarning("ModernSettingsStore", $"Failed to read '{_filePath}'", ex);
                    if (throwOnIoFailure)
                    {
                        throw;
                    }
                    return CreateDefaultDocument();
                }

                if (!string.IsNullOrWhiteSpace(raw))
                {
                    try
                    {
                        doc = JsonSerializer.Deserialize<ModernSettingsDocument>(raw, JsonOptions);
                    }
                    catch (JsonException ex)
                    {
                        DiagnosticLog.LogWarning("ModernSettingsStore", $"Malformed JSON in '{_filePath}'; backing up corrupt file", ex);
                        BackupCorruptSettingsFile();
                        doc = CreateDefaultDocument();
                        try
                        {
                            SaveInternal(doc);
                        }
                        catch (Exception saveEx)
                        {
                            DiagnosticLog.LogWarning("ModernSettingsStore", $"Could not write recovered defaults to '{_filePath}'", saveEx);
                        }
                        return doc;
                    }
                }
            }

            if (doc == null)
            {
                return CreateDefaultDocument();
            }

            NormalizeDocument(doc);
            return doc;
        }

        private void SaveInternal(ModernSettingsDocument doc)
        {
            NormalizeDocument(doc);

            string dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string json = JsonSerializer.Serialize(doc, JsonOptions);
            string tempPath = _filePath + ".tmp." + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllText(tempPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                MoveFileWithRetry(tempPath, _filePath);
            }
            finally
            {
                try
                {
                    if (File.Exists(tempPath))
                    {
                        File.Delete(tempPath);
                    }
                }
                catch (Exception ex)
                {
                    DiagnosticLog.LogWarning("ModernSettingsStore", $"Failed to clean up temp file '{tempPath}'", ex);
                }
            }
        }

        private void BackupCorruptSettingsFile()
        {
            try
            {
                if (File.Exists(_filePath))
                {
                    File.Copy(_filePath, _filePath + ".corrupt.bak", overwrite: true);
                }
            }
            catch (Exception ex)
            {
                DiagnosticLog.LogWarning("ModernSettingsStore", $"Failed to back up corrupt settings '{_filePath}'", ex);
            }
        }

        private static string ReadFileWithRetry(string path)
        {
            const int maxAttempts = 4;
            for (int attempt = 1; attempt <= maxAttempts; attempt++)
            {
                try
                {
                    using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (var reader = new StreamReader(fs, Encoding.UTF8))
                    {
                        return reader.ReadToEnd();
                    }
                }
                catch (Exception ex) when ((ex is IOException || ex is UnauthorizedAccessException) && attempt < maxAttempts)
                {
                    Thread.Sleep(25 * attempt);
                }
            }

            // Final attempt surfaces the exception
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var reader = new StreamReader(fs, Encoding.UTF8))
            {
                return reader.ReadToEnd();
            }
        }

        private static void MoveFileWithRetry(string sourcePath, string destPath)
        {
            const int maxAttempts = 4;
            for (int attempt = 1; attempt <= maxAttempts; attempt++)
            {
                try
                {
                    File.Move(sourcePath, destPath, overwrite: true);
                    return;
                }
                catch (Exception ex) when ((ex is IOException || ex is UnauthorizedAccessException) && attempt < maxAttempts)
                {
                    Thread.Sleep(25 * attempt);
                }
            }

            File.Move(sourcePath, destPath, overwrite: true);
        }

        private static void NormalizeDocument(ModernSettingsDocument doc)
        {
            doc.Language = string.IsNullOrWhiteSpace(doc.Language)
                ? LanguageCatalogService.DetectSystemLanguageCode()
                : NormalizeLanguage(doc.Language);
            doc.UpdateRepositorySlug = string.IsNullOrWhiteSpace(doc.UpdateRepositorySlug)
                ? ModernSettingsDocument.DefaultRepositorySlug
                : doc.UpdateRepositorySlug.Trim();
            doc.EnabledLaunchers = doc.EnabledLaunchers?.Clone() ?? new EnabledLaunchersSettings();

            var normalizedHotkeys = GlobalHotkeyService.CreateDefaultBindings();
            if (doc.Hotkeys != null)
            {
                foreach (var kvp in doc.Hotkeys)
                {
                    if (string.IsNullOrWhiteSpace(kvp.Key) || kvp.Value == null)
                    {
                        continue;
                    }

                    if (!normalizedHotkeys.ContainsKey(kvp.Key))
                    {
                        continue;
                    }

                    var binding = kvp.Value.Clone();
                    if (binding.VirtualKey != 0 && string.IsNullOrWhiteSpace(binding.Display))
                    {
                        binding.Display = GlobalHotkeyService.FormatHotkeyDisplay(binding.Modifiers, binding.VirtualKey);
                    }
                    else if (binding.VirtualKey == 0)
                    {
                        binding.Modifiers = 0;
                        binding.Display = string.Empty;
                    }
                    normalizedHotkeys[kvp.Key] = binding;
                }
            }

            doc.Hotkeys = normalizedHotkeys;
        }
    }
}
