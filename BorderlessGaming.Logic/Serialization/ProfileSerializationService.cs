// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using BorderlessGaming.Logic.Localization;
using BorderlessGaming.Logic.Models;
using BorderlessGaming.Logic.Windows;

namespace BorderlessGaming.Logic.Serialization
{
    public sealed class ProfileSerializationService : IProfileSerializationService
    {
        public const int CurrentSchemaVersion = 1;
        public const long MaxImportFileBytes = 10L * 1024 * 1024;

        private readonly LanguageCatalogService _languageCatalog;
        private readonly Func<string> _languageProvider;

        public ProfileSerializationService()
            : this(null, null)
        {
        }

        public ProfileSerializationService(
            LanguageCatalogService languageCatalog,
            Func<string> languageProvider = null)
        {
            _languageCatalog = languageCatalog;
            _languageProvider = languageProvider;
        }

        private string Msg(string key, string enFallback, params (string Name, object Value)[] vars)
        {
            string text;
            if (_languageCatalog != null)
            {
                string lang = _languageProvider?.Invoke();
                text = _languageCatalog.GetString(lang, key, enFallback);
            }
            else
            {
                text = enFallback;
            }

            if (vars != null)
            {
                foreach (var (name, value) in vars)
                {
                    text = text.Replace("{" + name + "}", value?.ToString() ?? string.Empty);
                }
            }

            return text;
        }

