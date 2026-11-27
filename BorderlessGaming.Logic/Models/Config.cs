// Copyright (c) AndrewMD5; Modified in 2026 by EmikoTabaka — Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using BorderlessGaming.Logic.System;
using BorderlessGaming.Logic.Windows;
using System.Text.Json.Serialization;


namespace BorderlessGaming.Logic.Models
{
    public class Config
    {
        public const int CurrentSchemaVersion = 1;

        public static readonly object SyncRoot = new object();

        public static Config Instance { get; set; }

        [JsonPropertyName("schemaVersion")]
        public int SchemaVersion { get; set; } = CurrentSchemaVersion;

        [JsonIgnore]
        public StartupOptions StartupOptions { get; set; } = new StartupOptions();

        public List<Favorite> Favorites { get; set; } = new List<Favorite>();

        public List<HiddenProcess> HiddenProcesses { get; set; } = new List<HiddenProcess>();

        public AppSettings AppSettings { get; set; } = new AppSettings();

        public static void Load()
        {
            lock (SyncRoot)
            {
                Instance = Security.LoadConfigFile();
                Instance.StartupOptions = StartupOptions.Parse(Environment.GetCommandLineArgs());
            }
        }

        public static void Save()
        {
            lock (SyncRoot)
            {
                Security.SaveConfig(Instance);
            }
        }

        public void ExcludeProcess(string processName)
        {
            ExcludeProcess(processName, persist: true);
        }

        public void ExcludeProcess(string processName, bool persist)
        {
            if (string.IsNullOrWhiteSpace(processName))
            {
                return;
            }

            string normalized = processName.Trim();
            lock (SyncRoot)
            {
                if (!IsHidden(normalized))
                {
                    HiddenProcesses.Add(new HiddenProcess
                    {
                        Name = normalized
                    });
                    if (persist)
                    {
                        Save();
                    }
                }
            }
        }

        public void ResetHiddenProcesses()
        {
            lock (SyncRoot)
            {
                HiddenProcesses = new List<HiddenProcess>();
                Save();
            }
        }

        public bool IsHidden(Process process)
        {
            return process != null && IsHidden(process.ProcessName);
        }

        public bool IsHidden(string processName)
        {
            if (string.IsNullOrWhiteSpace(processName))
            {
                return false;
            }

            string normalized = processName.Trim();
            if (HiddenProcess.AlwaysHiddenProcesses.Any(process =>
                string.Equals(process?.Trim(), normalized, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            lock (SyncRoot)
            {
                return HiddenProcesses.Any(process =>
                    string.Equals(process?.Name?.Trim(), normalized, StringComparison.OrdinalIgnoreCase));
            }
        }
      
    }
}