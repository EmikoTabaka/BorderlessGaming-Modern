// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using BorderlessGaming.Forms;
using BorderlessGaming.Logic.Core;
using BorderlessGaming.Logic.Launchers;
using BorderlessGaming.Logic.Localization;
using BorderlessGaming.Logic.Models;
using BorderlessGaming.Logic.Serialization;
using BorderlessGaming.Logic.Steam;
using BorderlessGaming.Logic.System;
using BorderlessGaming.Logic.Updates;
using BorderlessGaming.Logic.Windows;
using BorderlessGaming.Logic.Windows.Audio;

namespace BorderlessGaming.Services
{
    public class BorderlessController : IDisposable
    {
        private readonly Form _hostForm;
        private readonly WinEventHookService _hookService;
        private readonly CursorClipService _cursorClipService;
        private readonly WasapiAudioService _audioService;
        private readonly ProcessWatcher _watcher;
        private readonly IDisplaySleepService _displaySleepService;
        private readonly ProcessPriorityService _priorityService;
        private readonly ISteamLibraryScannerService _steamScanner;
        private readonly IProfileSerializationService _profileSerializer;
        private readonly ModernSettingsStore _modernSettingsStore;
        private readonly GlobalHotkeyService _hotkeyService;
        private readonly IGitHubUpdateService _updateService;
        private readonly UnifiedGameLibraryService _unifiedLibraryService;
        private readonly LanguageCatalogService _languageCatalog;
        private sealed class ProcessMetaEntry
        {
            public string ExePath { get; init; } = string.Empty;
            public bool IsElevated { get; init; }
        }

        private readonly ConcurrentDictionary<int, bool> _elevationCache = new ConcurrentDictionary<int, bool>();
        private readonly ConcurrentDictionary<int, ProcessMetaEntry> _processMetaCache = new ConcurrentDictionary<int, ProcessMetaEntry>();
        private readonly ConcurrentDictionary<int, byte> _pendingMetaPids = new ConcurrentDictionary<int, byte>();
        private readonly ConcurrentDictionary<string, byte> _pendingIconKeys = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
        private readonly object _debounceLock = new object();
        private CancellationTokenSource _startupUpdateCts;
        private System.Threading.Timer _debounceTimer;
        private bool _started;
        private volatile bool _disposed;

        public event Action ProcessesChanged;
        public event Action ProfilesChanged;
        public event Action SettingsChanged;
        public event Action HotkeysNeedRebind;
        public event Action<string> LanguageChanged;
        public event Action<List<DiscoveredGameDto>> GameLibraryUpdated;
        public event Action<UpdateInfoDto> UpdateStatusChanged;

        public BorderlessController(
            Form hostForm,
            ISteamLibraryScannerService steamScanner = null,
            IProfileSerializationService profileSerializer = null,
            ModernSettingsStore modernSettingsStore = null,
            GlobalHotkeyService hotkeyService = null,
            IGitHubUpdateService updateService = null,
            UnifiedGameLibraryService unifiedLibraryService = null,
            IDisplaySleepService displaySleepService = null,
            ProcessPriorityService priorityService = null,
            LanguageCatalogService languageCatalog = null)
        {
            _hostForm = hostForm ?? throw new ArgumentNullException(nameof(hostForm));
            _hookService = new WinEventHookService(SynchronizationContext.Current);
            _cursorClipService = new CursorClipService(_hookService);
            _audioService = new WasapiAudioService(_hookService);
            _displaySleepService = displaySleepService ?? new DisplaySleepService(_hookService);
            _priorityService = priorityService ?? new ProcessPriorityService();
            _watcher = new ProcessWatcher(hostForm, _hookService, _cursorClipService, _audioService, _displaySleepService, _priorityService);
            _steamScanner = steamScanner ?? new SteamLibraryScannerService();
            _modernSettingsStore = modernSettingsStore ?? new ModernSettingsStore();
            _hotkeyService = hotkeyService ?? new GlobalHotkeyService(_modernSettingsStore);
            _updateService = updateService ?? new GitHubUpdateService(_modernSettingsStore);
            _unifiedLibraryService = unifiedLibraryService ?? CreateDefaultUnifiedLibraryService(_steamScanner);
            _languageCatalog = languageCatalog ?? new LanguageCatalogService();
            _languageCatalog.DiscoverLanguages();
            NativeStrings.Configure(_languageCatalog);
            CurrentLanguage = _languageCatalog.ResolveEffectiveLanguage(_modernSettingsStore.Load().Language);
            _profileSerializer = profileSerializer ?? new ProfileSerializationService(_languageCatalog, () => CurrentLanguage);
            _steamScanner.LibraryCacheUpdated += OnSteamLibraryCacheUpdated;
        }

        private static UnifiedGameLibraryService CreateDefaultUnifiedLibraryService(ISteamLibraryScannerService steamScanner)
        {
            IGameLauncherScanner steamLauncher = steamScanner as IGameLauncherScanner
                ?? new SteamScannerAdapter(steamScanner);

            var scanners = new IGameLauncherScanner[]
            {
                steamLauncher,
                new EpicGamesScannerService(),
                new GogGalaxyScannerService(),
                new XboxGamePassScannerService()
            };

            return new UnifiedGameLibraryService(scanners, extractIcons: true);
        }

        private sealed class SteamScannerAdapter : IGameLauncherScanner
        {
            private readonly ISteamLibraryScannerService _inner;

            public SteamScannerAdapter(ISteamLibraryScannerService inner)
            {
                _inner = inner;
            }

            public GameLauncher Launcher => GameLauncher.Steam;

            public async Task<IReadOnlyList<DiscoveredGame>> ScanAsync(
                bool forceRefresh = false,
                CancellationToken cancellationToken = default)
            {
                IReadOnlyList<SteamGameInfo> games = await _inner
                    .ScanInstalledGamesAsync(forceRefresh: forceRefresh, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                return SteamLibraryScannerService.ConvertToDiscoveredGames(games);
            }
        }

        public ProcessWatcher Watcher => _watcher;
        public IDisplaySleepService DisplaySleepService => _displaySleepService;
        public ProcessPriorityService PriorityService => _priorityService;
        public WinEventHookService HookService => _hookService;
        public CursorClipService CursorClipService => _cursorClipService;
        public WasapiAudioService AudioService => _audioService;
        public GlobalHotkeyService HotkeyService => _hotkeyService;
        public string CurrentLanguage { get; private set; }

        public bool AutoHandleFavorites
        {
            get => _watcher.AutoHandleFavorites;
            set
            {
                bool wasEnabled = _watcher.AutoHandleFavorites;
                _watcher.AutoHandleFavorites = value;
                SettingsChanged?.Invoke();
                if (!wasEnabled && value)
                {
                    _ = ApplyActiveFavoritesToRunningWindowsAsync();
                }
            }
        }

        public void Start()
        {
            if (_disposed || _started)
            {
                return;
            }
            _started = true;
            _hookService.Start();
            _watcher.Start(OnProcessChanged);
            ScheduleStartupUpdateCheck();
        }

