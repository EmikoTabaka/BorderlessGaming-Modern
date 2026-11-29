// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using BorderlessGaming.Logic.Serialization;

namespace BorderlessGaming.Logic.Windows
{
    public delegate bool RegisterHotKeyFunc(IntPtr hWnd, int id, uint modifiers, uint vk, out int lastError);
    public delegate bool UnregisterHotKeyFunc(IntPtr hWnd, int id);

    public sealed class HotkeyRegistrationFailure
    {
        public string ActionId { get; set; } = string.Empty;
        public int Win32Error { get; set; }
        public string ErrorCode { get; set; } = string.Empty;

        public HotkeyRegistrationFailure Clone()
        {
            return new HotkeyRegistrationFailure
            {
                ActionId = ActionId,
                Win32Error = Win32Error,
                ErrorCode = ErrorCode
            };
        }
    }

    public sealed class HotkeyUpdateResult
    {
        public bool Ok { get; set; }
        public string ErrorCode { get; set; }
        public string ConflictingAction { get; set; }
        public Dictionary<string, HotkeyBinding> Bindings { get; set; } =
            new Dictionary<string, HotkeyBinding>(StringComparer.OrdinalIgnoreCase);
        public List<HotkeyRegistrationFailure> Warnings { get; set; } =
            new List<HotkeyRegistrationFailure>();
    }

    public sealed class GlobalHotkeyService : IDisposable
    {
        public const uint MOD_ALT = 0x0001u;
        public const uint MOD_CONTROL = 0x0002u;
        public const uint MOD_SHIFT = 0x0004u;
        public const uint MOD_WIN = 0x0008u;
        public const uint MOD_NOREPEAT = 0x4000u;
        public const uint MODIFIER_MASK = MOD_ALT | MOD_CONTROL | MOD_SHIFT | MOD_WIN;

        public const int ERROR_HOTKEY_ALREADY_REGISTERED = 1409;

        public const string ToggleBorderless = "toggleBorderless";
        public const string ToggleCursorClip = "toggleCursorClip";
        public const string ToggleMuteGame = "toggleMuteGame";
        public const string TogglePauseEngine = "togglePauseEngine";
        public const string CycleMonitor = "cycleMonitor";

        public static readonly IReadOnlyList<string> ActionOrder = new[]
        {
            ToggleBorderless,
            ToggleCursorClip,
            ToggleMuteGame,
            TogglePauseEngine,
            CycleMonitor
        };

        private static readonly Dictionary<string, int> ActionToId =
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                { ToggleBorderless, 1001 },
                { ToggleCursorClip, 1002 },
                { ToggleMuteGame, 1003 },
                { TogglePauseEngine, 1004 },
                { CycleMonitor, 1005 }
            };

        private static readonly Dictionary<int, string> IdToAction =
            ActionToId.ToDictionary(kvp => kvp.Value, kvp => kvp.Key);

        private readonly ModernSettingsStore _settingsStore;
        private readonly RegisterHotKeyFunc _registerNative;
        private readonly UnregisterHotKeyFunc _unregisterNative;
        private readonly object _lock = new object();

        private Dictionary<string, HotkeyBinding> _bindings;
        private List<HotkeyRegistrationFailure> _lastRegistrationFailures = new List<HotkeyRegistrationFailure>();
        private IntPtr _boundHwnd = IntPtr.Zero;
        private bool _isSuspended;
        private bool _disposed;

        public event Action<IReadOnlyList<HotkeyRegistrationFailure>> RegistrationFailed;

        public GlobalHotkeyService(
            ModernSettingsStore settingsStore = null,
            RegisterHotKeyFunc registerFunc = null,
            UnregisterHotKeyFunc unregisterFunc = null)
        {
            _settingsStore = settingsStore ?? new ModernSettingsStore();
            _registerNative = registerFunc ?? DefaultRegisterNative;
            _unregisterNative = unregisterFunc ?? DefaultUnregisterNative;

            ModernSettingsDocument doc = _settingsStore.Load();
            _bindings = CloneBindings(doc.Hotkeys);
        }

        public bool IsSuspended
        {
            get
            {
                lock (_lock)
                {
                    return _isSuspended;
                }
            }
        }

        public IReadOnlyList<HotkeyRegistrationFailure> GetLastRegistrationFailures()
        {
            lock (_lock)
            {
                return _lastRegistrationFailures.Select(f => f.Clone()).ToList();
            }
        }

