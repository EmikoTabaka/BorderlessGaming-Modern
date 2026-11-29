// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;

namespace BorderlessGaming.Logic.Windows
{
    public sealed class ProcessPriorityService : IDisposable
    {
        public const string PriorityNormal = "Normal";
        public const string PriorityAboveNormal = "AboveNormal";
        public const string PriorityHigh = "High";

        private readonly ConcurrentDictionary<(int Pid, long StartTimeTicks), ProcessPriorityClass> _originalPriorities =
            new ConcurrentDictionary<(int Pid, long StartTimeTicks), ProcessPriorityClass>();

        private volatile bool _disposed;

        public static bool IsRealtimeRequested(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return false;
            }

            string compact = raw.Trim().Replace(" ", string.Empty).Replace("_", string.Empty).Replace("-", string.Empty);
            return string.Equals(compact, "Realtime", StringComparison.OrdinalIgnoreCase);
        }

        public static string NormalizePriority(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return PriorityNormal;
            }

            string compact = raw.Trim().Replace(" ", string.Empty).Replace("_", string.Empty).Replace("-", string.Empty);
            if (string.Equals(compact, "AboveNormal", StringComparison.OrdinalIgnoreCase))
            {
                return PriorityAboveNormal;
            }
            if (string.Equals(compact, "High", StringComparison.OrdinalIgnoreCase))
            {
                return PriorityHigh;
            }

            // Explicitly exclude Realtime (and unknown values) for system stability
            return PriorityNormal;
        }

        public static ProcessPriorityClass ParsePriorityClass(string configuredPriority)
        {
            switch (NormalizePriority(configuredPriority))
            {
                case PriorityAboveNormal:
                    return ProcessPriorityClass.AboveNormal;
                case PriorityHigh:
                    return ProcessPriorityClass.High;
                default:
                    return ProcessPriorityClass.Normal;
            }
        }

        private static bool TryGetProcessIdentity(Process process, out int pid, out long startTimeTicks)
        {
            pid = 0;
            startTimeTicks = 0;
            if (process == null)
            {
                return false;
            }

            try
            {
                pid = process.Id;
                if (pid <= 0 || process.HasExited)
                {
                    return false;
                }

                startTimeTicks = process.StartTime.ToUniversalTime().Ticks;
                return startTimeTicks > 0;
            }
            catch
            {
                return false;
            }
        }

        public bool ApplyPriority(Process process, string configuredPriority)
        {
            if (_disposed || process == null)
            {
                return false;
            }

            string normalized = NormalizePriority(configuredPriority);

            try
            {
                if (!TryGetProcessIdentity(process, out int pid, out long startTimeTicks))
                {
                    return false;
                }

                if (string.Equals(normalized, PriorityNormal, StringComparison.Ordinal))
                {
                    return RestorePriority(process);
                }

                var key = (pid, startTimeTicks);
                ProcessPriorityClass targetPriority = ParsePriorityClass(normalized);
                ProcessPriorityClass currentPriority = process.PriorityClass;
                _originalPriorities.TryAdd(key, currentPriority);

                if (currentPriority != targetPriority)
                {
                    process.PriorityClass = targetPriority;
                }

                return true;
            }
            catch (Win32Exception)
            {
                // Protected / anti-cheat / elevated process: ignore gracefully
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        public bool RestorePriority(int pid)
        {
            if (pid <= 0)
            {
                return false;
            }

            var matchingKeys = new List<KeyValuePair<(int Pid, long StartTimeTicks), ProcessPriorityClass>>();
            foreach (var kvp in _originalPriorities)
            {
                if (kvp.Key.Pid == pid)
                {
                    matchingKeys.Add(kvp);
                }
            }

            if (matchingKeys.Count == 0)
            {
                return false;
            }

            bool restoredAny = false;
            try
            {
                using (var proc = Process.GetProcessById(pid))
                {
                    bool hasIdentity = TryGetProcessIdentity(proc, out int actualPid, out long actualStartTicks);
                    foreach (var entry in matchingKeys)
                    {
                        if (!_originalPriorities.TryRemove(entry.Key, out ProcessPriorityClass original))
                        {
                            continue;
                        }

                        if (!hasIdentity || actualPid != entry.Key.Pid || actualStartTicks != entry.Key.StartTimeTicks)
                        {
                            // PID was reused by a different process instance; do not alter it.
                            continue;
                        }

                        if (proc.PriorityClass != original)
                        {
                            proc.PriorityClass = original;
                        }
                        restoredAny = true;
                    }
                    return restoredAny;
                }
            }
            catch (Win32Exception)
            {
                RemoveKeysByPid(pid);
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                RemoveKeysByPid(pid);
                return false;
            }
            catch (InvalidOperationException)
            {
                RemoveKeysByPid(pid);
                return false;
            }
            catch (ArgumentException)
            {
                RemoveKeysByPid(pid);
                return false;
            }
        }

        public bool RestorePriority(Process process)
        {
            if (process == null)
            {
                return false;
            }

            try
            {
                if (!TryGetProcessIdentity(process, out int pid, out long startTimeTicks))
                {
                    return false;
                }

                var key = (pid, startTimeTicks);
                if (!_originalPriorities.TryRemove(key, out ProcessPriorityClass original))
                {
                    return true;
                }

                if (process.PriorityClass != original)
                {
                    process.PriorityClass = original;
                }

                return true;
            }
            catch (Win32Exception)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        public void ForgetProcess(int pid)
        {
            if (pid > 0)
            {
                RemoveKeysByPid(pid);
            }
        }

        public void RestoreAll()
        {
            var seenPids = new HashSet<int>();
            foreach (var key in _originalPriorities.Keys)
            {
                if (seenPids.Add(key.Pid))
                {
                    RestorePriority(key.Pid);
                }
            }
        }

        private void RemoveKeysByPid(int pid)
        {
            foreach (var key in _originalPriorities.Keys)
            {
                if (key.Pid == pid)
                {
                    _originalPriorities.TryRemove(key, out _);
                }
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            RestoreAll();
            _originalPriorities.Clear();
        }
    }
}
