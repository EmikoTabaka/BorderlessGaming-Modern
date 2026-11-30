// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;
using BorderlessGaming.Logic.Serialization;
using BorderlessGaming.Logic.Steam;

namespace BorderlessGaming.Logic.Launchers
{
    public sealed class XboxGamePassScannerService : IGameLauncherScanner
    {
        private readonly IReadOnlyList<string> _driveRootsOverride;

        public XboxGamePassScannerService(IEnumerable<string> driveRootsOverride = null)
        {
            _driveRootsOverride = driveRootsOverride?.Where(r => !string.IsNullOrWhiteSpace(r)).ToList();
        }

        public GameLauncher Launcher => GameLauncher.XboxGamePass;

        public Task<IReadOnlyList<DiscoveredGame>> ScanAsync(
            bool forceRefresh = false,
            CancellationToken cancellationToken = default)
        {
            return Task.Run(() => Scan(cancellationToken), cancellationToken);
        }

        public IReadOnlyList<DiscoveredGame> Scan(CancellationToken cancellationToken = default)
        {
            IReadOnlyList<string> roots = DiscoverXboxLibraryFolders();
            var results = new List<DiscoveredGame>();
            var seenDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string libraryRoot in roots)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (!Directory.Exists(libraryRoot))
                {
                    continue;
                }

                string[] gameDirs;
                try
                {
                    gameDirs = Directory.GetDirectories(libraryRoot);
                }
                catch (Exception ex)
                {
                    DiagnosticLog.LogWarning("XboxGamePassScannerService", $"Failed enumerating Xbox library '{libraryRoot}'", ex);
                    continue;
                }

