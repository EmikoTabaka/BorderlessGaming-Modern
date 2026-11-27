// Copyright (c) AndrewMD5; Modified in 2026 by EmikoTabaka — Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using BorderlessGaming.Logic.Models;
using BorderlessGaming.Logic.System;

namespace BorderlessGaming.Logic.Windows
{
    public static class Security
    {
        private static readonly object IoLock = new object();

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true,
            Converters = { new JsonStringEnumConverter() }
        };

        public static bool LastLoadRecoveredFromCorrupt { get; private set; }
        public static bool LastLoadHadIoError { get; private set; }

        public static void SaveConfig(Config instance, string pathOverride = null)
        {
            string targetPath = string.IsNullOrWhiteSpace(pathOverride)
                ? AppEnvironment.ConfigPath
                : pathOverride;

            lock (IoLock)
            {
                string dir = Path.GetDirectoryName(targetPath);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                Config toSave = instance ?? new Config();
                NormalizeConfig(toSave);

                string json = JsonSerializer.Serialize(toSave, JsonOptions);
                string tmpPath = targetPath + ".tmp." + Guid.NewGuid().ToString("N");
                try
                {
                    File.WriteAllText(tmpPath, json, new UTF8Encoding(false));
                    File.Move(tmpPath, targetPath, overwrite: true);
                }
                catch
                {
                    try
                    {
                        if (File.Exists(tmpPath))
                        {
                            File.Delete(tmpPath);
                        }
                    }
                    catch
                    {
                        // Ignored
                    }
                    throw;
                }
            }
        }

        public static Config LoadConfigFile(string pathOverride = null)
        {
            string targetPath = string.IsNullOrWhiteSpace(pathOverride)
                ? AppEnvironment.ConfigPath
                : pathOverride;

            lock (IoLock)
            {
                LastLoadRecoveredFromCorrupt = false;
                LastLoadHadIoError = false;

                try
                {
                    if (!File.Exists(targetPath))
                    {
                        var fresh = new Config();
                        NormalizeConfig(fresh);
                        SaveConfig(fresh, targetPath);
                        return fresh;
                    }

                    string json = ReadAllTextWithTransientRetry(targetPath);
                    if (string.IsNullOrWhiteSpace(json))
                    {
                        var emptyFallback = new Config();
                        NormalizeConfig(emptyFallback);
                        SaveConfig(emptyFallback, targetPath);
                        return emptyFallback;
                    }

                    Config loaded = JsonSerializer.Deserialize<Config>(json, JsonOptions) ?? new Config();
                    NormalizeConfig(loaded);
                    return loaded;
                }
                catch (JsonException)
                {
                    LastLoadRecoveredFromCorrupt = true;
                    try
                    {
                        if (File.Exists(targetPath))
                        {
                            File.Copy(targetPath, targetPath + ".corrupt.bak", overwrite: true);
                        }
                    }
                    catch
                    {
                        // Ignored if backup cannot be written
                    }

                    var fallback = new Config();
                    NormalizeConfig(fallback);
                    try
                    {
                        SaveConfig(fallback, targetPath);
                    }
                    catch
                    {
                        // Ignored if directory is read-only
                    }
                    return fallback;
                }
                catch (IOException)
                {
                    // Transient or sustained I/O lock: preserve existing config.json on disk.
                    LastLoadHadIoError = true;
                    var transientFallback = new Config();
                    NormalizeConfig(transientFallback);
                    return transientFallback;
                }
                catch (UnauthorizedAccessException)
                {
                    // Permission lock: preserve existing config.json on disk.
                    LastLoadHadIoError = true;
                    var accessFallback = new Config();
                    NormalizeConfig(accessFallback);
                    return accessFallback;
                }
                catch
                {
                    var fallback = new Config();
                    NormalizeConfig(fallback);
                    return fallback;
                }
            }
        }

        private static string ReadAllTextWithTransientRetry(string path)
        {
            const int maxAttempts = 3;
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
                    {
                        return reader.ReadToEnd();
                    }
                }
                catch (IOException) when (attempt < maxAttempts)
                {
                    Thread.Sleep(20);
                }
            }
        }

        private static void NormalizeConfig(Config cfg)
        {
            if (cfg.SchemaVersion <= 0)
            {
                cfg.SchemaVersion = Config.CurrentSchemaVersion;
            }
            cfg.Favorites ??= new List<Favorite>();
            cfg.Favorites.RemoveAll(f => f == null);

            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Favorite fav in cfg.Favorites)
            {
                if (string.IsNullOrWhiteSpace(fav.Id) || !seenIds.Add(fav.Id))
                {
                    string newId;
                    do
                    {
                        newId = Guid.NewGuid().ToString("N");
                    }
                    while (!seenIds.Add(newId));
                    fav.Id = newId;
                }
            }

            cfg.HiddenProcesses ??= new List<HiddenProcess>();
            cfg.HiddenProcesses.RemoveAll(h => h == null);
            cfg.AppSettings ??= new AppSettings();
            cfg.StartupOptions ??= new StartupOptions();
        }
    }
}
