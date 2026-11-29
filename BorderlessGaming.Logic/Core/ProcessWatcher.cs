// Copyright (c) AndrewMD5; Modified in 2026 by EmikoTabaka — Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using BorderlessGaming.Logic.Models;
using BorderlessGaming.Logic.Windows;
using BorderlessGaming.Logic.Windows.Audio;

namespace BorderlessGaming.Logic.Core
{
    public class ProcessWatcher : IDisposable
    {
        private sealed class PendingDelayEntry
        {
            public CancellationTokenSource Cts { get; set; }
            public Favorite Profile { get; set; }
        }

        private readonly Form _form;
        private readonly WinEventHookService _hookService;
        private readonly CursorClipService _cursorClipService;
        private readonly WasapiAudioService _audioService;
        private readonly IDisplaySleepService _displaySleepService;
        private readonly ProcessPriorityService _priorityService;
        private readonly int _ownProcessId;
        private readonly object _processesLock = new object();
        private readonly object _delayLock = new object();
        private readonly ConcurrentDictionary<IntPtr, PendingDelayEntry> _pendingDelays =
            new ConcurrentDictionary<IntPtr, PendingDelayEntry>();
        private readonly ConcurrentDictionary<IntPtr, bool> _appliedProfileWindows =
            new ConcurrentDictionary<IntPtr, bool>();
        private readonly ConcurrentDictionary<IntPtr, byte> _inFlightWindowEvents =
            new ConcurrentDictionary<IntPtr, byte>();

        private Action<ProcessDetails, bool> _callback;
        private volatile bool _autoHandleFavorites = true;
        private bool _started;
        private volatile bool _disposed;

        public List<ProcessDetails> Processes { get; }

        public bool AutoHandleFavorites
        {
            get => _autoHandleFavorites;
            set
            {
                if (_autoHandleFavorites == value)
                {
                    return;
                }
                _autoHandleFavorites = value;
                if (_displaySleepService != null)
                {
                    _displaySleepService.IsPaused = !value;
                }
                if (!value)
                {
                    CancelAllPendingDelays();
                    _priorityService?.RestoreAll();
                }
            }
        }

        public ProcessWatcher(
            Form form,
            WinEventHookService hookService = null,
            CursorClipService cursorClipService = null,
            WasapiAudioService audioService = null,
            IDisplaySleepService displaySleepService = null,
            ProcessPriorityService priorityService = null)
        {
            _form = form;
            _hookService = hookService;
            _cursorClipService = cursorClipService;
            _audioService = audioService;
            _displaySleepService = displaySleepService;
            _priorityService = priorityService;
            _ownProcessId = Environment.ProcessId;
            _autoHandleFavorites = true;
            Processes = new List<ProcessDetails>();
        }

        public ProcessDetails FromHandle(IntPtr hCurrentActiveWindow)
        {
            if (hCurrentActiveWindow == IntPtr.Zero)
            {
                return null;
            }

            List<ProcessDetails> snapshot;
            lock (_processesLock)
            {
                ProcessDetails cached = Processes.FirstOrDefault(pd => pd.CachedWindowHandle == hCurrentActiveWindow);
                if (cached != null)
                {
                    return cached;
                }

                snapshot = Processes.ToList();
            }

            return snapshot.FirstOrDefault(pd => pd.WindowHandle == hCurrentActiveWindow);
        }

        public List<ProcessDetails> GetSnapshot()
        {
            lock (_processesLock)
            {
                return Processes.ToList();
            }
        }

        public async void Start(Action<ProcessDetails, bool> callback)
        {
            if (_disposed || _started)
            {
                return;
            }
            _started = true;
            _callback = callback;

            if (_hookService != null)
            {
                _hookService.WindowCreatedOrShown += OnWindowCreatedOrShown;
                _hookService.WindowTitleChanged += OnWindowTitleChanged;
                _hookService.WindowDestroyed += OnWindowDestroyed;
            }

            try
            {
                await Refresh().ConfigureAwait(false);
            }
            catch
            {
                // Ignored during startup
            }
        }