                foreach (string gameDir in gameDirs)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    DiscoveredGame game = InspectGameDirectory(gameDir);
                    if (game != null && seenDirs.Add(game.InstallDirectory))
                    {
                        results.Add(game);
                    }
                }
            }

            return results
                .OrderBy(g => g.Title, StringComparer.OrdinalIgnoreCase)
                .ToList()
                .AsReadOnly();
        }

        public IReadOnlyList<string> DiscoverXboxLibraryFolders()
        {
            var folders = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void AddFolder(string candidate)
            {
                string norm = LauncherExecutableHelper.NormalizePathSafe(candidate);
                if (!string.IsNullOrEmpty(norm) && Directory.Exists(norm) && seen.Add(norm))
                {
                    folders.Add(norm);
                }
            }

            foreach (string root in GetCandidateDriveRoots())
            {
                try
                {
                    string gamingRootPath = Path.Combine(root, ".GamingRoot");
                    if (File.Exists(gamingRootPath))
                    {
                        string relativeFolder = ParseGamingRootFile(File.ReadAllBytes(gamingRootPath));
                        if (!string.IsNullOrWhiteSpace(relativeFolder))
                        {
                            string trimmedRel = relativeFolder.TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                            AddFolder(Path.Combine(root, trimmedRel));
                        }
                    }

                    AddFolder(Path.Combine(root, "XboxGames"));
                }
                catch (Exception ex)
                {
                    DiagnosticLog.LogWarning("XboxGamePassScannerService", $"Failed inspecting Xbox drive root '{root}'", ex);
                }
            }

            if (_driveRootsOverride == null)
            {
                string sysDrive = Environment.GetEnvironmentVariable("SystemDrive");
                if (!string.IsNullOrWhiteSpace(sysDrive))
                {
                    AddFolder(Path.Combine(sysDrive.TrimEnd('\\') + @"\", "XboxGames"));
                }
            }

            return folders;
        }

        public static string ParseGamingRootFile(byte[] bytes)
        {
            if (bytes == null || bytes.Length <= 8)
            {
                return string.Empty;
            }

            // Standard .GamingRoot begins with magic "RGBX" + 4-byte version/flags, followed by null-terminated UTF-16LE relative folder path
            bool hasMagic = bytes[0] == (byte)'R' && bytes[1] == (byte)'G' && bytes[2] == (byte)'B' && bytes[3] == (byte)'X';
            int startOffset = hasMagic ? 8 : 0;
            int evenLength = (bytes.Length - startOffset) & ~1;
            if (evenLength > 0)
            {
                string decoded = Encoding.Unicode.GetString(bytes, startOffset, evenLength);
                foreach (string segment in decoded.Split('\0'))
                {
                    string cleaned = segment.Trim().TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    if (!string.IsNullOrEmpty(cleaned))
                    {
                        return cleaned;
                    }
                }
            }

            if (hasMagic)
            {
                return string.Empty;
            }

            // Fallback scan if header lacks RGBX magic
            int fullEvenLength = bytes.Length & ~1;
            string fullText = Encoding.Unicode.GetString(bytes, 0, fullEvenLength).TrimEnd('\0', ' ', '\t', '\r', '\n');
            int idx = fullText.LastIndexOf('\0');
            string tail = (idx >= 0 ? fullText.Substring(idx + 1) : fullText).Trim().TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return tail;
        }

        internal static DiscoveredGame InspectGameDirectory(string gameDir)
        {
            if (string.IsNullOrWhiteSpace(gameDir) || !Directory.Exists(gameDir))
            {
                return null;
            }

            string[] probeDirs =
            {
                Path.Combine(gameDir, "Content"),
                gameDir
            };

            string folderFallbackTitle = Path.GetFileName(gameDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));

            foreach (string probeDir in probeDirs)
            {
                if (!Directory.Exists(probeDir))
                {
                    continue;
                }

                string configPath = Path.Combine(probeDir, "MicrosoftGame.config");
                if (File.Exists(configPath))
                {
                    DiscoveredGame fromConfig = ParseMicrosoftGameConfig(configPath, probeDir, folderFallbackTitle);
                    if (fromConfig != null)
                    {
                        return fromConfig;
                    }
                }

                string appxPath = Path.Combine(probeDir, "AppxManifest.xml");
                if (File.Exists(appxPath))
                {
                    DiscoveredGame fromAppx = ParseAppxManifest(appxPath, probeDir, folderFallbackTitle);
                    if (fromAppx != null)
                    {
                        return fromAppx;
                    }
                }
            }

            return null;
        }

        private static XDocument LoadXmlSafely(string path)
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null
            };

            using var stream = File.OpenRead(path);
            using var reader = XmlReader.Create(stream, settings);
            return XDocument.Load(reader, LoadOptions.None);
        }

        internal static DiscoveredGame ParseMicrosoftGameConfig(string configPath, string contentDir, string fallbackTitle)
        {
            try
            {
                XDocument doc = LoadXmlSafely(configPath);
                XElement root = doc.Root;
                if (root == null)
                {
                    return null;
                }

                XElement identity = FindFirstDescendant(root, "Identity");
                XElement shellVisuals = FindFirstDescendant(root, "ShellVisuals");

                string displayName = GetAttribute(shellVisuals, "DefaultDisplayName");
                if (IsEmptyOrResourceToken(displayName))
                {
                    displayName = GetElementValue(root, "DisplayName");
                }
                if (IsEmptyOrResourceToken(displayName))
                {
                    displayName = fallbackTitle;
                }
                if (IsEmptyOrResourceToken(displayName))
                {
                    displayName = GetAttribute(identity, "Name");
                }

                string storeId = GetElementValue(root, "StoreId");
                string appId = !string.IsNullOrWhiteSpace(storeId)
                    ? storeId.Trim()
                    : (!string.IsNullOrWhiteSpace(GetAttribute(identity, "Name")) ? GetAttribute(identity, "Name").Trim() : fallbackTitle);

                var declaredExes = root.Descendants()
                    .Where(e => string.Equals(e.Name.LocalName, "Executable", StringComparison.OrdinalIgnoreCase))
                    .Select(e => GetAttribute(e, "Name"))
                    .Where(name => !string.IsNullOrWhiteSpace(name))
                    .Select(name => LauncherExecutableHelper.ResolveExecutablePath(contentDir, name))
                    .Where(p => !string.IsNullOrWhiteSpace(p) && p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    .ToList();

                return BuildXboxDiscoveredGame(displayName, appId, contentDir, declaredExes);
            }
            catch (Exception ex)
            {
                DiagnosticLog.LogWarning("XboxGamePassScannerService", $"Failed parsing MicrosoftGame.config '{configPath}'", ex);
                return null;
            }
        }

        internal static DiscoveredGame ParseAppxManifest(string appxPath, string contentDir, string fallbackTitle)
        {
            try
            {
                XDocument doc = LoadXmlSafely(appxPath);
                XElement root = doc.Root;
                if (root == null)
                {
                    return null;
                }

                XElement properties = FindFirstDescendant(root, "Properties");
                XElement identity = FindFirstDescendant(root, "Identity");
                XElement visualElements = FindFirstDescendant(root, "VisualElements");

                string displayName = GetAttribute(visualElements, "DisplayName");
                if (IsEmptyOrResourceToken(displayName))
                {
                    displayName = GetElementValue(properties, "DisplayName");
                }
                if (IsEmptyOrResourceToken(displayName))
                {
                    displayName = fallbackTitle;
                }
                if (IsEmptyOrResourceToken(displayName))
                {
                    displayName = GetAttribute(identity, "Name");
                }

                string appId = GetAttribute(identity, "Name");
                if (string.IsNullOrWhiteSpace(appId))
                {
                    appId = fallbackTitle;
                }

                var declaredExes = root.Descendants()
                    .Where(e => string.Equals(e.Name.LocalName, "Application", StringComparison.OrdinalIgnoreCase))
                    .Select(e => GetAttribute(e, "Executable"))
                    .Where(name => !string.IsNullOrWhiteSpace(name))
                    .Select(name => LauncherExecutableHelper.ResolveExecutablePath(contentDir, name))
                    .Where(p => !string.IsNullOrWhiteSpace(p) && p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    .ToList();

                return BuildXboxDiscoveredGame(displayName, appId.Trim(), contentDir, declaredExes);
            }
            catch (Exception ex)
            {
                DiagnosticLog.LogWarning("XboxGamePassScannerService", $"Failed parsing AppxManifest '{appxPath}'", ex);
                return null;
            }
        }

        private static bool IsXboxLaunchHelper(string exePath)
        {
            if (string.IsNullOrWhiteSpace(exePath))
            {
                return false;
            }
            return string.Equals(Path.GetFileName(exePath), "gamelaunchhelper.exe", StringComparison.OrdinalIgnoreCase);
        }

        private static DiscoveredGame BuildXboxDiscoveredGame(
            string title,
            string appId,
            string contentDir,
            List<string> declaredExes)
        {
            string preferredExe = declaredExes.FirstOrDefault(p => File.Exists(p) && !IsXboxLaunchHelper(p)) ?? string.Empty;
            List<SteamExecutableCandidate> candidates = LauncherExecutableHelper.BuildCandidates(
                contentDir,
                title,
                preferredExe);

            foreach (string declared in declaredExes)
            {
                if (!File.Exists(declared))
                {
                    continue;
                }

                if (!candidates.Any(c => string.Equals(c.Path, declared, StringComparison.OrdinalIgnoreCase)))
                {
                    candidates.Add(new SteamExecutableCandidate
                    {
                        Path = declared,
                        FileName = Path.GetFileName(declared),
                        FileSizeBytes = new FileInfo(declared).Length,
                        HasEmbeddedIcon = true,
                        Score = IsXboxLaunchHelper(declared) ? -100 : 250
                    });
                }
            }

            foreach (SteamExecutableCandidate c in candidates)
            {
                if (IsXboxLaunchHelper(c.Path))
                {
                    c.Score = Math.Min(c.Score, -100);
                }
            }

            candidates = candidates
                .OrderBy(c => IsXboxLaunchHelper(c.Path) ? 1 : 0)
                .ThenByDescending(c => c.Score)
                .ThenByDescending(c => c.FileSizeBytes)
                .ThenBy(c => c.FileName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            string primaryExe = candidates.Count > 0 ? candidates[0].Path : preferredExe;
            if (string.IsNullOrWhiteSpace(primaryExe))
            {
                return null;
            }

            var alternatives = candidates
                .Select(c => c.Path)
                .Where(p => !string.IsNullOrWhiteSpace(p) &&
                            !string.Equals(p, primaryExe, StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            return new DiscoveredGame
            {
                Title = title.Trim(),
                Launcher = GameLauncher.XboxGamePass,
                AppId = appId,
                InstallDirectory = LauncherExecutableHelper.NormalizePathSafe(contentDir),
                ExecutablePath = primaryExe,
                AlternativeExecutables = alternatives,
                ExecutableCandidates = candidates
            };
        }

        private IEnumerable<string> GetCandidateDriveRoots()
        {
            if (_driveRootsOverride != null)
            {
                return _driveRootsOverride;
            }

            try
            {
                return DriveInfo.GetDrives()
                    .Where(d => d.DriveType == DriveType.Fixed && d.IsReady)
                    .Select(d => d.RootDirectory.FullName)
                    .ToList();
            }
            catch (Exception ex)
            {
                DiagnosticLog.LogWarning("XboxGamePassScannerService", "Failed enumerating candidate fixed drives", ex);
                return Array.Empty<string>();
            }
        }

        private static bool IsEmptyOrResourceToken(string value)
        {
            return string.IsNullOrWhiteSpace(value) ||
                   value.Trim().StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase);
        }

        private static XElement FindFirstDescendant(XElement root, string localName)
        {
            return root?.Descendants().FirstOrDefault(e =>
                string.Equals(e.Name.LocalName, localName, StringComparison.OrdinalIgnoreCase));
        }

        private static string GetAttribute(XElement element, string attrName)
        {
            return element?.Attributes()
                .FirstOrDefault(a => string.Equals(a.Name.LocalName, attrName, StringComparison.OrdinalIgnoreCase))
                ?.Value?.Trim() ?? string.Empty;
        }

        private static string GetElementValue(XElement root, string localName)
        {
            return FindFirstDescendant(root, localName)?.Value?.Trim() ?? string.Empty;
        }
    }
}
