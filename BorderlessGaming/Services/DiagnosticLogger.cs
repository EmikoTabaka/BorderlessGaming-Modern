// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using BorderlessGaming.Logic.Serialization;

namespace BorderlessGaming.Services
{
    /// <summary>
    /// Host diagnostic logging facade delegating to the bounded rolling log in <see cref="DiagnosticLog"/>.
    /// </summary>
    public static class DiagnosticLogger
    {
        public static string LogFilePath => DiagnosticLog.DefaultLogFilePath;

        public static void LogInfo(string source, string message)
        {
            DiagnosticLog.LogInfo(source, message);
        }

        public static void LogWarning(string source, string message, Exception ex = null)
        {
            DiagnosticLog.LogWarning(source, message, ex);
        }

        public static void LogError(string source, string message, Exception ex = null)
        {
            DiagnosticLog.LogError(source, message, ex);
        }
    }
}