        private static readonly HashSet<string> ValidSizeModes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "FullScreen",
            "FullScreenNoMax",
            "NoChange",
            "Custom"
        };

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };

        public string ExportSingleProfile(Favorite favorite)
        {
            if (favorite == null)
            {
                throw new ArgumentNullException(nameof(favorite));
            }
            return ExportProfileBundle(new[] { favorite });
        }

        public string ExportProfileBundle(IEnumerable<Favorite> favorites)
        {
            var doc = new ProfileBundleDocument
            {
                SchemaVersion = CurrentSchemaVersion,
                ExportedAtUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                Profiles = (favorites ?? Enumerable.Empty<Favorite>())
                    .Where(f => f != null)
                    .Select(ToSerializedProfile)
                    .ToList()
            };

            return JsonSerializer.Serialize(doc, JsonOptions);
        }

        public void ExportSingleProfileToFile(Favorite favorite, string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                throw new ArgumentException(
                    Msg("profileErrors.filePathRequired", "A file path is required."),
                    nameof(filePath));
            }
            WriteFileAtomically(filePath, ExportSingleProfile(favorite));
        }

        public void ExportProfileBundleToFile(IEnumerable<Favorite> favorites, string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                throw new ArgumentException(
                    Msg("profileErrors.filePathRequired", "A file path is required."),
                    nameof(filePath));
            }
            WriteFileAtomically(filePath, ExportProfileBundle(favorites));
        }

        private static void WriteFileAtomically(string filePath, string content)
        {
            string dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string tempPath = filePath + ".tmp." + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllText(tempPath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                File.Move(tempPath, filePath, overwrite: true);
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
                    DiagnosticLog.LogWarning("ProfileSerializationService", $"Failed deleting temp export file '{tempPath}'", ex);
                }
            }
        }

        public ProfileImportResult ImportFromFile(string filePath)
        {
            var result = new ProfileImportResult();
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            {
                result.Errors.Add(Msg(
                    "profileErrors.fileNotFound",
                    "File not found: {path}",
                    ("path", filePath ?? string.Empty)));
                return result;
            }

            try
            {
                var fileInfo = new FileInfo(filePath);
                if (fileInfo.Length > MaxImportFileBytes)
                {
                    result.Errors.Add(Msg(
                        "profileErrors.fileReadFailed",
                        "Failed to read profile file: {error}",
                        ("error", $"File size ({fileInfo.Length} bytes) exceeds the {MaxImportFileBytes / (1024 * 1024)} MB limit.")));
                    return result;
                }

                string json = File.ReadAllText(filePath, Encoding.UTF8);
                return ImportFromJson(json);
            }
            catch (Exception ex)
            {
                result.Errors.Add(Msg(
                    "profileErrors.fileReadFailed",
                    "Failed to read profile file: {error}",
                    ("error", ex.Message)));
                return result;
            }
        }

        public ProfileImportResult ImportFromJson(string json)
        {
            var result = new ProfileImportResult();
            if (string.IsNullOrWhiteSpace(json))
            {
                result.Errors.Add(Msg("profileErrors.emptyJson", "JSON content is empty."));
                return result;
            }

            if (json.Length > MaxImportFileBytes ||
                (json.Length > MaxImportFileBytes / 3 && Encoding.UTF8.GetByteCount(json) > MaxImportFileBytes))
            {
                result.Errors.Add(Msg(
                    "profileErrors.fileReadFailed",
                    "Failed to read profile file: {error}",
                    ("error", $"Profile JSON exceeds the {MaxImportFileBytes / (1024 * 1024)} MB limit.")));
                return result;
            }

            ProfileBundleDocument doc;
            try
            {
                doc = JsonSerializer.Deserialize<ProfileBundleDocument>(json, JsonOptions);
            }
            catch (JsonException ex)
            {
                result.Errors.Add(Msg(
                    "profileErrors.invalidJson",
                    "Invalid JSON format: {error}",
                    ("error", ex.Message)));
                return result;
            }
            catch (Exception ex)
            {
                result.Errors.Add(Msg(
                    "profileErrors.parseFailed",
                    "Failed to parse JSON content: {error}",
                    ("error", ex.Message)));
                return result;
            }

            if (doc == null)
            {
                result.Errors.Add(Msg("profileErrors.emptyDocument", "The loaded JSON document is empty."));
                return result;
            }

            result.SchemaVersion = doc.SchemaVersion;
            if (doc.SchemaVersion != CurrentSchemaVersion)
            {
                result.Errors.Add(Msg(
                    "profileErrors.unsupportedSchema",
                    "Unsupported 'schemaVersion': {actual}. Expected version {expected}.",
                    ("actual", doc.SchemaVersion),
                    ("expected", CurrentSchemaVersion)));
                return result;
            }

            if (doc.Profiles == null || doc.Profiles.Count == 0)
            {
                result.Errors.Add(Msg("profileErrors.noProfiles", "The JSON file does not contain any profiles."));
                return result;
            }

            for (int i = 0; i < doc.Profiles.Count; i++)
            {
                SerializedGameProfile item = doc.Profiles[i];
                if (item == null)
                {
                    result.Errors.Add(Msg(
                        "profileErrors.emptyProfileEntry",
                        "Profile entry at position {index} is empty.",
                        ("index", i)));
                    continue;
                }

                string title = item.Title?.Trim();
                string execName = item.ExecutableName?.Trim();
                string searchText = item.SearchText?.Trim();

                if (string.IsNullOrWhiteSpace(title) &&
                    string.IsNullOrWhiteSpace(execName) &&
                    string.IsNullOrWhiteSpace(searchText))
                {
                    result.Errors.Add(Msg(
                        "profileErrors.missingIdentifier",
                        "Profile at position {index} must specify 'title', 'executableName', or 'searchText'.",
                        ("index", i)));
                    continue;
                }

                string sizeMode = string.IsNullOrWhiteSpace(item.SizePositionMode) ? "FullScreen" : item.SizePositionMode.Trim();
                if (!ValidSizeModes.Contains(sizeMode))
                {
                    result.Errors.Add(Msg(
                        "profileErrors.invalidSizeMode",
                        "Profile '{name}' has invalid 'sizePositionMode': '{mode}'.",
                        ("name", title ?? execName ?? string.Empty),
                        ("mode", item.SizePositionMode ?? string.Empty)));
                    continue;
                }

                int originalDelay = item.BorderlessDelaySeconds;
                if (originalDelay < 0 || originalDelay > 120)
                {
                    int clampedDelay = Math.Max(0, Math.Min(120, originalDelay));
                    result.Warnings.Add(Msg(
                        "profileErrors.delayClamped",
                        "Profile '{name}': 'borderlessDelaySeconds' ({original}) was clamped to {clamped}.",
                        ("name", title ?? execName ?? string.Empty),
                        ("original", originalDelay),
                        ("clamped", clampedDelay)));
                    item.BorderlessDelaySeconds = clampedDelay;
                }

                if (!TryFromSerializedProfile(item, sizeMode, result.Warnings, out Favorite fav, out string validationError))
                {
                    result.Errors.Add(validationError);
                    continue;
                }
                result.Profiles.Add(fav);
            }

            result.Success = result.Errors.Count == 0 && result.Profiles.Count > 0;
            return result;
        }

        public ProfileMergeResult MergeImportedProfiles(
            IList<Favorite> existingProfiles,
            IEnumerable<Favorite> importedProfiles,
            ProfileConflictResolution resolution = ProfileConflictResolution.Overwrite)
        {
            var mergeResult = new ProfileMergeResult();
            if (existingProfiles == null || importedProfiles == null)
            {
                return mergeResult;
            }

            foreach (var importedFav in importedProfiles)
            {
                if (importedFav == null)
                {
                    continue;
                }

                var existing = existingProfiles.FirstOrDefault(f =>
                    f != null &&
                    ((importedFav.SteamAppId > 0 && f.SteamAppId == importedFav.SteamAppId) ||
                     (string.Equals(f.SearchText, importedFav.SearchText, StringComparison.OrdinalIgnoreCase) &&
                      f.Type == importedFav.Type)));

                if (existing == null)
                {
                    if (string.IsNullOrWhiteSpace(importedFav.Id) ||
                        existingProfiles.Any(f => f != null && string.Equals(f.Id, importedFav.Id, StringComparison.OrdinalIgnoreCase)))
                    {
                        importedFav.Id = Guid.NewGuid().ToString("N");
                    }
                    existingProfiles.Add(importedFav);
                    mergeResult.AddedCount++;
                    continue;
                }

                string conflictName = !string.IsNullOrWhiteSpace(importedFav.DisplayName)
                    ? importedFav.DisplayName
                    : importedFav.SearchText;
                mergeResult.Conflicts.Add(conflictName);

                switch (resolution)
                {
                    case ProfileConflictResolution.Skip:
                        mergeResult.SkippedCount++;
                        break;

                    case ProfileConflictResolution.KeepBoth:
                    {
                        string baseDisplay = !string.IsNullOrWhiteSpace(importedFav.DisplayName)
                            ? importedFav.DisplayName
                            : importedFav.SearchText;
                        string candidateDisplay = baseDisplay + " (Imported)";
                        int suffix = 2;
                        while (existingProfiles.Any(f => f != null && string.Equals(f.DisplayName, candidateDisplay, StringComparison.OrdinalIgnoreCase)))
                        {
                            candidateDisplay = $"{baseDisplay} (Imported {suffix++})";
                        }
                        importedFav.DisplayName = candidateDisplay;
                        importedFav.Id = Guid.NewGuid().ToString("N");
                        existingProfiles.Add(importedFav);
                        mergeResult.KeptBothCount++;
                        break;
                    }

                    default:
                        CopyProfileSettings(existing, importedFav);
                        mergeResult.OverwrittenCount++;
                        break;
                }
            }

            return mergeResult;
        }

        public static void CopyProfileSettings(Favorite target, Favorite source)
        {
            if (target == null || source == null)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(target.Id))
            {
                target.Id = Guid.NewGuid().ToString("N");
            }
            if (!string.IsNullOrWhiteSpace(source.SearchText))
            {
                target.Type = source.Type;
                target.SearchText = source.SearchText;
            }
            target.DisplayName = source.DisplayName;
            target.SteamAppId = source.SteamAppId > 0 ? source.SteamAppId : target.SteamAppId;
            if (!string.IsNullOrWhiteSpace(source.ExecutablePath))
            {
                target.ExecutablePath = source.ExecutablePath;
            }
            target.IsEnabled = source.IsEnabled;
            target.BorderlessMode = source.BorderlessMode;
            target.Size = source.Size;
            target.ShouldMaximize = source.ShouldMaximize;
            target.FavScreen = source.FavScreen;
            target.PositionX = source.PositionX;
            target.PositionY = source.PositionY;
            target.PositionW = source.PositionW;
            target.PositionH = source.PositionH;
            target.OffsetL = source.OffsetL;
            target.OffsetT = source.OffsetT;
            target.OffsetR = source.OffsetR;
            target.OffsetB = source.OffsetB;
            target.RemoveMenus = source.RemoveMenus;
            target.TopMost = source.TopMost;
            target.HideWindowsTaskbar = source.HideWindowsTaskbar;
            target.HideMouseCursor = source.HideMouseCursor;
            target.ClipCursor = source.ClipCursor;
            target.MuteInBackground = source.MuteInBackground;
            target.PreventDisplaySleep = source.PreventDisplaySleep;
            target.ProcessPriority = ProcessPriorityService.NormalizePriority(source.ProcessPriority);
            target.DelaySeconds = source.DelaySeconds;
            target.DelayBorderless = source.DelayBorderless;
        }

        private static SerializedGameProfile ToSerializedProfile(Favorite fav)
        {
            string sizeMode;
            if (fav.Size == FavoriteSize.NoChange)
            {
                sizeMode = "NoChange";
            }
            else if (fav.Size == FavoriteSize.SpecificSize)
            {
                sizeMode = "Custom";
            }
            else
            {
                sizeMode = fav.ShouldMaximize ? "FullScreen" : "FullScreenNoMax";
            }

            string targetMonitor = string.Empty;
            bool useCurrentMonitor = true;
            if (fav.FavScreen != null && fav.FavScreen.Width > 0 && fav.FavScreen.Height > 0)
            {
                useCurrentMonitor = false;
                targetMonitor = $"{fav.FavScreen.X},{fav.FavScreen.Y},{fav.FavScreen.Width},{fav.FavScreen.Height}";
            }

            string executableName = string.Empty;
            if (!string.IsNullOrWhiteSpace(fav.ExecutablePath))
            {
                executableName = Path.GetFileName(fav.ExecutablePath);
            }
            else if (fav.Type == FavoriteType.Process && !string.IsNullOrWhiteSpace(fav.SearchText))
            {
                executableName = fav.SearchText.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                    ? fav.SearchText
                    : fav.SearchText + ".exe";
            }

            int delaySeconds = fav.DelaySeconds > 0
                ? Math.Min(120, fav.DelaySeconds)
                : (fav.DelayBorderless ? 10 : 0);

            var profile = new SerializedGameProfile
            {
                Title = !string.IsNullOrWhiteSpace(fav.DisplayName) ? fav.DisplayName : fav.SearchText,
                SteamAppId = fav.SteamAppId > 0 ? (int?)fav.SteamAppId : null,
                ExecutableName = executableName,
                ExecutablePath = fav.ExecutablePath ?? string.Empty,
                Enabled = fav.IsEnabled,
                EnableBorderless = fav.BorderlessMode,
                SizePositionMode = sizeMode,
                UseCurrentMonitor = useCurrentMonitor,
                TargetMonitor = targetMonitor,
                AdvancedOptions = new SerializedAdvancedOptions
                {
                    RemoveMenus = fav.RemoveMenus,
                    HideTaskbar = fav.HideWindowsTaskbar,
                    ClipCursor = fav.ClipCursor,
                    AlwaysOnTop = fav.TopMost,
                    HideMouseCursor = fav.HideMouseCursor,
                    MuteInBackground = fav.MuteInBackground,
                    PreventDisplaySleep = fav.PreventDisplaySleep,
                    ProcessPriority = ProcessPriorityService.NormalizePriority(fav.ProcessPriority)
                },
                BorderlessDelaySeconds = delaySeconds
            };

            if (fav.Type != FavoriteType.Process)
            {
                profile.MatchType = fav.Type.ToString();
                profile.SearchText = fav.SearchText;
            }

            if (fav.Size == FavoriteSize.SpecificSize || fav.PositionW > 0 || fav.PositionH > 0)
            {
                profile.CustomBounds = new SerializedRect
                {
                    X = fav.PositionX,
                    Y = fav.PositionY,
                    Width = fav.PositionW,
                    Height = fav.PositionH
                };
            }

            if (fav.OffsetL != 0 || fav.OffsetT != 0 || fav.OffsetR != 0 || fav.OffsetB != 0)
            {
                profile.Offsets = new SerializedOffsets
                {
                    Left = fav.OffsetL,
                    Top = fav.OffsetT,
                    Right = fav.OffsetR,
                    Bottom = fav.OffsetB
                };
            }

            return profile;
        }

        private bool TryFromSerializedProfile(
            SerializedGameProfile item,
            string sizeMode,
            List<string> warnings,
            out Favorite favorite,
            out string error)
        {
            favorite = null;
            error = null;
            string profileLabel = item.Title?.Trim() ?? item.ExecutableName?.Trim() ?? item.SearchText?.Trim() ?? string.Empty;

            FavoriteType matchType = FavoriteType.Process;
            if (!string.IsNullOrWhiteSpace(item.MatchType))
            {
                string trimmedType = item.MatchType.Trim();
                if (int.TryParse(trimmedType, out _) ||
                    !Enum.TryParse(trimmedType, true, out FavoriteType parsedType) ||
                    !Enum.IsDefined(typeof(FavoriteType), parsedType))
                {
                    error = $"Profile '{profileLabel}' has invalid 'matchType': '{item.MatchType}'.";
                    return false;
                }
                matchType = parsedType;
            }

            string searchText;
            if (matchType == FavoriteType.Process)
            {
                string rawBinary = !string.IsNullOrWhiteSpace(item.ExecutableName)
                    ? item.ExecutableName.Trim()
                    : (!string.IsNullOrWhiteSpace(item.ExecutablePath)
                        ? Path.GetFileName(item.ExecutablePath.Trim())
                        : (item.SearchText?.Trim() ?? item.Title?.Trim() ?? string.Empty));

                searchText = StripExeSuffixOnly(rawBinary);
                if (string.IsNullOrWhiteSpace(searchText))
                {
                    searchText = rawBinary;
                }
            }
            else
            {
                searchText = !string.IsNullOrWhiteSpace(item.SearchText)
                    ? item.SearchText.Trim()
                    : (item.Title?.Trim() ?? string.Empty);
            }

            if (string.IsNullOrWhiteSpace(searchText))
            {
                error = $"Profile '{profileLabel}' resolved to an empty match target.";
                return false;
            }

            if (matchType == FavoriteType.Regex)
            {
                try
                {
                    _ = new Regex(searchText, RegexOptions.None, TimeSpan.FromMilliseconds(100));
                }
                catch (ArgumentException ex)
                {
                    error = $"Profile '{profileLabel}' has invalid regular expression '{searchText}': {ex.Message}";
                    return false;
                }
            }

            FavoriteSize size = FavoriteSize.FullScreen;
            bool shouldMaximize = true;
            if (string.Equals(sizeMode, "NoChange", StringComparison.OrdinalIgnoreCase))
            {
                size = FavoriteSize.NoChange;
                shouldMaximize = false;
            }
            else if (string.Equals(sizeMode, "Custom", StringComparison.OrdinalIgnoreCase))
            {
                size = FavoriteSize.SpecificSize;
                shouldMaximize = false;
                if (item.CustomBounds == null || item.CustomBounds.Width <= 0 || item.CustomBounds.Height <= 0)
                {
                    error = $"Profile '{profileLabel}' uses 'Custom' sizePositionMode and requires positive 'customBounds' width and height.";
                    return false;
                }
            }
            else if (string.Equals(sizeMode, "FullScreenNoMax", StringComparison.OrdinalIgnoreCase))
            {
                size = FavoriteSize.FullScreen;
                shouldMaximize = false;
            }

            if (item.CustomBounds != null && (item.CustomBounds.Width < 0 || item.CustomBounds.Height < 0))
            {
                error = $"Profile '{profileLabel}' has negative 'customBounds' dimensions.";
                return false;
            }

            PRectangle favScreen = null;
            if (!item.UseCurrentMonitor && !string.IsNullOrWhiteSpace(item.TargetMonitor))
            {
                string[] parts = item.TargetMonitor.Split(',');
                if (parts.Length == 4 &&
                    int.TryParse(parts[0], out int mx) &&
                    int.TryParse(parts[1], out int my) &&
                    int.TryParse(parts[2], out int mw) &&
                    int.TryParse(parts[3], out int mh) &&
                    mw > 0 && mh > 0)
                {
                    favScreen = new PRectangle { X = mx, Y = my, Width = mw, Height = mh };
                }
                else
                {
                    warnings.Add(Msg(
                        "profileErrors.invalidTargetMonitor",
                        "Profile '{name}': ignored invalid 'targetMonitor': '{monitor}'.",
                        ("name", item.Title ?? string.Empty),
                        ("monitor", item.TargetMonitor ?? string.Empty)));
                }
            }

            var adv = item.AdvancedOptions ?? new SerializedAdvancedOptions();
            string rawPriority = !string.IsNullOrWhiteSpace(item.ProcessPriority)
                ? item.ProcessPriority
                : adv.ProcessPriority;
            if (ProcessPriorityService.IsRealtimeRequested(rawPriority))
            {
                warnings.Add(Msg(
                    "profileErrors.realtimeBlocked",
                    "Profile '{name}': 'Realtime' priority is disabled for system stability — set to 'Normal'.",
                    ("name", item.Title ?? searchText ?? string.Empty)));
            }

            string normalizedPriority = ProcessPriorityService.NormalizePriority(rawPriority);
            bool preventDisplaySleep = item.PreventDisplaySleep ?? adv.PreventDisplaySleep;

            var fav = new Favorite
            {
                Type = matchType,
                SearchText = searchText,
                DisplayName = !string.IsNullOrWhiteSpace(item.Title) ? item.Title.Trim() : searchText,
                SteamAppId = item.SteamAppId ?? 0,
                ExecutablePath = item.ExecutablePath ?? string.Empty,
                IsEnabled = item.Enabled,
                BorderlessMode = item.EnableBorderless,
                Size = size,
                ShouldMaximize = shouldMaximize,
                FavScreen = favScreen,
                RemoveMenus = adv.RemoveMenus,
                HideWindowsTaskbar = adv.HideTaskbar,
                ClipCursor = adv.ClipCursor,
                TopMost = adv.AlwaysOnTop,
                HideMouseCursor = adv.HideMouseCursor,
                MuteInBackground = adv.MuteInBackground,
                PreventDisplaySleep = preventDisplaySleep,
                ProcessPriority = normalizedPriority,
                DelaySeconds = item.BorderlessDelaySeconds,
                DelayBorderless = item.BorderlessDelaySeconds > 0
            };

            if (item.CustomBounds != null)
            {
                fav.PositionX = item.CustomBounds.X;
                fav.PositionY = item.CustomBounds.Y;
                fav.PositionW = item.CustomBounds.Width;
                fav.PositionH = item.CustomBounds.Height;
            }

            if (item.Offsets != null)
            {
                fav.OffsetL = item.Offsets.Left;
                fav.OffsetT = item.Offsets.Top;
                fav.OffsetR = item.Offsets.Right;
                fav.OffsetB = item.Offsets.Bottom;
            }

            favorite = fav;
            return true;
        }

        private static string StripExeSuffixOnly(string rawBinary)
        {
            if (string.IsNullOrWhiteSpace(rawBinary))
            {
                return string.Empty;
            }

            string trimmed = rawBinary.Trim();
            string fileName = Path.GetFileName(trimmed);
            if (string.IsNullOrWhiteSpace(fileName))
            {
                fileName = trimmed;
            }

            if (fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && fileName.Length > 4)
            {
                return fileName.Substring(0, fileName.Length - 4);
            }

            return fileName;
        }
    }
}
