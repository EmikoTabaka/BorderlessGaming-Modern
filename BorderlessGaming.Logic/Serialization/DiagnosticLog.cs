// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace BorderlessGaming.Logic.Serialization
{
    /// <summary>
    /// Thread-safe, bounded rolling diagnostic log writer storing logs in AppEnvironment.DataPath\Logs\modern.log.
    /// Keeps at most one rotated backup file (<c>modern.log.1</c>) capped at 256 KB per file.
    /// </summary>
    public static class DiagnosticLog
    {
        public const long MaxFileBytes = 256 * 1024;
        private const int MaxEntryChars = 4096;

        private static readonly object _syncRoot = new object();
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        public static string DefaultLogFilePath
        {
            get
            {
                try
                {
                    string dataPath = global::BorderlessGaming.Logic.System.AppEnvironment.DataPath;
                    if (!string.IsNullOrWhiteSpace(dataPath))
                    {
                        return Path.Combine(dataPath, "Logs", "modern.log");
                    }
                }
                catch
                {
                    // Fall back to base directory below.
                }

                string fallbackDir = AppContext.BaseDirectory ?? Environment.CurrentDirectory ?? ".";
                return Path.Combine(fallbackDir, "Logs", "modern.log");
            }
        }

        public static void LogInfo(string source, string message, string logFilePathOverride = null)
        {
            WriteEntry("INFO", source, message, null, logFilePathOverride);
        }

        public static void LogWarning(string source, string message, Exception ex = null, string logFilePathOverride = null)
        {
            WriteEntry("WARN", source, message, ex, logFilePathOverride);
        }

        public static void LogError(string source, string message, Exception ex = null, string logFilePathOverride = null)
        {
            WriteEntry("ERROR", source, message, ex, logFilePathOverride);
        }

        private static void WriteEntry(string level, string source, string message, Exception ex, string logFilePathOverride)
        {
            try
            {
                string targetPath = !string.IsNullOrWhiteSpace(logFilePathOverride)
                    ? logFilePathOverride
                    : DefaultLogFilePath;

                string safeSource = string.IsNullOrWhiteSpace(source) ? "App" : source.Trim();
                string safeMessage = string.IsNullOrWhiteSpace(message) ? "(no details)" : message.Trim();

                var sb = new StringBuilder();
                sb.Append(DateTime.UtcNow.ToString("O"));
                sb.Append(" [").Append(level).Append("] [").Append(safeSource).Append("] ").Append(safeMessage);
                if (ex != null)
                {
                    sb.Append(" | ").Append(ex.GetType().Name).Append(": ").Append(ex.Message);
                    if (string.Equals(level, "ERROR", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(ex.StackTrace))
                    {
                        sb.Append(Environment.NewLine).Append(ex.StackTrace);
                    }
                }

                string formatted = sb.ToString();
                if (formatted.Length > MaxEntryChars)
                {
                    formatted = formatted.Substring(0, MaxEntryChars) + "...(truncated)";
                }

                string line = formatted + Environment.NewLine;
                int entryBytes = Utf8NoBom.GetByteCount(line);

                lock (_syncRoot)
                {
                    string directory = Path.GetDirectoryName(targetPath);
                    if (!string.IsNullOrWhiteSpace(directory))
                    {
                        Directory.CreateDirectory(directory);
                    }

                    if (File.Exists(targetPath))
                    {
                        var info = new FileInfo(targetPath);
                        if (info.Length > 0 && info.Length + entryBytes > MaxFileBytes)
                        {
                            string backupPath = targetPath + ".1";
                            File.Move(targetPath, backupPath, overwrite: true);
                        }
                    }

                    File.AppendAllText(targetPath, line, Utf8NoBom);
                }
            }
            catch (Exception writeEx)
            {
                Debug.WriteLine($"[DiagnosticLog] Failed writing entry ({source}): {writeEx.Message}");
            }
        }
    }
}
