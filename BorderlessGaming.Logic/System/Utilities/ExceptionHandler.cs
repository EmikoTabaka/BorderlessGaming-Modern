// Copyright (c) AndrewMD5; Modified in 2026 by EmikoTabaka — Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;

namespace BorderlessGaming.Logic.System.Utilities
{
    internal sealed class ExceptionReport
    {
        public string TimestampUtc { get; set; }
        public string Type { get; set; }
        public string Message { get; set; }
        public string StackTrace { get; set; }
        public string InnerException { get; set; }
    }

    public static class ExceptionHandler
    {
        private static readonly string LogsPath = Path.Combine(AppEnvironment.DataPath, "Logs");
        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true
        };

        public static void AddGlobalHandlers()
        {
            AppDomain.CurrentDomain.UnhandledException += (sender, args) =>
            {
                if (args.ExceptionObject is Exception exception)
                {
                    WriteCrashLog("UnhandledException", exception);
                }
            };

            Application.ThreadException += (sender, args) =>
            {
                if (args.Exception != null)
                {
                    WriteCrashLog("ThreadException", args.Exception);
                }
            };
        }

        private static void WriteCrashLog(string prefix, Exception exception)
        {
            try
            {
                if (!Directory.Exists(LogsPath))
                {
                    Directory.CreateDirectory(LogsPath);
                }

                string filePath = Path.Combine(
                    LogsPath,
                    $"{prefix}_{DateTime.UtcNow:yyyy-MM-dd_HHmmss}.json");

                var report = new ExceptionReport
                {
                    TimestampUtc = DateTime.UtcNow.ToString("O"),
                    Type = exception.GetType().FullName,
                    Message = exception.Message,
                    StackTrace = exception.StackTrace,
                    InnerException = exception.InnerException?.ToString()
                };

                string json = JsonSerializer.Serialize(report, JsonOptions);
                File.WriteAllText(filePath, json, Encoding.UTF8);

                MessageBox.Show(
                    $"An unexpected error occurred and was logged to:\r\n{filePath}",
                    "Borderless Gaming Modern",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
            catch
            {
                Debug.WriteLine("Exception failed to write.");
            }
        }
    }
}