        public static Dictionary<string, HotkeyBinding> CreateDefaultBindings()
        {
            return new Dictionary<string, HotkeyBinding>(StringComparer.OrdinalIgnoreCase)
            {
                {
                    ToggleBorderless,
                    new HotkeyBinding
                    {
                        Modifiers = MOD_WIN,
                        VirtualKey = 0x75, // F6
                        Display = FormatHotkeyDisplay(MOD_WIN, 0x75)
                    }
                },
                {
                    ToggleCursorClip,
                    new HotkeyBinding
                    {
                        Modifiers = 0,
                        VirtualKey = 0x91, // ScrollLock
                        Display = FormatHotkeyDisplay(0, 0x91)
                    }
                },
                {
                    ToggleMuteGame,
                    new HotkeyBinding
                    {
                        Modifiers = MOD_WIN,
                        VirtualKey = 0x91, // ScrollLock
                        Display = FormatHotkeyDisplay(MOD_WIN, 0x91)
                    }
                },
                {
                    TogglePauseEngine,
                    new HotkeyBinding
                    {
                        Modifiers = 0,
                        VirtualKey = 0,
                        Display = string.Empty
                    }
                },
                {
                    CycleMonitor,
                    new HotkeyBinding
                    {
                        Modifiers = 0,
                        VirtualKey = 0,
                        Display = string.Empty
                    }
                }
            };
        }

        public static bool IsModifierVirtualKey(uint vk)
        {
            return (vk >= 0x10 && vk <= 0x12) || // VK_SHIFT, VK_CONTROL, VK_MENU
                   (vk >= 0xA0 && vk <= 0xA5) || // L/R Shift, Ctrl, Alt
                   vk == 0x5B || vk == 0x5C;     // LWin, RWin
        }

        public static bool IsStandaloneAllowedVirtualKey(uint vk)
        {
            return (vk >= 0x70 && vk <= 0x7B) || // F1..F12
                   vk == 0x91 ||                 // ScrollLock
                   vk == 0x13 ||                 // Pause
                   vk == 0x2D ||                 // Insert
                   vk == 0x24 ||                 // Home
                   vk == 0x23;                   // End
        }

        public static bool ValidateBinding(uint modifiers, uint virtualKey, out string errorCode)
        {
            errorCode = null;
            if (virtualKey == 0)
            {
                return true; // Unbound / Clear
            }

            if (virtualKey > 0xFE || IsModifierVirtualKey(virtualKey))
            {
                errorCode = "invalid";
                return false;
            }

            uint mods = modifiers & MODIFIER_MASK;
            if (mods == 0 && !IsStandaloneAllowedVirtualKey(virtualKey))
            {
                errorCode = "invalid";
                return false;
            }

            return true;
        }

        public static string FormatHotkeyDisplay(uint modifiers, uint virtualKey)
        {
            if (virtualKey == 0)
            {
                return string.Empty;
            }

            var parts = new List<string>(5);
            uint mods = modifiers & MODIFIER_MASK;
            if ((mods & MOD_CONTROL) != 0) parts.Add("Ctrl");
            if ((mods & MOD_ALT) != 0) parts.Add("Alt");
            if ((mods & MOD_SHIFT) != 0) parts.Add("Shift");
            if ((mods & MOD_WIN) != 0) parts.Add("Win");
            parts.Add(FormatVirtualKeyName(virtualKey));
            return string.Join(" + ", parts);
        }

        public static string FormatVirtualKeyName(uint vk)
        {
            if (vk >= 0x70 && vk <= 0x87)
            {
                return "F" + (vk - 0x6F);
            }
            if (vk >= 0x30 && vk <= 0x39)
            {
                return ((char)vk).ToString();
            }
            if (vk >= 0x41 && vk <= 0x5A)
            {
                return ((char)vk).ToString();
            }
            if (vk >= 0x60 && vk <= 0x69)
            {
                return "Num" + (vk - 0x60);
            }

            switch (vk)
            {
                case 0x6A: return "Num*";
                case 0x6B: return "Num+";
                case 0x6D: return "Num-";
                case 0x6E: return "Num.";
                case 0x6F: return "Num/";
                case 0x91: return "ScrollLock";
                case 0x13: return "Pause";
                case 0x2D: return "Insert";
                case 0x24: return "Home";
                case 0x23: return "End";
                case 0x21: return "PageUp";
                case 0x22: return "PageDown";
                case 0x2E: return "Delete";
                case 0x20: return "Space";
                case 0x09: return "Tab";
                case 0x08: return "Backspace";
                case 0x0D: return "Enter";
                case 0x25: return "Left";
                case 0x26: return "Up";
                case 0x27: return "Right";
                case 0x28: return "Down";
                case 0xC0: return "`";
                case 0xBD: return "-";
                case 0xBB: return "=";
                case 0xDB: return "[";
                case 0xDD: return "]";
                case 0xDC: return "\\";
                case 0xBA: return ";";
                case 0xDE: return "'";
                case 0xBC: return ",";
                case 0xBE: return ".";
                case 0xBF: return "/";
                default: return $"0x{vk:X2}";
            }
        }