        private void ScheduleStartupUpdateCheck()
        {
            _startupUpdateCts?.Cancel();
            _startupUpdateCts?.Dispose();
            _startupUpdateCts = new CancellationTokenSource();
            CancellationToken ct = _startupUpdateCts.Token;

            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
                    if (_disposed || ct.IsCancellationRequested)
                    {
                        return;
                    }

                    UpdateCheckResult result = await _updateService
                        .CheckForUpdatesAsync(force: false, cancellationToken: ct)
                        .ConfigureAwait(false);

                    if (!_disposed &&
                        !ct.IsCancellationRequested &&
                        result != null)
                    {
                        UpdateStatusChanged?.Invoke(GetUpdateInfo());
                    }
                }
                catch (OperationCanceledException)
                {
                    // Expected during shutdown
                }
                catch (Exception ex)
                {
                    DiagnosticLogger.LogWarning("BorderlessController", "Startup update check failed", ex);
                }
            }, ct);
        }

        private void OnProcessChanged(ProcessDetails pd, bool removed)
        {
            if (_disposed)
            {
                return;
            }

            if (removed && pd?.Proc != null)
            {
                try
                {
                    int removedPid = pd.Proc.Id;
                    _elevationCache.TryRemove(removedPid, out _);
                    _processMetaCache.TryRemove(removedPid, out _);
                    _pendingMetaPids.TryRemove(removedPid, out _);
                }
                catch (Exception ex)
                {
                    DiagnosticLogger.LogWarning("BorderlessController", "Failed evicting exited process cache entry", ex);
                }
            }

            ScheduleDebouncedProcessesChanged();
        }

        private void ScheduleDebouncedProcessesChanged()
        {
            lock (_debounceLock)
            {
                if (_disposed)
                {
                    return;
                }

                try
                {
                    _debounceTimer?.Dispose();
                    _debounceTimer = new System.Threading.Timer(_ =>
                    {
                        if (!_disposed)
                        {
                            ProcessesChanged?.Invoke();
                        }
                    }, null, 150, Timeout.Infinite);
                }
                catch (Exception ex)
                {
                    if (!_disposed)
                    {
                        DiagnosticLogger.LogWarning("BorderlessController", "Failed scheduling process debounce timer", ex);
                    }
                }
            }
        }

        public async Task RefreshProcessesAsync()
        {
            await _watcher.Refresh();
            ProcessesChanged?.Invoke();
        }

        public AppStateDto GetFullState()
        {
            return new AppStateDto
            {
                versionString = GetVersionString(),
                isAppElevated = Uac.Elevated,
                language = CurrentLanguage,
                languageLocale = GetLanguageLocale(CurrentLanguage),
                availableLanguages = GetAvailableLanguages(),
                translations = GetTranslations(CurrentLanguage),
                hotkeys = GetHotkeyDtos(),
                updateInfo = GetUpdateInfo(),
                enabledLaunchers = GetEnabledLaunchers(),
                processes = GetProcesses(),
                profiles = GetProfiles(),
                monitors = GetMonitors(),
                settings = GetSettings()
            };
        }

        public UpdateInfoDto GetUpdateInfo()
        {
            var doc = _modernSettingsStore.Load();
            UpdateCheckResult last = _updateService.LastResult;
            string currentVer = GitHubUpdateService.FormatVersion(_updateService.CurrentVersion);
            DateTime? checkedUtc = last?.CheckedAtUtc ?? doc.LastUpdateCheckUtc;

            return new UpdateInfoDto
            {
                currentVersion = string.IsNullOrEmpty(last?.CurrentVersion) ? currentVer : last.CurrentVersion,
                latestVersion = last?.LatestVersion ?? string.Empty,
                releaseUrl = last?.ReleaseUrl ?? string.Empty,
                lastUpdateCheckUtc = checkedUtc?.ToString("o") ?? string.Empty,
                status = (last?.Status ?? UpdateCheckStatus.NeverChecked).ToString(),
                isUpdateAvailable = last?.IsUpdateAvailable ?? false,
                checkForUpdatesAutomatically = doc.CheckForUpdatesAutomatically
            };
        }

        public async Task<UpdateInfoDto> CheckForUpdatesNowAsync()
        {
            await _updateService.CheckForUpdatesAsync(force: true).ConfigureAwait(false);
            UpdateInfoDto dto = GetUpdateInfo();
            UpdateStatusChanged?.Invoke(dto);
            return dto;
        }

        public UpdateInfoDto SetAutoUpdateCheck(bool enabled)
        {
            _updateService.SetAutoCheck(enabled);
            UpdateInfoDto dto = GetUpdateInfo();
            UpdateStatusChanged?.Invoke(dto);
            return dto;
        }

        public EnabledLaunchersDto GetEnabledLaunchers()
        {
            EnabledLaunchersSettings enabled = _modernSettingsStore.Load().EnabledLaunchers
                                              ?? new EnabledLaunchersSettings();
            return new EnabledLaunchersDto
            {
                steam = enabled.Steam,
                epicGames = enabled.EpicGames,
                gogGalaxy = enabled.GogGalaxy,
                xboxGamePass = enabled.XboxGamePass
            };
        }

        public EnabledLaunchersDto UpdateEnabledLaunchers(EnabledLaunchersDto dto)
        {
            if (dto != null)
            {
                _modernSettingsStore.Update(doc =>
                {
                    doc.EnabledLaunchers = new EnabledLaunchersSettings
                    {
                        Steam = dto.steam,
                        EpicGames = dto.epicGames,
                        GogGalaxy = dto.gogGalaxy,
                        XboxGamePass = dto.xboxGamePass
                    };
                });
            }

            return GetEnabledLaunchers();
        }

        public Dictionary<string, HotkeyBindingDto> GetHotkeyDtos()
        {
            return ToHotkeyDtoDictionary(_hotkeyService.GetBindingsSnapshot());
        }

        public static Dictionary<string, HotkeyBindingDto> ToHotkeyDtoDictionary(IDictionary<string, HotkeyBinding> bindings)
        {
            var result = new Dictionary<string, HotkeyBindingDto>(StringComparer.OrdinalIgnoreCase);
            if (bindings == null)
            {
                return result;
            }

            foreach (var kvp in bindings)
            {
                HotkeyBinding b = kvp.Value ?? new HotkeyBinding();
                result[kvp.Key] = new HotkeyBindingDto
                {
                    modifiers = b.Modifiers,
                    virtualKey = b.VirtualKey,
                    display = b.Display ?? string.Empty,
                    isBound = b.IsBound
                };
            }

            return result;
        }

        public List<LanguageInfoDto> GetAvailableLanguages()
        {
            return _languageCatalog.DiscoverLanguages()
                .Select(d => new LanguageInfoDto
                {
                    code = d.Code,
                    name = d.Name,
                    locale = d.Locale,
                    isUserOverride = d.IsUserOverride
                })
                .ToList();
        }

        public Dictionary<string, string> GetTranslations(string language)
        {
            return _languageCatalog.GetMergedTranslations(language);
        }

        public string GetLanguageLocale(string language)
        {
            return _languageCatalog.GetLanguageLocale(language);
        }

        public void SetLanguage(string language)
        {
            _languageCatalog.DiscoverLanguages();
            string effective = _languageCatalog.ResolveEffectiveLanguage(language);
            _modernSettingsStore.Update(doc =>
            {
                doc.Language = effective;
            });
            CurrentLanguage = effective;
            LanguageChanged?.Invoke(effective);
        }

        private string GetVersionString()
        {
            var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";
            return $"v{version} (x64)";
        }

        public List<ProcessItemDto> GetProcesses()
        {
            var list = new List<ProcessItemDto>();
            var snapshot = _watcher.GetSnapshot();
            foreach (var pd in snapshot)
            {
                if (pd == null || !pd.Manageable)
                {
                    continue;
                }

                try
                {
                    if (pd.ProcessHasExited)
                    {
                        continue;
                    }

                    IntPtr hwnd = pd.WindowHandle;
                    if (hwnd == IntPtr.Zero)
                    {
                        continue;
                    }

                    int pid = pd.Proc?.Id ?? 0;
                    string binaryName = pd.BinaryName;
                    string exePath = string.Empty;
                    bool isElevated = false;
                    bool hasMeta = false;
                    if (pid > 0 && _processMetaCache.TryGetValue(pid, out ProcessMetaEntry meta))
                    {
                        exePath = meta.ExePath;
                        isElevated = meta.IsElevated;
                        hasMeta = true;
                    }

                    string title = !string.IsNullOrWhiteSpace(pd.WindowTitle) ? pd.WindowTitle.Trim() : binaryName;
                    if (Config.Instance.AppSettings.ViewAllProcessDetails)
                    {
                        title = pd.ToString();
                    }

                    string iconUrl = IconHelper.VirtualIconHostPrefix + "default.png";
                    bool needIcon = false;
                    if (hasMeta)
                    {
                        IconHelper.TryGetCachedIconUrl(exePath, hwnd, out iconUrl, out needIcon);
                    }
                    else
                    {
                        needIcon = true;
                    }

                    if ((pid > 0 && !hasMeta) || needIcon)
                    {
                        ScheduleBackgroundProcessEnrichment(pid, hwnd, exePath, pid > 0 && !hasMeta, needIcon);
                    }

                    bool requiresAdmin = Uac.RequiresAdminElevation(Uac.Elevated, isElevated, pd.AccessDenied || pd.NoAccess);

                    list.Add(new ProcessItemDto
                    {
                        hwnd = hwnd.ToInt64().ToString(),
                        pid = pid,
                        title = title,
                        binaryName = binaryName,
                        exePath = !string.IsNullOrEmpty(exePath) ? exePath : binaryName,
                        iconUrl = iconUrl,
                        madeBorderless = pd.MadeBorderless,
                        isElevated = isElevated,
                        requiresAdmin = requiresAdmin
                    });
                }
                catch (Exception ex)
                {
                    if (!_disposed)
                    {
                        DiagnosticLogger.LogWarning("BorderlessController", "Skipped inaccessible process snapshot entry", ex);
                    }
                }
            }

            return list.OrderBy(p => p.title, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private void ScheduleBackgroundProcessEnrichment(
            int pid,
            IntPtr hwnd,
            string knownExePath,
            bool needMeta,
            bool needIcon)
        {
            if (_disposed)
            {
                return;
            }

            bool claimedMeta = needMeta && pid > 0 && _pendingMetaPids.TryAdd(pid, 1);
            string iconPendingKey = !string.IsNullOrWhiteSpace(knownExePath)
                ? IconHelper.ComputeIconKey(knownExePath, hwnd)
                : (hwnd != IntPtr.Zero ? $"pending_pid_{pid}_hwnd_{hwnd.ToInt64():x}" : string.Empty);

            bool claimedIcon = needIcon && !string.IsNullOrEmpty(iconPendingKey) && _pendingIconKeys.TryAdd(iconPendingKey, 1);
            if (!claimedMeta && !claimedIcon)
            {
                return;
            }

            _ = Task.Run(() =>
            {
                bool changed = false;
                try
                {
                    if (_disposed)
                    {
                        return;
                    }

                    string exePath = knownExePath;
                    if (claimedMeta)
                    {
                        exePath = IconHelper.GetExecutablePathByPid(pid);
                        bool elevated = Uac.IsProcessElevated(pid);
                        bool stillActive = !_disposed &&
                                           _pendingMetaPids.ContainsKey(pid) &&
                                           (!Uac.TryHasProcessExited(pid, out bool exited) || !exited) &&
                                           (hwnd == IntPtr.Zero || (Native.IsWindow(hwnd) && _watcher.FromHandle(hwnd) != null));
                        if (stillActive)
                        {
                            _elevationCache[pid] = elevated;
                            _processMetaCache[pid] = new ProcessMetaEntry
                            {
                                ExePath = exePath ?? string.Empty,
                                IsElevated = elevated
                            };
                            if (!string.IsNullOrEmpty(exePath) || elevated)
                            {
                                changed = true;
                            }
                        }
                        else
                        {
                            _elevationCache.TryRemove(pid, out _);
                            _processMetaCache.TryRemove(pid, out _);
                        }
                    }

                    if (claimedIcon && !_disposed)
                    {
                        string resolvedKey = IconHelper.ComputeIconKey(exePath, hwnd);
                        if (resolvedKey != "default" && !IconHelper.IsNegativelyCached(resolvedKey))
                        {
                            bool hadIconBefore = IconHelper.TryGetIconPngBytes(resolvedKey, out _);
                            string resolvedUrl = IconHelper.RegisterIconAndGetUrl(exePath, hwnd);
                            if (!hadIconBefore && !resolvedUrl.EndsWith("/default.png", StringComparison.OrdinalIgnoreCase))
                            {
                                changed = true;
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    if (!_disposed)
                    {
                        DiagnosticLogger.LogWarning("BorderlessController", $"Background process enrichment failed for PID {pid}", ex);
                    }
                }
                finally
                {
                    if (claimedMeta)
                    {
                        _pendingMetaPids.TryRemove(pid, out _);
                    }
                    if (claimedIcon)
                    {
                        _pendingIconKeys.TryRemove(iconPendingKey, out _);
                    }

                    if (changed && !_disposed)
                    {
                        ScheduleDebouncedProcessesChanged();
                    }
                }
            });
        }

        public List<MonitorDto> GetMonitors()
        {
            var monitors = new List<MonitorDto>();
            var physicalMonitors = DpiHelper.GetAllPhysicalMonitors();
            Rectangle superSize = Rectangle.Empty;

            foreach (var mon in physicalMonitors)
            {
                superSize = superSize.IsEmpty
                    ? mon.Bounds
                    : Tools.GetContainingRectangle(superSize, mon.Bounds);

                string cleanName = (mon.DeviceName ?? string.Empty).Replace(@"\\.\", string.Empty).Trim();
                string primaryTag = mon.IsPrimary ? NativeStrings.MonitorPrimaryTag(CurrentLanguage) : string.Empty;
                string scaleTag = mon.ScalePercent != 100 ? $" ({mon.ScalePercent}%)" : string.Empty;

                monitors.Add(new MonitorDto
                {
                    id = MakeMonitorId(mon.Bounds),
                    label = $"{cleanName}{primaryTag} — {mon.Bounds.Width}×{mon.Bounds.Height}{scaleTag}"
                });
            }

            if (physicalMonitors.Count > 1)
            {
                monitors.Add(new MonitorDto
                {
                    id = MakeMonitorId(superSize),
                    label = $"{NativeStrings.MonitorSuperSizeLabel(CurrentLanguage)} — {superSize.Width}×{superSize.Height}"
                });
            }

            return monitors;
        }

        private static string MakeMonitorId(Rectangle rect)
        {
            return $"{rect.X},{rect.Y},{rect.Width},{rect.Height}";
        }

        private static string MakeMonitorId(PRectangle rect)
        {
            if (rect == null || rect.Width <= 0 || rect.Height <= 0)
            {
                return string.Empty;
            }
            return $"{rect.X},{rect.Y},{rect.Width},{rect.Height}";
        }

        private static PRectangle ParseMonitorId(string monitorId)
        {
            if (string.IsNullOrWhiteSpace(monitorId))
            {
                return null;
            }
            var parts = monitorId.Split(',');
            if (parts.Length == 4 &&
                int.TryParse(parts[0], out int x) &&
                int.TryParse(parts[1], out int y) &&
                int.TryParse(parts[2], out int w) &&
                int.TryParse(parts[3], out int h) &&
                w > 0 && h > 0)
            {
                return new PRectangle { X = x, Y = y, Width = w, Height = h };
            }
            return null;
        }

        public List<ProfileDto> GetProfiles()
        {
            lock (Config.SyncRoot)
            {
                return Config.Instance.Favorites.Select(ToDto).ToList();
            }
        }

        private static ProfileDto ToDto(Favorite fav)
        {
            string sizeMode;
            if (fav.Size == FavoriteSize.NoChange)
            {
                sizeMode = "NoChange";
            }
            else if (fav.Size == FavoriteSize.SpecificSize)
            {
                sizeMode = "Custom";
            }
            else
            {
                sizeMode = fav.ShouldMaximize ? "FullScreen" : "FullScreenNoMax";
            }

            string targetMonitorId = MakeMonitorId(fav.FavScreen);
            bool useCurrentMonitor = string.IsNullOrEmpty(targetMonitorId);

            int delaySeconds = fav.DelaySeconds > 0
                ? Math.Min(120, fav.DelaySeconds)
                : (fav.DelayBorderless ? 10 : 0);

            if (string.IsNullOrWhiteSpace(fav.Id))
            {
                fav.Id = Guid.NewGuid().ToString("N");
            }

            return new ProfileDto
            {
                key = fav.Id,
                displayName = !string.IsNullOrWhiteSpace(fav.DisplayName) ? fav.DisplayName : fav.SearchText,
                searchText = fav.SearchText ?? string.Empty,
                matchType = fav.Type.ToString(),
                isEnabled = fav.IsEnabled,
                borderlessMode = fav.BorderlessMode,
                sizeMode = sizeMode,
                useCurrentMonitor = useCurrentMonitor,
                targetMonitorId = targetMonitorId,
                posX = fav.PositionX,
                posY = fav.PositionY,
                posW = fav.PositionW,
                posH = fav.PositionH,
                offsetL = fav.OffsetL,
                offsetT = fav.OffsetT,
                offsetR = fav.OffsetR,
                offsetB = fav.OffsetB,
                removeMenus = fav.RemoveMenus,
                topMost = fav.TopMost,
                hideWindowsTaskbar = fav.HideWindowsTaskbar,
                hideMouseCursor = fav.HideMouseCursor,
                clipCursor = fav.ClipCursor,
                muteInBackground = fav.MuteInBackground,
                preventDisplaySleep = fav.PreventDisplaySleep,
                processPriority = ProcessPriorityService.NormalizePriority(fav.ProcessPriority),
                delaySeconds = delaySeconds
            };
        }

        public AppSettingsDto GetSettings()
        {
            lock (Config.SyncRoot)
            {
                var s = Config.Instance.AppSettings;
                return new AppSettingsDto
                {
                    runOnStartup = s.RunOnStartup,
                    startMinimized = s.StartMinimized,
                    closeToTray = s.CloseToTray,
                    hideBalloonTips = s.HideBalloonTips,
                    slowWindowDetection = s.SlowWindowDetection,
                    viewAllProcessDetails = s.ViewAllProcessDetails,
                    autoHandleFavorites = _watcher.AutoHandleFavorites
                };
            }
        }

        private ProcessDetails FindProcessByHwnd(string hwndStr)
        {
            if (string.IsNullOrWhiteSpace(hwndStr) || !long.TryParse(hwndStr, out long raw))
            {
                return null;
            }
            var hWnd = new IntPtr(raw);
            return _watcher.FromHandle(hWnd);
        }

        public bool DoesWindowRequireAdmin(string hwndStr)
        {
            var pd = FindProcessByHwnd(hwndStr);
            if (pd == null)
            {
                return false;
            }

            int pid = pd.Proc?.Id ?? 0;
            bool isElevated = false;
            if (pid > 0)
            {
                if (_processMetaCache.TryGetValue(pid, out ProcessMetaEntry meta))
                {
                    isElevated = meta.IsElevated;
                }
                else if (!pd.ProcessHasExited)
                {
                    isElevated = _elevationCache.GetOrAdd(pid, p => Uac.IsProcessElevated(p));
                }
            }
            return Uac.RequiresAdminElevation(Uac.Elevated, isElevated, pd.AccessDenied || pd.NoAccess);
        }

        public async Task<bool> MakeBorderlessAsync(string hwndStr, string monitorId = null)
        {
            var pd = FindProcessByHwnd(hwndStr);
            if (pd == null)
            {
                await _watcher.Refresh();
                pd = FindProcessByHwnd(hwndStr);
            }
            if (pd == null || !pd.Manageable)
            {
                return false;
            }

            if (!string.IsNullOrWhiteSpace(monitorId))
            {
                var rect = ParseMonitorId(monitorId);
                if (rect != null)
                {
                    await _watcher.RemoveBorder_ToSpecificRect(pd, PRectangle.ToRectangle(rect), null, true);
                    ProcessesChanged?.Invoke();
                    return !pd.AccessDenied;
                }
            }

            await _watcher.RemoveBorder(pd, null, true);
            ProcessesChanged?.Invoke();
            return !pd.AccessDenied;
        }

        public async Task ToggleWindowBorderlessAsync(IntPtr hwnd)
        {
            if (_disposed || hwnd == IntPtr.Zero || hwnd == _hostForm.Handle || IsSystemDesktopOrTrayWindow(hwnd))
            {
                return;
            }

            var pd = _watcher.FromHandle(hwnd);
            if (pd == null)
            {
                await _watcher.Refresh();
                pd = _watcher.FromHandle(hwnd);
                if (pd == null)
                {
                    return;
                }
            }

            if (pd.MadeBorderless)
            {
                _cursorClipService.UnregisterProfileTarget(pd.WindowHandle);
                Manipulation.RestoreWindow(pd);
            }
            else
            {
                await _watcher.RemoveBorder(pd, overrideTimeout: true);
            }

            ProcessesChanged?.Invoke();
        }

        public bool RestoreWindow(string hwndStr)
        {
            var pd = FindProcessByHwnd(hwndStr);
            if (pd == null || !pd.Manageable)
            {
                return false;
            }

            _cursorClipService.UnregisterProfileTarget(pd.WindowHandle);
            Manipulation.RestoreWindow(pd);
            ProcessesChanged?.Invoke();
            return !pd.AccessDenied;
        }

        public bool SetWindowTitle(string hwndStr, string newTitle)
        {
            var pd = FindProcessByHwnd(hwndStr);
            if (pd == null || !pd.Manageable || newTitle == null)
            {
                return false;
            }

            if (!Native.SetWindowText(pd.WindowHandle, newTitle))
            {
                int lastErr = Marshal.GetLastWin32Error();
                if (Uac.IsAccessDenied(lastErr))
                {
                    pd.AccessDenied = true;
                    pd.NoAccess = true;
                }
                return false;
            }

            pd.WindowTitle = newTitle;
            ProcessesChanged?.Invoke();
            return true;
        }

        public async Task<bool> HideProcessAsync(string hwndStr)
        {
            var pd = FindProcessByHwnd(hwndStr);
            if (pd == null || !pd.Manageable)
            {
                return false;
            }

            Config.Instance.ExcludeProcess(pd.BinaryName.Trim().ToLower());
            await RefreshProcessesAsync();
            return true;
        }

        public async Task<ProfileDto> CreateProfileAsync(string hwndStr, string matchType, string customPattern = null)
        {
            var pd = FindProcessByHwnd(hwndStr);
            if (pd == null || !pd.Manageable)
            {
                return null;
            }

            FavoriteType parsedType = FavoriteType.Process;
            if (!string.IsNullOrWhiteSpace(matchType) && !TryParseMatchTypeStrict(matchType, out parsedType))
            {
                throw new ArgumentException($"Invalid matchType: '{matchType}'.", nameof(matchType));
            }

            string searchText;
            if (parsedType == FavoriteType.Regex)
            {
                searchText = !string.IsNullOrWhiteSpace(customPattern) ? customPattern.Trim() : pd.WindowTitle;
                if (!string.IsNullOrWhiteSpace(searchText))
                {
                    ValidateRegexPattern(searchText);
                }
            }
            else if (parsedType == FavoriteType.Title)
            {
                searchText = !string.IsNullOrWhiteSpace(pd.WindowTitle) ? pd.WindowTitle : pd.BinaryName;
            }
            else
            {
                searchText = pd.BinaryName;
            }

            if (string.IsNullOrWhiteSpace(searchText))
            {
                return null;
            }

            Favorite favorite;
            lock (Config.SyncRoot)
            {
                var existing = Config.Instance.Favorites.FirstOrDefault(
                    f => f != null &&
                         f.Type == parsedType &&
                         string.Equals(f.SearchText, searchText, StringComparison.OrdinalIgnoreCase));
                if (existing != null)
                {
                    ProfilesChanged?.Invoke();
                    return ToDto(existing);
                }

                string displayName = !string.IsNullOrWhiteSpace(pd.WindowTitle)
                    ? pd.WindowTitle.Trim()
                    : pd.BinaryName;

                favorite = new Favorite
                {
                    Type = parsedType,
                    SearchText = searchText,
                    DisplayName = displayName,
                    IsEnabled = true,
                    BorderlessMode = true,
                    Size = FavoriteSize.FullScreen,
                    ShouldMaximize = true,
                    DelayBorderless = false,
                    DelaySeconds = 7,
                    PreventDisplaySleep = true,
                    ProcessPriority = ProcessPriorityService.PriorityNormal,
                    IsRunning = true,
                    RunningId = pd.Proc?.Id ?? 0
                };

                Config.Instance.Favorites.Add(favorite);
                Config.Save();
            }
            ProfilesChanged?.Invoke();

            if (_watcher.AutoHandleFavorites && favorite.IsEnabled)
            {
                await _watcher.ApplyProfileToWindowAsync(pd, favorite, respectDelay: false);
                ProcessesChanged?.Invoke();
            }

            lock (Config.SyncRoot)
            {
                return ToDto(favorite);
            }
        }

        public async Task<ProfileDto> UpdateProfileAsync(
            string originalSearchText,
            string originalMatchType,
            ProfileDto dto,
            string key = null)
        {
            if (dto == null)
            {
                return null;
            }

            string effectiveKey = !string.IsNullOrWhiteSpace(key) ? key : dto.key;
            FavoriteType? requestedType = null;
            if (!string.IsNullOrWhiteSpace(dto.matchType))
            {
                if (!TryParseMatchTypeStrict(dto.matchType, out FavoriteType parsedNewType))
                {
                    throw new ArgumentException($"Invalid matchType: '{dto.matchType}'.", nameof(dto.matchType));
                }
                requestedType = parsedNewType;
            }

            if (dto.searchText != null && string.IsNullOrWhiteSpace(dto.searchText))
            {
                throw new ArgumentException("Match target cannot be empty.", nameof(dto.searchText));
            }

            Favorite fav;
            Favorite oldMatcher;
            bool oldHideTaskbar;
            bool oldHideMouseCursor;
            int prevRunningId;
            bool matcherChanged;
            List<Favorite> activeFavoritesSnapshot;

            lock (Config.SyncRoot)
            {
                fav = FindFavoriteLocked(effectiveKey, originalSearchText, originalMatchType);
                if (fav == null)
                {
                    return null;
                }

                oldMatcher = new Favorite
                {
                    Type = fav.Type,
                    SearchText = fav.SearchText
                };
                oldHideTaskbar = fav.HideWindowsTaskbar;
                oldHideMouseCursor = fav.HideMouseCursor;
                prevRunningId = fav.RunningId;

                FavoriteType nextType = requestedType ?? fav.Type;
                string nextSearchText = dto.searchText != null ? dto.searchText.Trim() : fav.SearchText;

                if (nextType == FavoriteType.Regex)
                {
                    ValidateRegexPattern(nextSearchText);
                }

                matcherChanged = nextType != oldMatcher.Type ||
                                 !string.Equals(nextSearchText, oldMatcher.SearchText, StringComparison.OrdinalIgnoreCase);

                if (matcherChanged)
                {
                    bool duplicateExists = Config.Instance.Favorites.Any(f =>
                        f != null &&
                        !ReferenceEquals(f, fav) &&
                        f.Type == nextType &&
                        string.Equals(f.SearchText, nextSearchText, StringComparison.OrdinalIgnoreCase));
                    if (duplicateExists)
                    {
                        throw new InvalidOperationException(
                            $"A profile for '{nextSearchText}' ({nextType}) already exists.");
                    }
                }

                fav.DisplayName = dto.displayName != null ? dto.displayName.Trim() : fav.DisplayName;
                if (string.IsNullOrWhiteSpace(fav.DisplayName))
                {
                    fav.DisplayName = nextSearchText;
                }
                fav.SearchText = nextSearchText;
                fav.Type = nextType;

                fav.IsEnabled = dto.isEnabled;
                fav.BorderlessMode = dto.borderlessMode;

                switch (dto.sizeMode)
                {
                    case "NoChange":
                        fav.Size = FavoriteSize.NoChange;
                        fav.ShouldMaximize = false;
                        break;
                    case "Custom":
                        fav.Size = FavoriteSize.SpecificSize;
                        fav.ShouldMaximize = false;
                        break;
                    case "FullScreenNoMax":
                        fav.Size = FavoriteSize.FullScreen;
                        fav.ShouldMaximize = false;
                        break;
                    default:
                        fav.Size = FavoriteSize.FullScreen;
                        fav.ShouldMaximize = true;
                        break;
                }

                fav.PositionX = dto.posX;
                fav.PositionY = dto.posY;
                fav.PositionW = Math.Max(0, dto.posW);
                fav.PositionH = Math.Max(0, dto.posH);
                fav.OffsetL = dto.offsetL;
                fav.OffsetT = dto.offsetT;
                fav.OffsetR = dto.offsetR;
                fav.OffsetB = dto.offsetB;

                fav.FavScreen = dto.useCurrentMonitor ? null : ParseMonitorId(dto.targetMonitorId);

                fav.RemoveMenus = dto.removeMenus;
                fav.TopMost = dto.topMost;
                fav.HideWindowsTaskbar = dto.hideWindowsTaskbar;
                fav.HideMouseCursor = dto.hideMouseCursor;
                fav.ClipCursor = dto.clipCursor;
                fav.MuteInBackground = dto.muteInBackground;
                fav.PreventDisplaySleep = dto.preventDisplaySleep;
                fav.ProcessPriority = ProcessPriorityService.NormalizePriority(dto.processPriority);
                fav.DelaySeconds = Math.Clamp(dto.delaySeconds, 0, 120);
                fav.DelayBorderless = fav.DelaySeconds > 0;

                if (!fav.IsEnabled)
                {
                    fav.IsRunning = false;
                    fav.RunningId = 0;
                }

                Config.Save();
                activeFavoritesSnapshot = Config.Instance.Favorites.Where(f => f != null && f.IsEnabled).ToList();
            }

            IReadOnlyList<ProcessDetails> processSnapshot = _watcher.GetSnapshot();
            bool desktopStateChanged = false;
            bool matchedAnyNewWindow = false;

            // Unwind side effects on windows that matched the previous matcher when disabled or renamed
            if (!fav.IsEnabled || matcherChanged)
            {
                foreach (var pd in processSnapshot)
                {
                    if (pd == null || pd.ProcessHasExited || !oldMatcher.Matches(pd))
                    {
                        continue;
                    }

                    bool stillMatchesCurrent = fav.IsEnabled && fav.Matches(pd);
                    if (stillMatchesCurrent)
                    {
                        continue;
                    }

                    bool matchedByOther = activeFavoritesSnapshot.Any(other =>
                        !ReferenceEquals(other, fav) && other.Matches(pd));
                    if (!matchedByOther)
                    {
                        RestoreAndUnregisterWindow(pd);
                    }
                }

                if (prevRunningId > 0)
                {
                    bool pidOwnedByAnyActive = activeFavoritesSnapshot.Any(activeFav =>
                        processSnapshot.Any(p => p != null && !p.ProcessHasExited && (p.Proc?.Id ?? 0) == prevRunningId && activeFav.Matches(p)));
                    if (!pidOwnedByAnyActive)
                    {
                        _audioService.UnregisterProcess(prevRunningId);
                        _priorityService.RestorePriority(prevRunningId);
                    }
                }
            }

            if (oldHideTaskbar && (!fav.IsEnabled || !fav.HideWindowsTaskbar || matcherChanged))
            {
                bool keepTaskbarHidden = activeFavoritesSnapshot.Any(f =>
                    f.HideWindowsTaskbar &&
                    processSnapshot.Any(p => p != null && !p.ProcessHasExited && f.Matches(p)));
                if (!keepTaskbarHidden && Manipulation.WindowsTaskbarIsHidden)
                {
                    Manipulation.ToggleWindowsTaskbarVisibility(Boolstate.True);
                    desktopStateChanged = true;
                }
            }

            if (oldHideMouseCursor && (!fav.IsEnabled || !fav.HideMouseCursor || matcherChanged))
            {
                bool keepMouseHidden = activeFavoritesSnapshot.Any(f =>
                    f.HideMouseCursor &&
                    processSnapshot.Any(p => p != null && !p.ProcessHasExited && f.Matches(p)));
                if (!keepMouseHidden && Manipulation.MouseCursorIsHidden)
                {
                    Manipulation.ToggleMouseCursorVisibility(_hostForm, Boolstate.True);
                    desktopStateChanged = true;
                }
            }

            if (fav.IsEnabled)
            {
                foreach (var pd in processSnapshot)
                {
                    if (pd != null && !pd.ProcessHasExited && fav.Matches(pd))
                    {
                        matchedAnyNewWindow = true;
                        if (!fav.BorderlessMode && pd.MadeBorderless)
                        {
                            Manipulation.RestoreWindow(pd);
                        }
                        pd.MadeBorderlessAttempts = 0;
                        await _watcher.ApplyProfileToWindowAsync(pd, fav, respectDelay: false);
                    }
                }

                if (matcherChanged && !matchedAnyNewWindow)
                {
                    lock (Config.SyncRoot)
                    {
                        fav.IsRunning = false;
                        fav.RunningId = 0;
                    }
                }
            }

            ProfilesChanged?.Invoke();
            ProcessesChanged?.Invoke();
            if (desktopStateChanged)
            {
                SettingsChanged?.Invoke();
            }

            lock (Config.SyncRoot)
            {
                return ToDto(fav);
            }
        }

        public bool DeleteProfile(string searchText, string matchType, string key = null)
        {
            Favorite fav;
            List<Favorite> remainingActive;
            lock (Config.SyncRoot)
            {
                fav = FindFavoriteLocked(key, searchText, matchType);
                if (fav == null)
                {
                    return false;
                }

                Config.Instance.Favorites.Remove(fav);
                Config.Save();
                remainingActive = Config.Instance.Favorites.Where(f => f != null && f.IsEnabled).ToList();
            }

            IReadOnlyList<ProcessDetails> processSnapshot = _watcher.GetSnapshot();
            foreach (var pd in processSnapshot)
            {
                if (pd != null && !pd.ProcessHasExited && fav.Matches(pd))
                {
                    bool matchedByRemaining = remainingActive.Any(other => other.Matches(pd));
                    if (!matchedByRemaining)
                    {
                        RestoreAndUnregisterWindow(pd);
                    }
                }
            }

            if (fav.RunningId > 0)
            {
                bool pidOwnedByRemaining = remainingActive.Any(activeFav =>
                    processSnapshot.Any(p => p != null && !p.ProcessHasExited && (p.Proc?.Id ?? 0) == fav.RunningId && activeFav.Matches(p)));
                if (!pidOwnedByRemaining)
                {
                    _audioService.UnregisterProcess(fav.RunningId);
                    _priorityService.RestorePriority(fav.RunningId);
                }
            }

            bool desktopStateChanged = false;
            if (fav.HideWindowsTaskbar && Manipulation.WindowsTaskbarIsHidden)
            {
                bool keepTaskbarHidden = remainingActive.Any(f =>
                    f.HideWindowsTaskbar &&
                    processSnapshot.Any(p => p != null && !p.ProcessHasExited && f.Matches(p)));
                if (!keepTaskbarHidden)
                {
                    Manipulation.ToggleWindowsTaskbarVisibility(Boolstate.True);
                    desktopStateChanged = true;
                }
            }

            if (fav.HideMouseCursor && Manipulation.MouseCursorIsHidden)
            {
                bool keepMouseHidden = remainingActive.Any(f =>
                    f.HideMouseCursor &&
                    processSnapshot.Any(p => p != null && !p.ProcessHasExited && f.Matches(p)));
                if (!keepMouseHidden)
                {
                    Manipulation.ToggleMouseCursorVisibility(_hostForm, Boolstate.True);
                    desktopStateChanged = true;
                }
            }

            ProfilesChanged?.Invoke();
            ProcessesChanged?.Invoke();
            if (desktopStateChanged)
            {
                SettingsChanged?.Invoke();
            }
            return true;
        }

        public async Task<ProfileDto> SelectDesktopAreaAsync(string searchText, string matchType, string key = null)
        {
            Favorite fav;
            lock (Config.SyncRoot)
            {
                fav = FindFavoriteLocked(key, searchText, matchType);
            }
            if (fav == null)
            {
                return null;
            }

            using (var frmSelectArea = new ScreenRegionSelectorForm(CurrentLanguage))
            {
                if (frmSelectArea.ShowDialog(_hostForm) != DialogResult.OK)
                {
                    lock (Config.SyncRoot)
                    {
                        return ToDto(fav);
                    }
                }

                lock (Config.SyncRoot)
                {
#pragma warning disable 1690
                    fav.PositionX = frmSelectArea.CurrentTopLeft.X;
                    fav.PositionY = frmSelectArea.CurrentTopLeft.Y;
                    fav.PositionW = Math.Max(0, frmSelectArea.CurrentBottomRight.X - frmSelectArea.CurrentTopLeft.X);
                    fav.PositionH = Math.Max(0, frmSelectArea.CurrentBottomRight.Y - frmSelectArea.CurrentTopLeft.Y);
#pragma warning restore 1690
                    if (fav.PositionW > 0 && fav.PositionH > 0)
                    {
                        fav.Size = FavoriteSize.SpecificSize;
                        fav.ShouldMaximize = false;
                    }
                    else
                    {
                        fav.Size = FavoriteSize.FullScreen;
                    }
                    Config.Save();
                }
            }

            foreach (var pd in _watcher.GetSnapshot())
            {
                if (pd != null && !pd.ProcessHasExited && fav.Matches(pd) && fav.IsEnabled && fav.BorderlessMode)
                {
                    pd.MadeBorderlessAttempts = 0;
                    await _watcher.ApplyProfileToWindowAsync(pd, fav, respectDelay: false);
                }
            }

            ProfilesChanged?.Invoke();
            lock (Config.SyncRoot)
            {
                return ToDto(fav);
            }
        }

        private void RestoreAndUnregisterWindow(ProcessDetails pd)
        {
            IntPtr hwnd = pd.WindowHandle;
            _watcher.ClearAppliedState(hwnd);
            _cursorClipService.UnregisterProfileTarget(hwnd);
            _audioService.UnregisterTarget(hwnd);
            _displaySleepService.UnregisterTarget(hwnd);
            if (pd.Proc != null)
            {
                _priorityService.RestorePriority(pd.Proc);
            }
            if (pd.MadeBorderless)
            {
                Manipulation.RestoreWindow(pd);
            }
        }

        private static Favorite FindFavoriteLocked(string key, string searchText, string matchType)
        {
            if (!string.IsNullOrWhiteSpace(key))
            {
                Favorite byId = Config.Instance.Favorites.FirstOrDefault(f =>
                    f != null && string.Equals(f.Id, key, StringComparison.OrdinalIgnoreCase));
                if (byId != null)
                {
                    return byId;
                }

                // Legacy fallback when caller passes "{Type}:{SearchText}" without separate searchText/matchType
                if (string.IsNullOrWhiteSpace(searchText))
                {
                    int sepIdx = key.IndexOf(':');
                    if (sepIdx > 0)
                    {
                        string legacyType = key.Substring(0, sepIdx);
                        string legacySearch = key.Substring(sepIdx + 1);
                        if (TryParseMatchTypeStrict(legacyType, out FavoriteType parsedLegacyType))
                        {
                            return Config.Instance.Favorites.FirstOrDefault(f =>
                                f != null &&
                                f.Type == parsedLegacyType &&
                                string.Equals(f.SearchText, legacySearch, StringComparison.OrdinalIgnoreCase));
                        }
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(searchText))
            {
                return null;
            }

            if (!string.IsNullOrWhiteSpace(matchType))
            {
                if (!TryParseMatchTypeStrict(matchType, out FavoriteType parsedType))
                {
                    return null;
                }

                return Config.Instance.Favorites.FirstOrDefault(f =>
                           f != null &&
                           f.Type == parsedType &&
                           string.Equals(f.SearchText, searchText, StringComparison.Ordinal))
                       ?? Config.Instance.Favorites.FirstOrDefault(f =>
                           f != null &&
                           f.Type == parsedType &&
                           string.Equals(f.SearchText, searchText, StringComparison.OrdinalIgnoreCase));
            }

            return Config.Instance.Favorites.FirstOrDefault(f =>
                       f != null && string.Equals(f.SearchText, searchText, StringComparison.Ordinal))
                   ?? Config.Instance.Favorites.FirstOrDefault(f =>
                       f != null && string.Equals(f.SearchText, searchText, StringComparison.OrdinalIgnoreCase));
        }

        private static void ValidateRegexPattern(string pattern)
        {
            if (string.IsNullOrWhiteSpace(pattern))
            {
                throw new ArgumentException("Regular expression pattern cannot be empty.");
            }

            try
            {
                _ = new Regex(pattern, RegexOptions.None, TimeSpan.FromMilliseconds(100));
            }
            catch (ArgumentException ex)
            {
                throw new ArgumentException($"Invalid regular expression '{pattern}': {ex.Message}", ex);
            }
        }

        public async Task<List<DiscoveredGameDto>> ScanUnifiedLibraryAsync(bool forceRefresh = false)
        {
            EnabledLaunchersSettings enabled = _modernSettingsStore.Load().EnabledLaunchers;
            IReadOnlyList<DiscoveredGame> games = await _unifiedLibraryService
                .ScanAllAsync(enabled, forceRefresh)
                .ConfigureAwait(false);
            return MapDiscoveredGames(games);
        }

        private void OnSteamLibraryCacheUpdated(IReadOnlyList<SteamGameInfo> games)
        {
            if (_disposed || GameLibraryUpdated == null)
            {
                return;
            }
            _ = Task.Run(async () =>
            {
                try
                {
                    List<DiscoveredGameDto> refreshed = await ScanUnifiedLibraryAsync(forceRefresh: false).ConfigureAwait(false);
                    if (!_disposed)
                    {
                        GameLibraryUpdated?.Invoke(refreshed);
                    }
                }
                catch (Exception ex)
                {
                    DiagnosticLogger.LogWarning("BorderlessController", "Failed refreshing game library after Steam cache update", ex);
                }
            });
        }

        private List<DiscoveredGameDto> MapDiscoveredGames(IReadOnlyList<DiscoveredGame> games)
        {
            List<Favorite> favorites;
            lock (Config.SyncRoot)
            {
                favorites = Config.Instance.Favorites.ToList();
            }

            return (games ?? Array.Empty<DiscoveredGame>()).Select(g =>
            {
                string exeName = !string.IsNullOrWhiteSpace(g.ExecutablePath)
                    ? Path.GetFileName(g.ExecutablePath)
                    : string.Empty;
                string primaryBase = !string.IsNullOrWhiteSpace(exeName)
                    ? Path.GetFileNameWithoutExtension(exeName)
                    : string.Empty;

                bool hasProfile = favorites.Any(f =>
                    (g.Launcher == GameLauncher.Steam &&
                     int.TryParse(g.AppId, out int steamAppId) &&
                     steamAppId > 0 &&
                     f.SteamAppId == steamAppId) ||
                    (!string.IsNullOrWhiteSpace(g.ExecutablePath) &&
                     !string.IsNullOrWhiteSpace(f.ExecutablePath) &&
                     string.Equals(f.ExecutablePath, g.ExecutablePath, StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrEmpty(primaryBase) &&
                     f.Type == FavoriteType.Process &&
                     string.Equals(f.SearchText, primaryBase, StringComparison.OrdinalIgnoreCase)) ||
                    string.Equals(f.DisplayName, g.Title, StringComparison.OrdinalIgnoreCase));

                string iconUrl = IconHelper.RegisterIconBytesAndGetUrl(g.ExecutablePath, g.IconBytes);
                string launcherKey = g.Launcher.ToString();
                string stableId = $"{launcherKey}:{(string.IsNullOrWhiteSpace(g.AppId) ? g.Title : g.AppId)}";

                return new DiscoveredGameDto
                {
                    id = stableId,
                    appId = g.AppId ?? string.Empty,
                    title = g.Title ?? string.Empty,
                    launcher = launcherKey,
                    executablePath = g.ExecutablePath ?? string.Empty,
                    executableName = exeName,
                    executableCandidates = (g.ExecutableCandidates ?? new List<SteamExecutableCandidate>())
                        .Select(c => new SteamExecutableCandidateDto
                        {
                            path = c.Path,
                            fileName = c.FileName
                        }).ToList(),
                    iconUrl = iconUrl,
                    hasProfile = hasProfile
                };
            }).ToList();
        }

        public async Task<ProfileDto> CreateProfileFromDiscoveredGameAsync(
            string launcher,
            string appId,
            string title,
            string executablePath)
        {
            int numericAppId = 0;
            if (string.Equals(launcher, nameof(GameLauncher.Steam), StringComparison.OrdinalIgnoreCase))
            {
                int.TryParse(appId, out numericAppId);
            }

            return await CreateProfileForLauncherGameAsync(numericAppId, title, executablePath).ConfigureAwait(false);
        }

        private async Task<ProfileDto> CreateProfileForLauncherGameAsync(int appId, string title, string executablePath)
        {
            string searchText = !string.IsNullOrWhiteSpace(executablePath)
                ? Path.GetFileNameWithoutExtension(executablePath)
                : (title ?? string.Empty).Trim();

            if (string.IsNullOrWhiteSpace(searchText))
            {
                return null;
            }

            Favorite favorite;
            lock (Config.SyncRoot)
            {
                var existing = Config.Instance.Favorites.FirstOrDefault(f =>
                    f != null &&
                    ((appId > 0 && f.SteamAppId == appId) ||
                     (f.Type == FavoriteType.Process && string.Equals(f.SearchText, searchText, StringComparison.OrdinalIgnoreCase))));

                if (existing != null)
                {
                    if (existing.SteamAppId <= 0 && appId > 0)
                    {
                        existing.SteamAppId = appId;
                    }
                    if (!string.IsNullOrWhiteSpace(executablePath))
                    {
                        existing.ExecutablePath = executablePath;
                    }
                    Config.Save();
                    ProfilesChanged?.Invoke();
                    return ToDto(existing);
                }

                favorite = new Favorite
                {
                    Type = FavoriteType.Process,
                    SearchText = searchText,
                    DisplayName = !string.IsNullOrWhiteSpace(title) ? title.Trim() : searchText,
                    SteamAppId = appId,
                    ExecutablePath = executablePath ?? string.Empty,
                    IsEnabled = true,
                    BorderlessMode = true,
                    Size = FavoriteSize.FullScreen,
                    ShouldMaximize = true,
                    DelayBorderless = false,
                    DelaySeconds = 7,
                    PreventDisplaySleep = true,
                    ProcessPriority = ProcessPriorityService.PriorityNormal
                };

                Config.Instance.Favorites.Add(favorite);
                Config.Save();
            }
            ProfilesChanged?.Invoke();

            if (_watcher.AutoHandleFavorites && favorite.IsEnabled)
            {
                foreach (var pd in _watcher.GetSnapshot())
                {
                    if (pd != null && !pd.ProcessHasExited && favorite.Matches(pd))
                    {
                        await _watcher.ApplyProfileToWindowAsync(pd, favorite, respectDelay: false);
                    }
                }
                ProcessesChanged?.Invoke();
            }

            lock (Config.SyncRoot)
            {
                return ToDto(favorite);
            }
        }

        public PickImportFilesResponseDto PickImportProfileFiles()
        {
            var response = new PickImportFilesResponseDto
            {
                files = new List<PickImportFileDto>(),
                errors = new List<string>()
            };

            using (var dlg = new OpenFileDialog
            {
                Title = NativeStrings.ImportDialogTitle(CurrentLanguage),
                Filter = NativeStrings.ImportDialogFilter(CurrentLanguage),
                Multiselect = true
            })
            {
                if (dlg.ShowDialog(_hostForm) != DialogResult.OK)
                {
                    response.cancelled = true;
                    return response;
                }

                foreach (var file in dlg.FileNames)
                {
                    try
                    {
                        var fileInfo = new FileInfo(file);
                        if (fileInfo.Length > ProfileSerializationService.MaxImportFileBytes)
                        {
                            throw new InvalidOperationException(
                                $"File size ({fileInfo.Length} bytes) exceeds the {ProfileSerializationService.MaxImportFileBytes / (1024 * 1024)} MB limit.");
                        }

                        string content = File.ReadAllText(file, global::System.Text.Encoding.UTF8);
                        response.files.Add(new PickImportFileDto
                        {
                            name = Path.GetFileName(file),
                            json = content
                        });
                    }
                    catch (Exception ex)
                    {
                        string template = _languageCatalog.GetString(
                            CurrentLanguage,
                            "profileErrors.fileReadFailed",
                            "Failed to read profile file: {error}");
                        response.errors.Add(template.Replace("{error}", $"{Path.GetFileName(file)}: {ex.Message}"));
                    }
                }
            }

            return response;
        }

        public ProfileImportResponseDto ImportProfilesFromJson(string json, string resolution = null)
        {
            var response = new ProfileImportResponseDto
            {
                profiles = GetProfiles(),
                errors = new List<string>(),
                warnings = new List<string>(),
                conflictNames = new List<string>()
            };

            ProfileImportResult importResult = _profileSerializer.ImportFromJson(json);
            if (importResult.Errors.Count > 0)
            {
                response.errors.AddRange(importResult.Errors);
            }
            if (importResult.Warnings.Count > 0)
            {
                response.warnings.AddRange(importResult.Warnings);
            }

            if (!importResult.Success)
            {
                return response;
            }

            response.candidateCount = importResult.Profiles.Count;

            int totalApplied;
            lock (Config.SyncRoot)
            {
                var conflictNames = new List<string>();
                var seenInBundle = new List<Favorite>();
                foreach (var importedFav in importResult.Profiles)
                {
                    if (importedFav == null)
                    {
                        continue;
                    }

                    bool matchesExisting = Config.Instance.Favorites.Any(f => IsProfileConflict(f, importedFav));
                    bool matchesEarlierInBundle = seenInBundle.Any(f => IsProfileConflict(f, importedFav));
                    if (matchesExisting || matchesEarlierInBundle)
                    {
                        string display = !string.IsNullOrWhiteSpace(importedFav.DisplayName)
                            ? importedFav.DisplayName
                            : importedFav.SearchText;
                        if (!string.IsNullOrWhiteSpace(display) &&
                            !conflictNames.Contains(display, StringComparer.OrdinalIgnoreCase))
                        {
                            conflictNames.Add(display);
                        }
                    }

                    seenInBundle.Add(importedFav);
                }

                if ((string.IsNullOrWhiteSpace(resolution) ||
                     string.Equals(resolution, "Preview", StringComparison.OrdinalIgnoreCase)) &&
                    conflictNames.Count > 0)
                {
                    response.hasConflicts = true;
                    response.conflictNames = conflictNames;
                    return response;
                }

                ProfileConflictResolution parsedResolution = ProfileConflictResolution.Overwrite;
                if (!string.IsNullOrWhiteSpace(resolution) &&
                    !string.Equals(resolution, "Preview", StringComparison.OrdinalIgnoreCase) &&
                    Enum.TryParse(resolution, true, out ProfileConflictResolution parsed))
                {
                    parsedResolution = parsed;
                }

                ProfileMergeResult mergeResult = _profileSerializer.MergeImportedProfiles(
                    Config.Instance.Favorites,
                    importResult.Profiles,
                    parsedResolution);
                totalApplied = mergeResult.TotalApplied;

                if (totalApplied > 0)
                {
                    Config.Save();
                }
            }

            if (totalApplied > 0)
            {
                ProfilesChanged?.Invoke();
                if (_watcher.AutoHandleFavorites)
                {
                    _ = ApplyActiveFavoritesToRunningWindowsAsync();
                }
            }

            response.importedCount = totalApplied;
            response.profiles = GetProfiles();
            return response;
        }

        private static bool IsProfileConflict(Favorite a, Favorite b)
        {
            if (a == null || b == null)
            {
                return false;
            }

            return (b.SteamAppId > 0 && a.SteamAppId == b.SteamAppId) ||
                   (string.Equals(a.SearchText, b.SearchText, StringComparison.OrdinalIgnoreCase) &&
                    a.Type == b.Type);
        }

        private async Task ApplyActiveFavoritesToRunningWindowsAsync()
        {
            if (_disposed || !_watcher.AutoHandleFavorites)
            {
                return;
            }

            try
            {
                List<Favorite> enabledFavorites;
                lock (Config.SyncRoot)
                {
                    enabledFavorites = Config.Instance.Favorites
                        .Where(f => f != null && f.IsEnabled)
                        .ToList();
                }

                if (enabledFavorites.Count == 0)
                {
                    return;
                }

                bool appliedAny = false;
                foreach (var pd in _watcher.GetSnapshot())
                {
                    if (_disposed || !_watcher.AutoHandleFavorites)
                    {
                        break;
                    }

                    if (pd == null || pd.ProcessHasExited || !pd.Manageable)
                    {
                        continue;
                    }

                    Favorite match = enabledFavorites.FirstOrDefault(f => f.Matches(pd));
                    if (match != null)
                    {
                        pd.MadeBorderlessAttempts = 0;
                        await _watcher.ApplyProfileToWindowAsync(pd, match, respectDelay: false);
                        appliedAny = true;
                    }
                }

                if (appliedAny && !_disposed)
                {
                    ProcessesChanged?.Invoke();
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("ApplyActiveFavoritesToRunningWindowsAsync failed: " + ex.Message);
            }
        }

        public async Task<bool> CycleForegroundMonitorAsync()
        {
            if (_disposed)
            {
                return false;
            }

            IntPtr hwnd = Native.GetForegroundWindow();
            if (hwnd == IntPtr.Zero || hwnd == _hostForm.Handle || !Native.IsWindow(hwnd))
            {
                return false;
            }

            if (IsSystemDesktopOrTrayWindow(hwnd))
            {
                return false;
            }

            List<PhysicalMonitorInfo> monitors = DpiHelper.GetAllPhysicalMonitors();
            if (monitors.Count < 2)
            {
                return false;
            }

            Rectangle currentRect = DpiHelper.GetPhysicalWindowRect(hwnd);
            PhysicalMonitorInfo nextMonitor = DpiHelper.GetNextMonitorForWindowRect(currentRect, monitors);
            if (nextMonitor == null)
            {
                return false;
            }

            var pd = _watcher.FromHandle(hwnd);
            if (pd == null)
            {
                await _watcher.Refresh();
                pd = _watcher.FromHandle(hwnd);
            }

            Favorite matchingFav = null;
            lock (Config.SyncRoot)
            {
                if (pd != null)
                {
                    matchingFav = Config.Instance.Favorites.FirstOrDefault(f => f != null && f.Matches(pd));
                }
                else
                {
                    string title = Native.GetWindowTitle(hwnd);
                    matchingFav = Config.Instance.Favorites.FirstOrDefault(f => f != null && f.Matches(string.Empty, title));
                }
            }

            int offsetL = matchingFav?.OffsetL ?? 0;
            int offsetT = matchingFav?.OffsetT ?? 0;
            int offsetR = matchingFav?.OffsetR ?? 0;
            int offsetB = matchingFav?.OffsetB ?? 0;
            Rectangle targetRect = DpiHelper.ComputeBorderlessTargetRect(nextMonitor.Bounds, offsetL, offsetT, offsetR, offsetB);

            WindowStyleFlags currentStyle = Native.GetWindowLong(hwnd, WindowLongIndex.Style);
            if ((currentStyle & WindowStyleFlags.Maximize) != 0)
            {
                Native.ShowWindow(hwnd, WindowShowStyle.Restore);
            }

            if (pd != null && !pd.MadeBorderless)
            {
                await Manipulation.MakeWindowBorderless(
                    pd,
                    _hostForm,
                    hwnd,
                    nextMonitor.Bounds,
                    matchingFav ?? Favorite.FromWindow(pd));
                if (pd.AccessDenied)
                {
                    return false;
                }
            }
            else
            {
                bool positioned = await ApplyMixedDpiWindowPosAsync(hwnd, targetRect);
                if (!positioned)
                {
                    return false;
                }

                bool hasNonZeroOffsets = offsetL != 0 || offsetT != 0 || offsetR != 0 || offsetB != 0;
                if (matchingFav?.ShouldMaximize == true && !hasNonZeroOffsets)
                {
                    Native.ShowWindow(hwnd, WindowShowStyle.Maximize);
                }
            }

            if (_cursorClipService.CurrentClippedWindow == hwnd)
            {
                _cursorClipService.ReevaluateFocus(hwnd);
            }

            if (matchingFav != null)
            {
                lock (Config.SyncRoot)
                {
                    matchingFav.FavScreen = new PRectangle
                    {
                        X = nextMonitor.Bounds.X,
                        Y = nextMonitor.Bounds.Y,
                        Width = nextMonitor.Bounds.Width,
                        Height = nextMonitor.Bounds.Height
                    };
                    if (matchingFav.Size == FavoriteSize.NoChange || matchingFav.Size == FavoriteSize.SpecificSize)
                    {
                        matchingFav.Size = FavoriteSize.FullScreen;
                    }
                    Config.Save();
                }
                ProfilesChanged?.Invoke();
            }

            ProcessesChanged?.Invoke();
            return true;
        }

        private static async Task<bool> ApplyMixedDpiWindowPosAsync(IntPtr hwnd, Rectangle targetRect)
        {
            if (hwnd == IntPtr.Zero || !Native.IsWindow(hwnd))
            {
                return false;
            }

            uint currentDpi = DpiHelper.GetWindowDpi(hwnd);
            var targetCenter = new Point(
                targetRect.X + (targetRect.Width / 2),
                targetRect.Y + (targetRect.Height / 2));
            uint targetDpi = DpiHelper.GetMonitorDpiAtPoint(targetCenter);

            if (currentDpi != targetDpi)
            {
                bool firstOk = Native.SetWindowPos(
                    hwnd,
                    IntPtr.Zero,
                    targetRect.X,
                    targetRect.Y,
                    targetRect.Width,
                    targetRect.Height,
                    SetWindowPosFlags.ShowWindow |
                    SetWindowPosFlags.NoZOrder |
                    SetWindowPosFlags.NoOwnerZOrder |
                    SetWindowPosFlags.NoSendChanging);
                if (!firstOk)
                {
                    return false;
                }

                await Task.Delay(50).ConfigureAwait(false);
                if (!Native.IsWindow(hwnd))
                {
                    return false;
                }
            }

            return Native.SetWindowPos(
                hwnd,
                IntPtr.Zero,
                targetRect.X,
                targetRect.Y,
                targetRect.Width,
                targetRect.Height,
                SetWindowPosFlags.FrameChanged |
                SetWindowPosFlags.ShowWindow |
                SetWindowPosFlags.NoZOrder |
                SetWindowPosFlags.NoOwnerZOrder |
                SetWindowPosFlags.NoSendChanging);
        }

        public bool ExportProfileInteractive(string searchText, string matchType, string key = null)
        {
            string safeName;
            string exportedJson;
            lock (Config.SyncRoot)
            {
                Favorite fav = FindFavoriteLocked(key, searchText, matchType);
                if (fav == null)
                {
                    return false;
                }

                string rawName = !string.IsNullOrWhiteSpace(fav.DisplayName) ? fav.DisplayName : fav.SearchText;
                safeName = string.Join("_", (rawName ?? "profile").Split(Path.GetInvalidFileNameChars()));
                exportedJson = _profileSerializer.ExportSingleProfile(fav);
            }

            using (var dlg = new SaveFileDialog
            {
                Title = NativeStrings.ExportSingleDialogTitle(CurrentLanguage),
                Filter = NativeStrings.ExportSingleDialogFilter(CurrentLanguage),
                FileName = $"{safeName}.json"
            })
            {
                if (dlg.ShowDialog(_hostForm) != DialogResult.OK)
                {
                    return false;
                }

                WriteFileAtomically(dlg.FileName, exportedJson);
                return true;
            }
        }

        private static void WriteFileAtomically(string filePath, string content)
        {
            string dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string tempPath = filePath + ".tmp." + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllText(tempPath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                File.Move(tempPath, filePath, overwrite: true);
            }
            finally
            {
                try
                {
                    if (File.Exists(tempPath))
                    {
                        File.Delete(tempPath);
                    }
                }
                catch (Exception ex)
                {
                    DiagnosticLogger.LogWarning("BorderlessController", $"Failed deleting temp export file '{tempPath}'", ex);
                }
            }
        }

        public bool ExportAllProfilesInteractive()
        {
            using (var dlg = new SaveFileDialog
            {
                Title = NativeStrings.ExportAllDialogTitle(CurrentLanguage),
                Filter = NativeStrings.ExportAllDialogFilter(CurrentLanguage),
                FileName = "BorderlessGaming_Profiles.json"
            })
            {
                if (dlg.ShowDialog(_hostForm) != DialogResult.OK)
                {
                    return false;
                }

                List<Favorite> snapshot;
                lock (Config.SyncRoot)
                {
                    snapshot = Config.Instance.Favorites.ToList();
                }

                _profileSerializer.ExportProfileBundleToFile(snapshot, dlg.FileName);
                return true;
            }
        }

        public AppSettingsDto UpdateSettings(AppSettingsDto dto)
        {
            if (dto == null)
            {
                return GetSettings();
            }

            bool runOnStartupChanged;
            bool runOnStartupTarget;
            bool wasAutoHandle = _watcher.AutoHandleFavorites;

            lock (Config.SyncRoot)
            {
                var s = Config.Instance.AppSettings;
                runOnStartupChanged = s.RunOnStartup != dto.runOnStartup;
                runOnStartupTarget = dto.runOnStartup;

                s.RunOnStartup = dto.runOnStartup;
                s.StartMinimized = dto.startMinimized;
                s.CloseToTray = dto.closeToTray;
                s.HideBalloonTips = dto.hideBalloonTips;
                s.SlowWindowDetection = dto.slowWindowDetection;
                s.ViewAllProcessDetails = dto.viewAllProcessDetails;
                _watcher.AutoHandleFavorites = dto.autoHandleFavorites;

                Config.Save();
            }

            if (runOnStartupChanged)
            {
                AutoStart.Setup(runOnStartupTarget, "--silent --minimize");
            }

            HotkeysNeedRebind?.Invoke();
            SettingsChanged?.Invoke();

            if (!wasAutoHandle && dto.autoHandleFavorites)
            {
                _ = ApplyActiveFavoritesToRunningWindowsAsync();
            }

            return GetSettings();
        }

        public async Task ResetHiddenProcessesAsync()
        {
            Config.Instance.ResetHiddenProcesses();
            await RefreshProcessesAsync();
        }

        public void OpenDataFolder()
        {
            try
            {
                using (Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppEnvironment.DataPath}\"")))
                {
                }
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogWarning("BorderlessController", "Failed opening data folder in Explorer", ex);
            }
        }

        public void OpenLanguagesFolder()
        {
            try
            {
                string dir = _languageCatalog.UserLanguagesDirectory;
                if (!string.IsNullOrWhiteSpace(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
                {
                    dir = _languageCatalog.BuiltInLanguagesDirectory;
                }

                if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
                {
                    using (Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"")))
                    {
                    }
                }
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogWarning("BorderlessController", "Failed opening languages folder in Explorer", ex);
            }
        }

        public bool ToggleTaskbarVisibility()
        {
            Manipulation.ToggleWindowsTaskbarVisibility();
            SettingsChanged?.Invoke();
            return Manipulation.WindowsTaskbarIsHidden;
        }

        public bool ToggleMouseCursorVisibility()
        {
            Manipulation.ToggleMouseCursorVisibility(_hostForm);
            SettingsChanged?.Invoke();
            return Manipulation.MouseCursorIsHidden;
        }

        public bool ToggleActiveWindowCursorClip()
        {
            var hWnd = Native.GetForegroundWindow();
            if (hWnd == IntPtr.Zero || hWnd == _hostForm.Handle || IsSystemDesktopOrTrayWindow(hWnd))
            {
                return false;
            }
            return _cursorClipService.ToggleManualClip(hWnd);
        }

        public bool ToggleForegroundProcessMute()
        {
            IntPtr hWnd = Native.GetForegroundWindow();
            if (hWnd == IntPtr.Zero || hWnd == _hostForm.Handle || IsSystemDesktopOrTrayWindow(hWnd))
            {
                return false;
            }

            Native.GetWindowThreadProcessId(hWnd, out uint rawPid);
            int pid = unchecked((int)rawPid);
            if (pid <= 0)
            {
                return false;
            }

            if (_audioService.IsProcessMuted(pid))
            {
                _audioService.UnmuteProcess(pid);
                return false;
            }

            _audioService.MuteProcess(pid);
            return true;
        }

        public static bool IsSystemDesktopOrTrayWindow(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero)
            {
                return true;
            }

            string clsName = Native.GetWindowClassName(hwnd);
            return string.Equals(clsName, "Progman", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(clsName, "WorkerW", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(clsName, "Shell_TrayWnd", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(clsName, "Shell_SecondaryTrayWnd", StringComparison.OrdinalIgnoreCase);
        }

        public void OpenExternalLink(string url)
        {
            if (string.IsNullOrWhiteSpace(url))
            {
                return;
            }
            if (Uri.TryCreate(url, UriKind.Absolute, out Uri parsed) &&
                (parsed.Scheme == Uri.UriSchemeHttp || parsed.Scheme == Uri.UriSchemeHttps))
            {
                Tools.GotoSite(parsed.AbsoluteUri);
            }
        }

        public void OpenBundledDocument(string docId)
        {
            string fileName;
            string fallbackUrl;
            if (string.Equals(docId, "license", StringComparison.OrdinalIgnoreCase))
            {
                fileName = "LICENSE";
                fallbackUrl = "https://github.com/EmikoTabaka/BorderlessGaming-Modern/blob/main/LICENSE";
            }
            else if (string.Equals(docId, "notices", StringComparison.OrdinalIgnoreCase))
            {
                fileName = "THIRD_PARTY_NOTICES.md";
                fallbackUrl = "https://github.com/EmikoTabaka/BorderlessGaming-Modern/blob/main/THIRD_PARTY_NOTICES.md";
            }
            else
            {
                return;
            }

            try
            {
                string localPath = Path.Combine(AppContext.BaseDirectory, fileName);
                if (File.Exists(localPath))
                {
                    using (Process.Start(new ProcessStartInfo("notepad.exe", $"\"{localPath}\"")
                    {
                        UseShellExecute = false
                    }))
                    {
                    }
                    return;
                }
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogWarning("BorderlessController", $"Failed opening local document {fileName} in Notepad", ex);
            }

            Tools.GotoSite(fallbackUrl);
        }

        private static bool TryParseMatchTypeStrict(string matchType, out FavoriteType parsed)
        {
            parsed = FavoriteType.Process;
            if (string.IsNullOrWhiteSpace(matchType))
            {
                return false;
            }

            string trimmed = matchType.Trim();
            if (int.TryParse(trimmed, out _))
            {
                return false;
            }

            return Enum.TryParse(trimmed, true, out parsed) && Enum.IsDefined(typeof(FavoriteType), parsed);
        }

        private static void SafeDispose(Action disposeAction)
        {
            try
            {
                disposeAction();
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogWarning("BorderlessController", "Component disposal threw an exception", ex);
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;

            try
            {
                _startupUpdateCts?.Cancel();
                _startupUpdateCts?.Dispose();
                _startupUpdateCts = null;
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogWarning("BorderlessController", "Startup update token cleanup failed", ex);
            }

            lock (_debounceLock)
            {
                _debounceTimer?.Dispose();
                _debounceTimer = null;
            }

            _steamScanner.LibraryCacheUpdated -= OnSteamLibraryCacheUpdated;
            SafeDispose(() => _steamScanner.Dispose());
            SafeDispose(() => _hotkeyService.Dispose());
            SafeDispose(() => _watcher.Dispose());
            SafeDispose(() => _priorityService.Dispose());
            SafeDispose(() => _displaySleepService.Dispose());
            SafeDispose(() => _audioService.Dispose());
            SafeDispose(() => _cursorClipService.Dispose());
            SafeDispose(() => _hookService.Dispose());
            _elevationCache.Clear();
            _processMetaCache.Clear();
            _pendingMetaPids.Clear();
            _pendingIconKeys.Clear();
        }
    }
}
