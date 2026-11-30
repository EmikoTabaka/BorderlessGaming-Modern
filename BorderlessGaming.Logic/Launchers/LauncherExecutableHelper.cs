// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BorderlessGaming.Logic.Steam;

namespace BorderlessGaming.Logic.Launchers
{
    internal static class LauncherExecutableHelper
    {
        public static string NormalizePathSafe(string path)
        {
            return LauncherIconUtility.NormalizePathSafe(path);
        }

        public static string NormalizeExecutableKey(string executablePath)
        {
            if (string.IsNullOrWhiteSpace(executablePath))
            {
                return string.Empty;
            }

            return NormalizePathSafe(executablePath).ToLowerInvariant();
        }

        public static string ResolveExecutablePath(string installDirectory, string executableHint)
        {
            if (string.IsNullOrWhiteSpace(executableHint))
            {
                return string.Empty;
            }

            string cleanedHint = executableHint.Trim().Trim('"').Replace('/', Path.DirectorySeparatorChar);
            if (Path.IsPathRooted(cleanedHint))
            {
                return NormalizePathSafe(cleanedHint);
            }

            if (string.IsNullOrWhiteSpace(installDirectory))
            {
                return cleanedHint;
            }

            string trimmedRelative = cleanedHint.TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return NormalizePathSafe(Path.Combine(installDirectory, trimmedRelative));
        }

        public static List<SteamExecutableCandidate> BuildCandidates(
            string installDirectory,
            string gameTitle,
            string preferredExePath)
        {
            var candidates = new List<SteamExecutableCandidate>();

            if (!string.IsNullOrWhiteSpace(installDirectory) && Directory.Exists(installDirectory))
            {
                string dirName = Path.GetFileName(installDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                candidates.AddRange(SteamLibraryScannerService.FindAndRankExecutables(installDirectory, dirName, gameTitle));
            }

            string normalizedPreferred = NormalizePathSafe(preferredExePath);
            if (!string.IsNullOrEmpty(normalizedPreferred) &&
                normalizedPreferred.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                File.Exists(normalizedPreferred))
            {
                int existingIdx = candidates.FindIndex(c =>
                    string.Equals(NormalizePathSafe(c.Path), normalizedPreferred, StringComparison.OrdinalIgnoreCase));

                if (existingIdx >= 0)
                {
                    SteamExecutableCandidate match = candidates[existingIdx];
                    candidates.RemoveAt(existingIdx);
                    candidates.Insert(0, match);
                }
                else
                {
                    long size = 0;
                    try
                    {
                        size = new FileInfo(normalizedPreferred).Length;
                    }
                    catch
                    {
                        // Ignored
                    }

                    candidates.Insert(0, new SteamExecutableCandidate
                    {
                        Path = normalizedPreferred,
                        FileName = Path.GetFileName(normalizedPreferred),
                        FileSizeBytes = size,
                        HasEmbeddedIcon = true,
                        Score = 500
                    });
                }
            }

            return candidates;
        }

        public static byte[] TryExtractIconPngBytes(string executablePath)
        {
            return LauncherIconUtility.TryExtractIconPngBytes(executablePath);
        }
    }
}