        public static string FindDuplicateAction(
            IDictionary<string, HotkeyBinding> bindings,
            string targetActionId,
            uint modifiers,
            uint virtualKey)
        {
            if (bindings == null || virtualKey == 0)
            {
                return null;
            }

            uint normMods = modifiers & MODIFIER_MASK;
            foreach (var kvp in bindings)
            {
                if (string.Equals(kvp.Key, targetActionId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                HotkeyBinding b = kvp.Value;
                if (b == null || !b.IsBound)
                {
                    continue;
                }

                if ((b.Modifiers & MODIFIER_MASK) == normMods && b.VirtualKey == virtualKey)
                {
                    return kvp.Key;
                }
            }

            return null;
        }

        public Dictionary<string, HotkeyBinding> GetBindingsSnapshot()
        {
            lock (_lock)
            {
                return CloneBindings(_bindings);
            }
        }

        public bool TryResolveAction(int hotkeyId, out string actionId)
        {
            return IdToAction.TryGetValue(hotkeyId, out actionId);
        }

        public void RegisterAll(IntPtr hwnd)
        {
            List<HotkeyRegistrationFailure> failures = null;
            lock (_lock)
            {
                if (_disposed)
                {
                    return;
                }

                _boundHwnd = hwnd;
                UnregisterAllLocked(hwnd);

                if (_isSuspended || hwnd == IntPtr.Zero)
                {
                    _lastRegistrationFailures = new List<HotkeyRegistrationFailure>();
                    return;
                }

                failures = RegisterRemainingLocked(excludeActionId: null);
                _lastRegistrationFailures = failures;
            }

            NotifyFailuresIfAny(failures);
        }

        public void UnregisterAll(IntPtr hwnd = default)
        {
            lock (_lock)
            {
                IntPtr target = hwnd != IntPtr.Zero ? hwnd : _boundHwnd;
                if (target != IntPtr.Zero)
                {
                    UnregisterAllLocked(target);
                }
            }
        }

        public void Suspend(IntPtr hwnd)
        {
            lock (_lock)
            {
                if (_disposed)
                {
                    return;
                }

                if (hwnd != IntPtr.Zero)
                {
                    _boundHwnd = hwnd;
                }

                _isSuspended = true;
                if (_boundHwnd != IntPtr.Zero)
                {
                    UnregisterAllLocked(_boundHwnd);
                }
            }
        }

        public void Resume(IntPtr hwnd)
        {
            List<HotkeyRegistrationFailure> failures = null;
            lock (_lock)
            {
                if (_disposed)
                {
                    return;
                }

                if (hwnd != IntPtr.Zero)
                {
                    _boundHwnd = hwnd;
                }

                failures = ResumeLocked();
                _lastRegistrationFailures = failures;
            }

            NotifyFailuresIfAny(failures);
        }

        public HotkeyUpdateResult UpdateBinding(IntPtr hwnd, string actionId, uint modifiers, uint virtualKey)
        {
            HotkeyUpdateResult result;
            List<HotkeyRegistrationFailure> asyncFailuresToNotify = null;

            lock (_lock)
            {
                if (string.IsNullOrWhiteSpace(actionId) || !ActionToId.TryGetValue(actionId, out int hotkeyId))
                {
                    return new HotkeyUpdateResult
                    {
                        Ok = false,
                        ErrorCode = "invalid",
                        Bindings = CloneBindings(_bindings)
                    };
                }

                if (hwnd != IntPtr.Zero)
                {
                    _boundHwnd = hwnd;
                }

                uint cleanMods = virtualKey == 0 ? 0 : (modifiers & MODIFIER_MASK);
                if (!ValidateBinding(cleanMods, virtualKey, out string validationError))
                {
                    List<HotkeyRegistrationFailure> resumeFailures = ResumeLocked();
                    _lastRegistrationFailures = resumeFailures;
                    asyncFailuresToNotify = resumeFailures;
                    result = new HotkeyUpdateResult
                    {
                        Ok = false,
                        ErrorCode = validationError,
                        Bindings = CloneBindings(_bindings),
                        Warnings = resumeFailures.Select(f => f.Clone()).ToList()
                    };
                }
                else
                {
                    string conflict = FindDuplicateAction(_bindings, actionId, cleanMods, virtualKey);
                    if (!string.IsNullOrEmpty(conflict))
                    {
                        List<HotkeyRegistrationFailure> resumeFailures = ResumeLocked();
                        _lastRegistrationFailures = resumeFailures;
                        asyncFailuresToNotify = resumeFailures;
                        result = new HotkeyUpdateResult
                        {
                            Ok = false,
                            ErrorCode = "duplicate",
                            ConflictingAction = conflict,
                            Bindings = CloneBindings(_bindings),
                            Warnings = resumeFailures.Select(f => f.Clone()).ToList()
                        };
                    }
                    else
                    {
                        result = ApplyCandidateBindingLocked(actionId, hotkeyId, cleanMods, virtualKey, out asyncFailuresToNotify);
                    }
                }
            }

            NotifyFailuresIfAny(asyncFailuresToNotify);
            return result;
        }

        private HotkeyUpdateResult ApplyCandidateBindingLocked(
            string actionId,
            int hotkeyId,
            uint cleanMods,
            uint virtualKey,
            out List<HotkeyRegistrationFailure> failuresToNotify)
        {
            HotkeyBinding previous = _bindings.TryGetValue(actionId, out var prev) ? prev.Clone() : new HotkeyBinding();
            var candidate = new HotkeyBinding
            {
                Modifiers = cleanMods,
                VirtualKey = virtualKey,
                Display = FormatHotkeyDisplay(cleanMods, virtualKey)
            };

            _isSuspended = false;
            var allFailures = new List<HotkeyRegistrationFailure>();
            if (_boundHwnd != IntPtr.Zero)
            {
                _unregisterNative(_boundHwnd, hotkeyId);
                if (candidate.IsBound)
                {
                    if (!_registerNative(_boundHwnd, hotkeyId, cleanMods | MOD_NOREPEAT, candidate.VirtualKey, out int winErr))
                    {
                        // Roll back previous binding on host
                        if (previous.IsBound &&
                            !_registerNative(_boundHwnd, hotkeyId, (previous.Modifiers & MODIFIER_MASK) | MOD_NOREPEAT, previous.VirtualKey, out int rollbackErr))
                        {
                            allFailures.Add(CreateFailure(actionId, rollbackErr));
                        }

                        allFailures.AddRange(RegisterRemainingLocked(excludeActionId: actionId));
                        _lastRegistrationFailures = allFailures;
                        failuresToNotify = allFailures;

                        return new HotkeyUpdateResult
                        {
                            Ok = false,
                            ErrorCode = MapWin32ErrorCode(winErr),
                            Bindings = CloneBindings(_bindings),
                            Warnings = allFailures.Select(f => f.Clone()).ToList()
                        };
                    }
                }

                allFailures.AddRange(RegisterRemainingLocked(excludeActionId: actionId));
            }

            _bindings[actionId] = candidate;
            PersistBindingsLocked();
            _lastRegistrationFailures = allFailures;
            failuresToNotify = allFailures;

            return new HotkeyUpdateResult
            {
                Ok = true,
                Bindings = CloneBindings(_bindings),
                Warnings = allFailures.Select(f => f.Clone()).ToList()
            };
        }

        public HotkeyUpdateResult ResetDefaults(IntPtr hwnd)
        {
            HotkeyUpdateResult result;
            List<HotkeyRegistrationFailure> failures;

            lock (_lock)
            {
                if (hwnd != IntPtr.Zero)
                {
                    _boundHwnd = hwnd;
                }

                _isSuspended = false;
                _bindings = CreateDefaultBindings();
                failures = new List<HotkeyRegistrationFailure>();

                if (_boundHwnd != IntPtr.Zero)
                {
                    UnregisterAllLocked(_boundHwnd);
                    failures = RegisterRemainingLocked(excludeActionId: null);
                }

                _lastRegistrationFailures = failures;
                PersistBindingsLocked();

                result = new HotkeyUpdateResult
                {
                    Ok = true,
                    Bindings = CloneBindings(_bindings),
                    Warnings = failures.Select(f => f.Clone()).ToList()
                };
            }

            NotifyFailuresIfAny(failures);
            return result;
        }

        private List<HotkeyRegistrationFailure> ResumeLocked()
        {
            _isSuspended = false;
            if (_boundHwnd == IntPtr.Zero)
            {
                return new List<HotkeyRegistrationFailure>();
            }

            UnregisterAllLocked(_boundHwnd);
            return RegisterRemainingLocked(excludeActionId: null);
        }

        private List<HotkeyRegistrationFailure> RegisterRemainingLocked(string excludeActionId)
        {
            var failures = new List<HotkeyRegistrationFailure>();
            if (_boundHwnd == IntPtr.Zero)
            {
                return failures;
            }

            foreach (string actionId in ActionOrder)
            {
                if (!string.IsNullOrEmpty(excludeActionId) &&
                    string.Equals(actionId, excludeActionId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (_bindings.TryGetValue(actionId, out HotkeyBinding binding) &&
                    binding != null &&
                    binding.IsBound &&
                    ActionToId.TryGetValue(actionId, out int id))
                {
                    uint mods = (binding.Modifiers & MODIFIER_MASK) | MOD_NOREPEAT;
                    if (!_registerNative(_boundHwnd, id, mods, binding.VirtualKey, out int winErr))
                    {
                        failures.Add(CreateFailure(actionId, winErr));
                    }
                }
            }

            return failures;
        }

        private static HotkeyRegistrationFailure CreateFailure(string actionId, int winErr)
        {
            string code = MapWin32ErrorCode(winErr);
            Trace.TraceWarning($"GlobalHotkeyService: RegisterHotKey failed for '{actionId}' (Win32 error {winErr}, code={code}).");
            return new HotkeyRegistrationFailure
            {
                ActionId = actionId,
                Win32Error = winErr,
                ErrorCode = code
            };
        }

        private static string MapWin32ErrorCode(int winErr)
        {
            return winErr == ERROR_HOTKEY_ALREADY_REGISTERED ? "alreadyRegistered" : "registrationFailed";
        }

        private void NotifyFailuresIfAny(List<HotkeyRegistrationFailure> failures)
        {
            if (failures == null || failures.Count == 0)
            {
                return;
            }

            RegistrationFailed?.Invoke(failures.Select(f => f.Clone()).ToList());
        }

        private void UnregisterAllLocked(IntPtr hwnd)
        {
            foreach (int id in IdToAction.Keys)
            {
                try
                {
                    _unregisterNative(hwnd, id);
                }
                catch
                {
                    // Ignored
                }
            }
        }

        private void PersistBindingsLocked()
        {
            Dictionary<string, HotkeyBinding> snapshot = CloneBindings(_bindings);
            _settingsStore.Update(doc =>
            {
                doc.Hotkeys = CloneBindings(snapshot);
            });
        }

        private static Dictionary<string, HotkeyBinding> CloneBindings(IDictionary<string, HotkeyBinding> source)
        {
            var result = new Dictionary<string, HotkeyBinding>(StringComparer.OrdinalIgnoreCase);
            foreach (string actionId in ActionOrder)
            {
                if (source != null && source.TryGetValue(actionId, out HotkeyBinding binding) && binding != null)
                {
                    result[actionId] = binding.Clone();
                }
                else
                {
                    result[actionId] = new HotkeyBinding();
                }
            }
            return result;
        }

        private static bool DefaultRegisterNative(IntPtr hWnd, int id, uint modifiers, uint vk, out int lastError)
        {
            bool ok = Native.RegisterHotKey(hWnd, id, unchecked((int)modifiers), unchecked((int)vk));
            lastError = ok ? 0 : Marshal.GetLastWin32Error();
            return ok;
        }

        private static bool DefaultUnregisterNative(IntPtr hWnd, int id)
        {
            return Native.UnregisterHotKey(hWnd, id);
        }

        public void Dispose()
        {
            lock (_lock)
            {
                if (_disposed)
                {
                    return;
                }
                _disposed = true;
                if (_boundHwnd != IntPtr.Zero)
                {
                    UnregisterAllLocked(_boundHwnd);
                }
            }
        }
    }
}
