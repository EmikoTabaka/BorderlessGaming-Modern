// Copyright (c) AndrewMD5; Modified in 2026 by EmikoTabaka — Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Diagnostics;
using System.IO;
using BorderlessGaming.Logic.Windows;

namespace BorderlessGaming.Logic.System
{
    public class AppEnvironment
    {
        public const string AppFolderName = "BorderlessGamingModern";

        public static string Path
        {
            get
            {
                string processPath = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(processPath))
                {
                    return processPath;
                }

                string procPath = null;
                try
                {
                    using (Process current = Process.GetCurrentProcess())
                    {
                        procPath = current.MainModule?.FileName;
                    }
                }
                catch
                {
                    // Fallback below
                }

                if (!string.IsNullOrEmpty(procPath))
                {
                    return procPath;
                }

                return AppContext.BaseDirectory ?? AppDomain.CurrentDomain.BaseDirectory;
            }
        }

        public static bool IsPortableMode
        {
            get
            {
                try
                {
                    string[] args = Environment.GetCommandLineArgs();
                    if (args != null)
                    {
                        foreach (string raw in args)
                        {
                            if (string.IsNullOrWhiteSpace(raw))
                            {
                                continue;
                            }
                            string arg = raw.Trim();
                            if (string.Equals(arg, "--portable", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(arg, "-p", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(arg, "/portable", StringComparison.OrdinalIgnoreCase))
                            {
                                return true;
                            }
                        }
                    }

                    string baseDir = AppContext.BaseDirectory;
                    if (!string.IsNullOrWhiteSpace(baseDir))
                    {
                        if (File.Exists(global::System.IO.Path.Combine(baseDir, "portable.flag")) ||
                            File.Exists(global::System.IO.Path.Combine(baseDir, "portable.txt")) ||
                            File.Exists(global::System.IO.Path.Combine(baseDir, ".portable")) ||
                            Directory.Exists(global::System.IO.Path.Combine(baseDir, "data")))
                        {
                            return true;
                        }
                    }
                }
                catch
                {
                    // Fallback to non-portable mode
                }

                return false;
            }
        }

        public static string ResolveDataPath(
            bool isPortable,
            string baseDirectory = null,
            string localAppData = null)
        {
            if (isPortable)
            {
                string effectiveBase = !string.IsNullOrWhiteSpace(baseDirectory)
                    ? baseDirectory
                    : (AppContext.BaseDirectory ?? Environment.CurrentDirectory);
                return global::System.IO.Path.Combine(effectiveBase, "data");
            }

            string effectiveLocalAppData = !string.IsNullOrWhiteSpace(localAppData)
                ? localAppData
                : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

            if (string.IsNullOrWhiteSpace(effectiveLocalAppData))
            {
                effectiveLocalAppData = Environment.GetEnvironmentVariable("LocalAppData");
            }

            if (string.IsNullOrWhiteSpace(effectiveLocalAppData))
            {
                effectiveLocalAppData = AppContext.BaseDirectory ?? Environment.CurrentDirectory;
            }

            return global::System.IO.Path.Combine(effectiveLocalAppData.Trim(), AppFolderName);
        }

        public static string ResolveWebView2UserDataFolder(
            bool isPortable,
            string baseDirectory = null,
            string localAppData = null,
            bool isElevated = false)
        {
            string folderName = isElevated ? "WebView2-Admin" : "WebView2";
            string resolvedDataPath = ResolveDataPath(isPortable, baseDirectory, localAppData);
            return global::System.IO.Path.Combine(resolvedDataPath, folderName);
        }

        public static string GetWebView2UserDataFolder()
        {
            return ResolveWebView2UserDataFolder(IsPortableMode, isElevated: Uac.Elevated);
        }

        public static string DataPath => ResolveDataPath(IsPortableMode);

        public static string LanguagePath => global::System.IO.Path.Combine(DataPath, "Languages");
        public static string ConfigPath => global::System.IO.Path.Combine(DataPath, "config.json");
    }
}
