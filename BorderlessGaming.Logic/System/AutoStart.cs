// Copyright (c) AndrewMD5; Modified in 2026 by EmikoTabaka — Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.IO;
using System.Windows.Forms;
using BorderlessGaming.Logic.Windows;
using Microsoft.Win32;
using Microsoft.Win32.TaskScheduler;

namespace BorderlessGaming.Logic.System
{
    public static class AutoStart
    {
        public const string TaskName = "BorderlessGamingModern";
        public const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public const string ValueName = "BorderlessGamingModern";

        /// <summary>
        ///     So we can clean up peoples old startup shortcuts
        /// </summary>
        /// <param name="shortcutPath"></param>
        /// <returns></returns>
        public static bool DeleteLegacy(string shortcutPath)
        {
            try
            {
                if (!string.IsNullOrEmpty(shortcutPath) && File.Exists(shortcutPath))
                {
                    File.Delete(shortcutPath);
                    return true;
                }
            }
            catch
            {
                // Ignored if shortcut is locked or inaccessible
            }

            return false;
        }

        private static string GetShortcutPath(Environment.SpecialFolder specialFolder)
        {
            var folderPath = Environment.GetFolderPath(specialFolder);
            var shortcutPath = Path.Combine(folderPath, Application.ProductName);
            if (!Path.GetExtension(shortcutPath).Equals(".lnk", StringComparison.InvariantCultureIgnoreCase))
            {
                shortcutPath = Path.ChangeExtension(shortcutPath, "lnk");
            }
            return shortcutPath;
        }

        public static void Setup(bool setup, string silentMinimize)
        {
            DeleteLegacy(GetShortcutPath(Environment.SpecialFolder.Startup));
            if (setup)
            {
                CreateEntry(silentMinimize);
            }
            else
            {
                DeleteStartup();
            }
        }

        private static void DeleteStartup()
        {
            DeleteRunKey();
            try
            {
                using (var sched = new TaskService())
                {
                    if (sched.GetTask(TaskName) != null)
                    {
                        sched.RootFolder.DeleteTask(TaskName, false);
                    }
                }
            }
            catch
            {
                // Non-elevated users cannot remove elevated Scheduled Tasks; HKCU Run entry is still cleared.
            }
        }

        private static void CreateEntry(string silentMinimize)
        {
            string exePath = AppEnvironment.Path;
            string command = string.IsNullOrWhiteSpace(silentMinimize)
                ? $"\"{exePath}\""
                : $"\"{exePath}\" {silentMinimize.Trim()}";

            if (Uac.Elevated)
            {
                try
                {
                    using (var sched = new TaskService())
                    {
                        var td = sched.NewTask();
                        td.Principal.RunLevel = TaskRunLevel.Highest;
                        td.RegistrationInfo.Author = "EmikoTabaka";
                        td.RegistrationInfo.Date = DateTime.UtcNow;
                        td.RegistrationInfo.Description = "Starts Borderless Gaming Modern when booting.";
                        var logT = new LogonTrigger { Delay = TimeSpan.FromSeconds(10) };
                        td.Triggers.Add(logT);
                        td.Actions.Add(new ExecAction(exePath, silentMinimize, null));
                        td.Settings.DisallowStartIfOnBatteries = false;
                        td.Settings.StopIfGoingOnBatteries = false;
                        sched.RootFolder.RegisterTaskDefinition(TaskName, td);
                    }

                    // Avoid launching twice if a standard user HKCU Run key existed previously
                    DeleteRunKey();
                    return;
                }
                catch
                {
                    // Fallback to HKCU Run key below if Task Scheduler registration fails
                }
            }

            WriteRunKey(command);
        }

        private static void WriteRunKey(string command)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath))
                {
                    key?.SetValue(ValueName, command, RegistryValueKind.String);
                }
            }
            catch
            {
                // Ignored if registry access is blocked
            }
        }

        private static void DeleteRunKey()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true))
                {
                    key?.DeleteValue(ValueName, throwOnMissingValue: false);
                }
            }
            catch
            {
                // Ignored if registry key cannot be modified
            }
        }
    }
}