        public Task Refresh()
        {
            if (_disposed)
            {
                return Task.CompletedTask;
            }

            return Task.Run(async () =>
            {
                if (_disposed)
                {
                    return;
                }

                List<ProcessDetails> snapshot;
                lock (_processesLock)
                {
                    snapshot = Processes.ToList();
                }

                var toPrune = new List<ProcessDetails>();
                var knownHandles = new HashSet<IntPtr>();

                foreach (var pd in snapshot)
                {
                    if (_disposed)
                    {
                        return;
                    }

                    bool exited = pd.ProcessHasExited;
                    IntPtr hwnd = exited ? IntPtr.Zero : pd.WindowHandle;
                    if (exited || hwnd == IntPtr.Zero || !Native.IsWindow(hwnd) || !Native.IsWindowVisible(hwnd) || Native.IsWindowCloaked(hwnd))
                    {
                        toPrune.Add(pd);
                    }
                    else
                    {
                        knownHandles.Add(hwnd);
                        pd.WindowTitle = Native.GetWindowTitle(hwnd);
                    }
                }

                var actuallyPruned = new List<ProcessDetails>();
                if (toPrune.Count > 0)
                {
                    lock (_processesLock)
                    {
                        foreach (var pruned in toPrune)
                        {
                            if (Processes.Remove(pruned))
                            {
                                actuallyPruned.Add(pruned);
                            }
                        }
                    }
                }

                foreach (var pruned in actuallyPruned)
                {
                    CleanupWindowTargets(pruned.CachedWindowHandle, pruned);
                    _callback?.Invoke(pruned, true);
                    pruned.Dispose();
                }

                if (_disposed)
                {
                    return;
                }

                var discovered = new List<ProcessDetails>();
                Native.QueryProcessesWithWindows(pd =>
                {
                    bool retained = false;
                    try
                    {
                        if (!_disposed &&
                            pd != null &&
                            !string.IsNullOrWhiteSpace(pd.BinaryName) &&
                            pd.ProcessId != _ownProcessId &&
                            !Config.Instance.IsHidden(pd.BinaryName))
                        {
                            IntPtr discoveredHwnd = pd.CachedWindowHandle;
                            lock (_processesLock)
                            {
                                if (!_disposed)
                                {
                                    bool alreadyTracked = Processes.Any(p =>
                                        p.CachedWindowHandle == discoveredHwnd ||
                                        (p.ProcessId == pd.ProcessId && string.Equals(p.WindowTitle, pd.WindowTitle, StringComparison.Ordinal)));
                                    if (!alreadyTracked)
                                    {
                                        Processes.Add(pd);
                                        discovered.Add(pd);
                                        retained = true;
                                    }
                                }
                            }
                        }
                    }
                    catch
                    {
                        // Skip inaccessible process
                    }
                    finally
                    {
                        if (!retained)
                        {
                            pd?.Dispose();
                        }
                    }
                }, knownHandles.ToList());

                var applyTasks = new List<Task>(discovered.Count);
                foreach (var pd in discovered)
                {
                    _callback?.Invoke(pd, false);
                    applyTasks.Add(EvaluateAndApplyProfilesAsync(pd, respectDelay: true));
                }

                if (applyTasks.Count > 0)
                {
                    await Task.WhenAll(applyTasks).ConfigureAwait(false);
                }
            });
        }

        private void OnWindowCreatedOrShown(IntPtr hwnd)
        {
            if (_disposed || hwnd == IntPtr.Zero)
            {
                return;
            }

            if (!_inFlightWindowEvents.TryAdd(hwnd, 1))
            {
                return;
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    if (_disposed)
                    {
                        return;
                    }

                    var pd = EnsureProcessTracked(hwnd, out bool isNew);
                    if (pd == null)
                    {
                        return;
                    }

                    if (isNew)
                    {
                        _callback?.Invoke(pd, false);
                    }
                    await EvaluateAndApplyProfilesAsync(pd, respectDelay: true).ConfigureAwait(false);
                }
                catch
                {
                    // Ignored
                }
                finally
                {
                    _inFlightWindowEvents.TryRemove(hwnd, out _);
                }
            });
        }

        private void OnWindowTitleChanged(IntPtr hwnd)
        {
            if (_disposed || hwnd == IntPtr.Zero)
            {
                return;
            }

            if (!_inFlightWindowEvents.TryAdd(hwnd, 1))
            {
                return;
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    if (_disposed)
                    {
                        return;
                    }

                    ProcessDetails pd;
                    lock (_processesLock)
                    {
                        pd = Processes.FirstOrDefault(p => p.CachedWindowHandle == hwnd);
                    }

                    if (pd == null)
                    {
                        pd = EnsureProcessTracked(hwnd, out _);
                        if (pd == null)
                        {
                            return;
                        }
                    }
                    else
                    {
                        string newTitle = Native.GetWindowTitle(hwnd);
                        if (string.Equals(pd.WindowTitle, newTitle, StringComparison.Ordinal))
                        {
                            return;
                        }
                        pd.WindowTitle = newTitle;
                    }

                    _callback?.Invoke(pd, false);
                    await EvaluateAndApplyProfilesAsync(pd, respectDelay: true).ConfigureAwait(false);
                }
                catch
                {
                    // Ignored
                }
                finally
                {
                    _inFlightWindowEvents.TryRemove(hwnd, out _);
                }
            });
        }

        private void OnWindowDestroyed(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero)
            {
                return;
            }

            ProcessDetails removed = null;
            lock (_processesLock)
            {
                int idx = Processes.FindIndex(x => x.CachedWindowHandle == hwnd);
                if (idx >= 0)
                {
                    removed = Processes[idx];
                    Processes.RemoveAt(idx);
                }
            }

            CleanupWindowTargets(hwnd, removed);
            if (removed != null)
            {
                _callback?.Invoke(removed, true);
                removed.Dispose();
            }
        }

        private ProcessDetails EnsureProcessTracked(IntPtr hwnd, out bool isNew)
        {
            isNew = false;
            if (_disposed ||
                !Native.IsWindow(hwnd) ||
                !Native.IsWindowVisible(hwnd) ||
                Native.IsWindowCloaked(hwnd) ||
                Native.IsToolWindow(hwnd))
            {
                return null;
            }

            var style = Native.GetWindowLong(hwnd, WindowLongIndex.Style);
            if ((uint)style == 0)
            {
                return null;
            }

            if (!Native.GetWindowRect(hwnd, out Native.Rect rect) || ((Rectangle)rect).IsEmpty || rect.Width <= 0 || rect.Height <= 0)
            {
                return null;
            }

            Native.GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0 || pid == (uint)_ownProcessId)
            {
                return null;
            }

            Process proc = null;
            try
            {
                proc = Process.GetProcessById((int)pid);
                if (string.IsNullOrWhiteSpace(proc.ProcessName) || Config.Instance.IsHidden(proc.ProcessName))
                {
                    proc.Dispose();
                    return null;
                }
            }
            catch
            {
                proc?.Dispose();
                return null;
            }

            string currentTitle = Native.GetWindowTitle(hwnd);

            lock (_processesLock)
            {
                if (_disposed)
                {
                    proc.Dispose();
                    return null;
                }

                var existing = Processes.FirstOrDefault(p => p.CachedWindowHandle == hwnd);
                if (existing != null)
                {
                    proc.Dispose();
                    existing.WindowTitle = currentTitle;
                    return existing;
                }

                try
                {
                    var pd = new ProcessDetails(proc, hwnd)
                    {
                        WindowTitle = currentTitle,
                        Manageable = true
                    };
                    Processes.Add(pd);
                    isNew = true;
                    return pd;
                }
                catch
                {
                    proc.Dispose();
                    return null;
                }
            }
        }

        private async Task EvaluateAndApplyProfilesAsync(ProcessDetails pd, bool respectDelay)
        {
            if (_disposed || !AutoHandleFavorites || pd == null || pd.ProcessHasExited)
            {
                return;
            }

            List<Favorite> favorites;
            lock (Config.SyncRoot)
            {
                favorites = Config.Instance.Favorites.ToList();
            }

            foreach (var fav in favorites)
            {
                if (!fav.IsEnabled)
                {
                    continue;
                }

                bool matches;
                try
                {
                    matches = fav.Matches(pd);
                }
                catch
                {
                    matches = false;
                }

                if (matches)
                {
                    await ApplyProfileToWindowAsync(pd, fav, respectDelay).ConfigureAwait(false);
                    return;
                }
            }
        }

        public async Task ApplyProfileToWindowAsync(ProcessDetails pd, Favorite fav, bool respectDelay)
        {
            if (_disposed || pd == null || fav == null || !fav.IsEnabled || pd.ProcessHasExited)
            {
                return;
            }

            IntPtr hwnd = pd.WindowHandle;
            if (hwnd == IntPtr.Zero || !Native.IsWindow(hwnd))
            {
                return;
            }

            int delaySec = GetDelaySeconds(fav);

            var cts = new CancellationTokenSource();
            var entry = new PendingDelayEntry { Cts = cts, Profile = fav };

            lock (_delayLock)
            {
                if (respectDelay && _pendingDelays.TryGetValue(hwnd, out var existingEntry))
                {
                    if (ReferenceEquals(existingEntry.Profile, fav) && !existingEntry.Cts.IsCancellationRequested)
                    {
                        cts.Dispose();
                        return;
                    }
                }

                if (respectDelay && _appliedProfileWindows.ContainsKey(hwnd) && pd.MadeBorderless)
                {
                    cts.Dispose();
                    SyncSideEffects(hwnd, pd.Proc, pd.ProcessId, fav);
                    return;
                }

                CancelPendingDelayLocked(hwnd);
                _pendingDelays[hwnd] = entry;
            }

            try
            {
                if (respectDelay && delaySec > 0 && !_appliedProfileWindows.ContainsKey(hwnd))
                {
                    await Task.Delay(TimeSpan.FromSeconds(delaySec), cts.Token).ConfigureAwait(false);
                }

                if (cts.IsCancellationRequested ||
                    _disposed ||
                    (respectDelay && !AutoHandleFavorites) ||
                    !fav.IsEnabled ||
                    !Native.IsWindow(hwnd) ||
                    pd.ProcessHasExited)
                {
                    return;
                }

                lock (Config.SyncRoot)
                {
                    fav.IsRunning = true;
                    fav.RunningId = pd.ProcessId;
                }
                _appliedProfileWindows[hwnd] = true;

                if (fav.BorderlessMode)
                {
                    await RemoveBorder(pd, fav, overrideTimeout: true, cts.Token).ConfigureAwait(false);
                }
                else if (pd.MadeBorderless)
                {
                    Manipulation.RestoreWindow(pd);
                }

                if (!cts.IsCancellationRequested && !_disposed && fav.IsEnabled && Native.IsWindow(hwnd) && !pd.ProcessHasExited)
                {
                    SyncSideEffects(hwnd, pd.Proc, pd.ProcessId, fav);
                }
            }
            catch (OperationCanceledException)
            {
                // Cancelled because window closed, engine paused, or profile was updated
            }
            catch
            {
                // Ignored
            }
            finally
            {
                lock (_delayLock)
                {
                    if (_pendingDelays.TryGetValue(hwnd, out var current) && ReferenceEquals(current, entry))
                    {
                        _pendingDelays.TryRemove(hwnd, out _);
                    }
                }
                cts.Dispose();
            }
        }

        private void SyncSideEffects(IntPtr hwnd, Process proc, int pid, Favorite fav)
        {
            if (fav.ClipCursor)
            {
                _cursorClipService?.RegisterProfileTarget(hwnd);
            }
            else
            {
                _cursorClipService?.UnregisterProfileTarget(hwnd);
            }

            if (fav.MuteInBackground)
            {
                string procName = null;
                try
                {
                    procName = proc?.ProcessName;
                }
                catch
                {
                    // Ignored
                }
                _audioService?.RegisterTarget(hwnd, pid, procName);
            }
            else
            {
                _audioService?.UnregisterTarget(hwnd);
            }

            if (fav.PreventDisplaySleep)
            {
                _displaySleepService?.RegisterTarget(hwnd);
            }
            else
            {
                _displaySleepService?.UnregisterTarget(hwnd);
            }

            _priorityService?.ApplyPriority(proc, fav.ProcessPriority);
        }

        public void CancelPendingDelay(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero)
            {
                return;
            }

            lock (_delayLock)
            {
                CancelPendingDelayLocked(hwnd);
            }
        }

        private void CancelAllPendingDelays()
        {
            lock (_delayLock)
            {
                foreach (var kvp in _pendingDelays.ToArray())
                {
                    CancelPendingDelayLocked(kvp.Key);
                }
            }
        }

        private void CancelPendingDelayLocked(IntPtr hwnd)
        {
            if (_pendingDelays.TryRemove(hwnd, out var entry))
            {
                try
                {
                    entry.Cts.Cancel();
                }
                catch
                {
                    // Ignored
                }
            }
        }

        public void ClearAppliedState(IntPtr hwnd)
        {
            CancelPendingDelay(hwnd);
            _appliedProfileWindows.TryRemove(hwnd, out _);
        }

        private static int GetDelaySeconds(Favorite favDetails)
        {
            if (favDetails == null)
            {
                return 0;
            }
            if (favDetails.DelaySeconds > 0)
            {
                return favDetails.DelaySeconds;
            }
            return favDetails.DelayBorderless ? 10 : 0;
        }

        /// <summary>
        ///     remove the menu, resize the window, remove border, and maximize
        /// </summary>
        public Task RemoveBorder(ProcessDetails pd, Favorite favDetails = null, bool overrideTimeout = false)
        {
            return RemoveBorder(pd, favDetails, overrideTimeout, CancellationToken.None);
        }

        public async Task RemoveBorder(ProcessDetails pd, Favorite favDetails, bool overrideTimeout, CancellationToken cancellationToken)
        {
            if (pd == null)
            {
                return;
            }

            int delaySec = GetDelaySeconds(favDetails);
            if (delaySec > 0 && !overrideTimeout && !pd.MadeBorderless)
            {
                await Task.Delay(TimeSpan.FromSeconds(delaySec), cancellationToken).ConfigureAwait(false);
                if (cancellationToken.IsCancellationRequested || pd.ProcessHasExited)
                {
                    return;
                }
            }

            if (favDetails?.FavScreen != null && favDetails.FavScreen.Width > 0 && favDetails.FavScreen.Height > 0)
            {
                await Manipulation.MakeWindowBorderless(pd, _form, pd.WindowHandle, PRectangle.ToRectangle(favDetails.FavScreen), favDetails, cancellationToken, overrideTimeout)
                    .ConfigureAwait(false);
                return;
            }
            await Manipulation.MakeWindowBorderless(pd, _form, pd.WindowHandle, new Rectangle(), favDetails ?? Favorite.FromWindow(pd), cancellationToken, overrideTimeout)
                .ConfigureAwait(false);
        }

        /// <summary>
        ///     remove the menu, resize the window, remove border, and maximize
        /// </summary>
        public Task RemoveBorder_ToSpecificScreen(IntPtr hWnd, Screen screen, Favorite favDetails = null,
            bool overrideTimeout = false)
        {
            return RemoveBorder_ToSpecificScreen(hWnd, screen, favDetails, overrideTimeout, CancellationToken.None);
        }

        public async Task RemoveBorder_ToSpecificScreen(IntPtr hWnd, Screen screen, Favorite favDetails,
            bool overrideTimeout, CancellationToken cancellationToken)
        {
            if (screen == null)
            {
                return;
            }

            var pd = FromHandle(hWnd);
            int delaySec = GetDelaySeconds(favDetails);
            if (delaySec > 0 && !overrideTimeout && (pd == null || !pd.MadeBorderless))
            {
                await Task.Delay(TimeSpan.FromSeconds(delaySec), cancellationToken).ConfigureAwait(false);
                if (cancellationToken.IsCancellationRequested)
                {
                    return;
                }
                pd = FromHandle(hWnd);
                if (pd != null && pd.ProcessHasExited)
                {
                    return;
                }
            }

            await Manipulation.MakeWindowBorderless(pd, _form, hWnd, screen.Bounds, favDetails ?? Favorite.FromWindow(pd), cancellationToken, overrideTimeout)
                .ConfigureAwait(false);
        }

        /// <summary>
        ///     remove the menu, resize the window, remove border, and maximize
        /// </summary>
        public Task RemoveBorder_ToSpecificRect(IntPtr hWnd, Rectangle targetFrame, Favorite favDetails = null,
            bool overrideTimeout = false)
        {
            return RemoveBorder_ToSpecificRect(hWnd, targetFrame, favDetails, overrideTimeout, CancellationToken.None);
        }

        public async Task RemoveBorder_ToSpecificRect(IntPtr hWnd, Rectangle targetFrame, Favorite favDetails,
            bool overrideTimeout, CancellationToken cancellationToken)
        {
            var pd = FromHandle(hWnd);
            int delaySec = GetDelaySeconds(favDetails);
            if (delaySec > 0 && !overrideTimeout && (pd == null || !pd.MadeBorderless))
            {
                await Task.Delay(TimeSpan.FromSeconds(delaySec), cancellationToken).ConfigureAwait(false);
                if (cancellationToken.IsCancellationRequested)
                {
                    return;
                }
                pd = FromHandle(hWnd);
                if (pd != null && pd.ProcessHasExited)
                {
                    return;
                }
            }
            await Manipulation.MakeWindowBorderless(pd, _form, hWnd, targetFrame, favDetails ?? Favorite.FromWindow(pd), cancellationToken, overrideTimeout)
                .ConfigureAwait(false);
        }

        private void CleanupWindowTargets(IntPtr hwnd, ProcessDetails pd)
        {
            IntPtr effectiveHwnd = hwnd != IntPtr.Zero ? hwnd : (pd?.CachedWindowHandle ?? IntPtr.Zero);
            if (effectiveHwnd != IntPtr.Zero)
            {
                CancelPendingDelay(effectiveHwnd);
                _appliedProfileWindows.TryRemove(effectiveHwnd, out _);
                _cursorClipService?.UnregisterProfileTarget(effectiveHwnd);
                _audioService?.UnregisterTarget(effectiveHwnd);
                _displaySleepService?.UnregisterTarget(effectiveHwnd);
            }

            if (pd != null && pd.ProcessId > 0)
            {
                try
                {
                    _priorityService?.ForgetProcess(pd.ProcessId);
                }
                catch
                {
                    // Ignored
                }
            }

            if (pd != null)
            {
                HandlePrunedProcess(pd);
            }
        }

        /// <summary>
        ///     Handle a removed process
        /// </summary>
        private void HandlePrunedProcess(ProcessDetails pd)
        {
            List<Favorite> favorites;
            lock (Config.SyncRoot)
            {
                favorites = Config.Instance.Favorites.ToList();
            }

            List<ProcessDetails> remainingProcesses = GetSnapshot();
            bool needCheckTaskbarRestore = false;
            bool needCheckCursorRestore = false;

            foreach (var fav in favorites)
            {
                if (fav == null)
                {
                    continue;
                }

                try
                {
                    if (!fav.Matches(pd))
                    {
                        continue;
                    }

                    ProcessDetails otherMatch = remainingProcesses.FirstOrDefault(other =>
                        other != null &&
                        !ReferenceEquals(other, pd) &&
                        !other.ProcessHasExited &&
                        fav.Matches(other));

                    if (otherMatch != null)
                    {
                        lock (Config.SyncRoot)
                        {
                            fav.IsRunning = true;
                            if (fav.RunningId == pd.ProcessId || fav.RunningId <= 0)
                            {
                                fav.RunningId = otherMatch.ProcessId;
                            }
                        }
                        continue;
                    }

                    lock (Config.SyncRoot)
                    {
                        fav.IsRunning = false;
                        fav.RunningId = 0;
                    }

                    if (fav.HideWindowsTaskbar)
                    {
                        needCheckTaskbarRestore = true;
                    }
                    if (fav.HideMouseCursor)
                    {
                        needCheckCursorRestore = true;
                    }
                }
                catch
                {
                    // Ignored
                }
            }

            if (needCheckTaskbarRestore && !AnyActiveFavoriteRequires(favorites, remainingProcesses, pd, f => f.HideWindowsTaskbar))
            {
                Manipulation.ToggleWindowsTaskbarVisibility(Boolstate.True);
            }

            if (needCheckCursorRestore && !AnyActiveFavoriteRequires(favorites, remainingProcesses, pd, f => f.HideMouseCursor))
            {
                Manipulation.ToggleMouseCursorVisibility(_form, Boolstate.True);
            }
        }

        private static bool AnyActiveFavoriteRequires(
            List<Favorite> favorites,
            List<ProcessDetails> remainingProcesses,
            ProcessDetails prunedPd,
            Func<Favorite, bool> predicate)
        {
            foreach (var fav in favorites)
            {
                if (fav == null || !fav.IsEnabled || !predicate(fav))
                {
                    continue;
                }

                try
                {
                    if (remainingProcesses.Any(other =>
                        other != null &&
                        !ReferenceEquals(other, prunedPd) &&
                        !other.ProcessHasExited &&
                        fav.Matches(other)))
                    {
                        return true;
                    }
                }
                catch
                {
                    // Ignored
                }
            }

            return false;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;

            if (_hookService != null)
            {
                _hookService.WindowCreatedOrShown -= OnWindowCreatedOrShown;
                _hookService.WindowTitleChanged -= OnWindowTitleChanged;
                _hookService.WindowDestroyed -= OnWindowDestroyed;
            }

            CancelAllPendingDelays();
            _appliedProfileWindows.Clear();
            _inFlightWindowEvents.Clear();

            List<ProcessDetails> toDispose;
            lock (_processesLock)
            {
                toDispose = Processes.ToList();
                Processes.Clear();
            }

            foreach (var pd in toDispose)
            {
                pd?.Dispose();
            }
        }
    }
}
