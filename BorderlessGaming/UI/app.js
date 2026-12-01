// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
(() => {
  'use strict';

  const HOTKEY_ACTION_ORDER = [
    'toggleBorderless',
    'toggleCursorClip',
    'toggleMuteGame',
    'togglePauseEngine',
    'cycleMonitor'
  ];

  const state = {
    versionString: 'v1.0.0 (x64)',
    isAppElevated: false,
    isMaximized: false,
    language: 'en',
    languageLocale: 'en-US',
    availableLanguages: [],
    hotkeys: {},
    processes: [],
    profiles: [],
    monitors: [],
    settings: {},
    searchQuery: '',
    expandedProfiles: {},
    subsectionState: {},
    confirmingDeleteKey: null,
    activeProcessMenuHwnd: null,
    activeModalType: null,
    activeModalOnClose: null,
    libraryModalHandler: null,
    updateInfo: null,
    enabledLaunchers: {
      steam: true,
      epicGames: true,
      gogGalaxy: true,
      xboxGamePass: true
    },
    recordingHotkeyAction: null,
    hotkeyKeydownHandler: null,
    hotkeyRecordGen: 0,
    hotkeysSuspended: false,
    languageRefreshGen: 0,
    modalSessionGen: 0,
    lastModalOpener: null,
    isCheckingUpdates: false,
    initialized: false,
    initError: null
  };

  let msgCounter = 0;
  let profileSaveQueue = Promise.resolve();
  let settingsSaveQueue = Promise.resolve();
  let hotkeyOpQueue = Promise.resolve();
  const pendingRequests = new Map();
  const pendingSettingOverrides = new Map();
  const pendingLauncherOverrides = new Map();
  const profileKeyAliases = new Map();
  let pendingProfileUpdate = null;
  let deleteConfirmTimer = null;

  function setConfirmingDelete(rawKey) {
    if (deleteConfirmTimer) {
      clearTimeout(deleteConfirmTimer);
      deleteConfirmTimer = null;
    }
    state.confirmingDeleteKey = rawKey ? resolveProfileKey(rawKey) : null;
    if (state.confirmingDeleteKey) {
      const armedKey = state.confirmingDeleteKey;
      deleteConfirmTimer = setTimeout(() => {
        deleteConfirmTimer = null;
        if (state.confirmingDeleteKey === armedKey) {
          state.confirmingDeleteKey = null;
          syncProfilesDom();
        }
      }, 4500);
    }
  }

  function enqueueProfileSave(fn) {
    const run = profileSaveQueue.then(fn, fn);
    profileSaveQueue = run.catch(() => {});
    return run;
  }

  function enqueueSettingsSave(fn) {
    const run = settingsSaveQueue.then(fn, fn);
    settingsSaveQueue = run.catch(() => {});
    return run;
  }

  function enqueueHotkeyOp(fn) {
    const run = hotkeyOpQueue.then(fn, fn);
    hotkeyOpQueue = run.catch(() => {});
    return run;
  }

  function tr(key, vars = null) {
    return window.I18n ? window.I18n.t(key, vars) : key;
  }

  function invoke(action, payload = {}) {
    return new Promise((resolve, reject) => {
      if (!window.chrome || !window.chrome.webview) {
        reject(new Error(tr('common.bridgeUnavailable')));
        return;
      }
      const id = 'req_' + (++msgCounter);
      pendingRequests.set(id, { resolve, reject });
      window.chrome.webview.postMessage({ id, action, payload });
    });
  }

  if (window.chrome && window.chrome.webview) {
    window.chrome.webview.addEventListener('message', (event) => {
      const msg = event.data;
      if (!msg) return;

      if (msg.id && pendingRequests.has(msg.id)) {
        const { resolve, reject } = pendingRequests.get(msg.id);
        pendingRequests.delete(msg.id);
        if (msg.ok) {
          resolve(msg.data);
        } else {
          reject(new Error(msg.error || tr('common.unknownError')));
        }
        return;
      }

      if (msg.event === 'processes:updated') {
        state.processes = Array.isArray(msg.data) ? msg.data : [];
        renderProcesses();
      } else if (msg.event === 'profiles:updated') {
        const incoming = Array.isArray(msg.data) ? msg.data : [];
        applyPendingProfileMigrationFromList(incoming);
        state.profiles = incoming;
        syncProfilesDom();
      } else if (msg.event === 'settings:updated') {
        state.settings = msg.data || {};
        if (state.activeModalType === 'settings') {
          syncSettingsModalInputs();
        }
      } else if (msg.event === 'window:state') {
        updateMaximizeButtonState(!!(msg.data && msg.data.isMaximized));
      } else if (msg.event === 'app:updateStatus') {
        state.updateInfo = msg.data || null;
        renderHeaderUpdatePill();
        if (state.activeModalType === 'settings') {
          renderSettingsUpdateSection(state.isCheckingUpdates);
        }
      } else if (msg.event === 'library:updated') {
        if (typeof state.libraryModalHandler === 'function') {
          state.libraryModalHandler(Array.isArray(msg.data) ? msg.data : []);
        }
      } else if (msg.event === 'ui:openSteamModal') {
        openSteamLibraryModal();
      }
    });
  }

  function escapeHtml(str) {
    if (str === null || str === undefined) return '';
    return String(str)
      .replace(/&/g, '&amp;')
      .replace(/</g, '&lt;')
      .replace(/>/g, '&gt;')
      .replace(/"/g, '&quot;')
      .replace(/'/g, '&#39;');
  }

  function getSubState(profileKey, section, defaultOpen) {
    const resolved = resolveProfileKey(profileKey);
    const k = `${resolved}::${section}`;
    if (k in state.subsectionState) {
      return state.subsectionState[k];
    }
    return defaultOpen;
  }

  function toggleSubState(profileKey, section, defaultOpen) {
    const resolved = resolveProfileKey(profileKey);
    const k = `${resolved}::${section}`;
    state.subsectionState[k] = !getSubState(resolved, section, defaultOpen);
    syncProfilesDom();
  }

  const FALLBACK_ICON_SVG = `
    <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="#8A787A" stroke-width="1.8">
      <rect x="3" y="4" width="18" height="16" rx="2"></rect>
      <line x1="3" y1="9" x2="21" y2="9"></line>
    </svg>`;

  function ensureProcessIconElements(iconWrap) {
    let img = iconWrap.querySelector('img');
    let fallbackSpan = iconWrap.querySelector('.icon-fallback');
    if (!img || !fallbackSpan) {
      iconWrap.innerHTML = '';
      img = document.createElement('img');
      img.alt = '';
      img.className = 'hidden';

      fallbackSpan = document.createElement('span');
      fallbackSpan.className = 'icon-fallback';
      fallbackSpan.innerHTML = FALLBACK_ICON_SVG;

      img.addEventListener('load', () => {
        delete img.dataset.failedSrc;
        img.classList.remove('hidden');
        fallbackSpan.classList.add('hidden');
      });
      img.addEventListener('error', () => {
        const failedSrc = img.getAttribute('src') || '';
        if (failedSrc) {
          img.dataset.failedSrc = failedSrc;
        }
        img.classList.add('hidden');
        fallbackSpan.classList.remove('hidden');
      });

      iconWrap.appendChild(img);
      iconWrap.appendChild(fallbackSpan);
    }
    return { img, fallbackSpan };
  }

  function syncProcessIcon(iconWrap, targetSrc) {
    if (!iconWrap) return;
    const { img, fallbackSpan } = ensureProcessIconElements(iconWrap);
    if (!targetSrc) {
      img.removeAttribute('src');
      delete img.dataset.failedSrc;
      img.classList.add('hidden');
      fallbackSpan.classList.remove('hidden');
      return;
    }

    if (img.dataset.failedSrc === targetSrc) {
      img.classList.add('hidden');
      fallbackSpan.classList.remove('hidden');
      return;
    }

    if (img.getAttribute('src') !== targetSrc) {
      delete img.dataset.failedSrc;
      img.classList.add('hidden');
      fallbackSpan.classList.remove('hidden');
      img.setAttribute('src', targetSrc);
      if (img.complete && img.naturalWidth > 0) {
        img.classList.remove('hidden');
        fallbackSpan.classList.add('hidden');
      }
    }
  }

  function createProcessCardElement(p) {
    const card = document.createElement('div');
    card.className = 'app-card';
    card.setAttribute('data-hwnd', p.hwnd);

    const iconWrap = document.createElement('div');
    iconWrap.className = 'app-icon-wrap';
    ensureProcessIconElements(iconWrap);

    const info = document.createElement('div');
    info.className = 'app-info';

    const nameRow = document.createElement('div');
    nameRow.className = 'app-name-row';

    const nameSpan = document.createElement('span');
    nameSpan.className = 'app-name';

    const processChip = document.createElement('span');
    processChip.className = 'app-process-chip hidden';

    const borderlessBadge = document.createElement('span');
    borderlessBadge.className = 'borderless-pill hidden';

    const elevatedBadge = document.createElement('span');
    elevatedBadge.className = 'elevated-pill hidden';

    nameRow.appendChild(nameSpan);
    nameRow.appendChild(processChip);
    nameRow.appendChild(borderlessBadge);
    nameRow.appendChild(elevatedBadge);

    const pathDiv = document.createElement('div');
    pathDiv.className = 'app-path';

    info.appendChild(nameRow);
    info.appendChild(pathDiv);

    const actionsWrap = document.createElement('div');
    actionsWrap.className = 'app-card-actions';

    const quickProfileBtn = document.createElement('button');
    quickProfileBtn.className = 'card-quick-btn';
    quickProfileBtn.type = 'button';
    quickProfileBtn.setAttribute('data-action', 'quick-create-profile');
    quickProfileBtn.setAttribute('data-hwnd', p.hwnd);

    const quickAdminBtn = document.createElement('button');
    quickAdminBtn.className = 'card-admin-btn hidden';
    quickAdminBtn.type = 'button';
    quickAdminBtn.setAttribute('data-action', 'quick-restart-admin');

    const menuBtn = document.createElement('button');
    menuBtn.className = 'card-menu-btn';
    menuBtn.type = 'button';
    menuBtn.setAttribute('data-action', 'open-process-menu');
    menuBtn.setAttribute('data-hwnd', p.hwnd);
    menuBtn.setAttribute('aria-haspopup', 'menu');
    menuBtn.setAttribute('aria-expanded', 'false');
    menuBtn.innerHTML = `
      <svg width="16" height="16" viewBox="0 0 24 24" fill="currentColor">
        <circle cx="12" cy="5" r="1.8"></circle>
        <circle cx="12" cy="12" r="1.8"></circle>
        <circle cx="12" cy="19" r="1.8"></circle>
      </svg>`;

    actionsWrap.appendChild(quickAdminBtn);
    actionsWrap.appendChild(quickProfileBtn);
    actionsWrap.appendChild(menuBtn);

    card.appendChild(iconWrap);
    card.appendChild(info);
    card.appendChild(actionsWrap);

    updateProcessCardElement(card, p);
    return card;
  }

  function formatExeLabel(p) {
    const raw = (p && p.binaryName ? p.binaryName : '').trim();
    if (!raw) return '';
    return raw.toLowerCase().endsWith('.exe') ? raw : `${raw}.exe`;
  }

  function updateProcessCardElement(card, p) {
    card.setAttribute('data-hwnd', p.hwnd);

    const nameSpan = card.querySelector('.app-name');
    if (nameSpan) {
      if (nameSpan.textContent !== p.title) nameSpan.textContent = p.title;
      if (nameSpan.getAttribute('title') !== p.title) nameSpan.setAttribute('title', p.title);
    }

    const exeLabel = formatExeLabel(p);
    const processChip = card.querySelector('.app-process-chip');
    if (processChip) {
      processChip.textContent = exeLabel;
      processChip.setAttribute('title', exeLabel);
      processChip.classList.toggle('hidden', !exeLabel);
    }

    const borderlessBadge = card.querySelector('.borderless-pill');
    if (borderlessBadge) {
      borderlessBadge.textContent = tr('apps.badgeBorderless');
      borderlessBadge.classList.toggle('hidden', !p.madeBorderless);
    }

    const needsAdmin = !!(p.requiresAdmin || (!state.isAppElevated && p.isElevated));
    const elevatedBadge = card.querySelector('.elevated-pill');
    if (elevatedBadge) {
      elevatedBadge.textContent = tr('apps.badgeAdminRequired');
      elevatedBadge.classList.toggle('hidden', !needsAdmin);
    }

    const quickAdminBtn = card.querySelector('.card-admin-btn');
    if (quickAdminBtn) {
      const adminBtnText = tr('apps.quickRestartAdmin');
      quickAdminBtn.textContent = adminBtnText;
      quickAdminBtn.setAttribute('title', `${adminBtnText} — ${tr('uipi.bannerText')}`);
      quickAdminBtn.classList.toggle('hidden', !needsAdmin);
    }

    const quickProfileBtn = card.querySelector('.card-quick-btn');
    if (quickProfileBtn) {
      if (quickProfileBtn.getAttribute('data-hwnd') !== p.hwnd) {
        quickProfileBtn.setAttribute('data-hwnd', p.hwnd);
      }
      quickProfileBtn.textContent = tr('apps.quickCreateProfile');
      quickProfileBtn.setAttribute('title', tr('contextMenu.byProcess'));
      quickProfileBtn.classList.toggle('hidden', needsAdmin);
    }

    const pathDiv = card.querySelector('.app-path');
    if (pathDiv) {
      if (pathDiv.textContent !== p.exePath) pathDiv.textContent = p.exePath;
      if (pathDiv.getAttribute('title') !== p.exePath) pathDiv.setAttribute('title', p.exePath);
    }

    syncProcessIcon(card.querySelector('.app-icon-wrap'), p.iconUrl || '');

    const menuBtn = card.querySelector('.card-menu-btn');
    if (menuBtn) {
      if (menuBtn.getAttribute('data-hwnd') !== p.hwnd) {
        menuBtn.setAttribute('data-hwnd', p.hwnd);
      }
      menuBtn.setAttribute('aria-label', tr('apps.actionsAria'));
      menuBtn.setAttribute('aria-haspopup', 'menu');
      const isMenuOpen = state.activeProcessMenuHwnd === p.hwnd &&
        !document.getElementById('processContextMenu').classList.contains('hidden');
      menuBtn.classList.toggle('active', isMenuOpen);
      menuBtn.setAttribute('aria-expanded', isMenuOpen ? 'true' : 'false');
    }
  }

  function updateUipiBanner() {
    const banner = document.getElementById('uipiWarningBanner');
    if (!banner) return;
    const hasElevatedTarget = state.processes.some((p) => !!(p.requiresAdmin || (!state.isAppElevated && p.isElevated)));
    banner.classList.toggle('hidden', !hasElevatedTarget);
  }

  function renderProcesses() {
    const listEl = document.getElementById('processList');
    const q = state.searchQuery.trim().toLowerCase();
    const filtered = state.processes.filter((p) => {
      if (!q) return true;
      return (p.title && p.title.toLowerCase().includes(q)) ||
             (p.binaryName && p.binaryName.toLowerCase().includes(q)) ||
             (p.exePath && p.exePath.toLowerCase().includes(q));
    });

    const countBadge = document.getElementById('appsCountBadge');
    if (countBadge) {
      countBadge.textContent = filtered.length === state.processes.length
        ? String(state.processes.length)
        : `${filtered.length}/${state.processes.length}`;
    }

    updateUipiBanner();

    if (state.activeProcessMenuHwnd && !filtered.some((p) => p.hwnd === state.activeProcessMenuHwnd)) {
      hideAllMenus();
    }

    if (filtered.length === 0) {
      listEl.innerHTML = `<div class="empty-state"><span>${escapeHtml(tr('apps.emptySearch'))}</span></div>`;
      return;
    }

    const emptyEl = listEl.querySelector(':scope > .empty-state');
    if (emptyEl) {
      emptyEl.remove();
    }

    const existingMap = new Map();
    listEl.querySelectorAll(':scope > .app-card[data-hwnd]').forEach((el) => {
      existingMap.set(el.getAttribute('data-hwnd'), el);
    });

    const desiredNodes = [];
    for (const proc of filtered) {
      let card = existingMap.get(proc.hwnd);
      if (card) {
        existingMap.delete(proc.hwnd);
        updateProcessCardElement(card, proc);
      } else {
        card = createProcessCardElement(proc);
      }
      desiredNodes.push(card);
    }

    for (const staleEl of existingMap.values()) {
      staleEl.remove();
    }

    for (let i = 0; i < desiredNodes.length; i++) {
      const targetNode = desiredNodes[i];
      const currentAtIdx = listEl.children[i];
      if (currentAtIdx !== targetNode) {
        listEl.insertBefore(targetNode, currentAtIdx || null);
      }
    }
  }

  function getMonitorOptionsSig(targetMonitorId) {
    const base = state.monitors.map((m) => `${m.id}:${m.label}`).join('|');
    return `${base}::${targetMonitorId || ''}`;
  }

  function buildMonitorOptionsHtml(targetMonitorId) {
    const hasConnected = !targetMonitorId || state.monitors.some((m) => m.id === targetMonitorId);
    const options = [
      `<option value="">${escapeHtml(tr('profiles.selectMonitor'))}</option>`,
      ...state.monitors.map((m) => {
        const selected = targetMonitorId === m.id ? 'selected' : '';
        return `<option value="${escapeHtml(m.id)}" ${selected}>${escapeHtml(m.label)}</option>`;
      })
    ];
    if (!hasConnected && targetMonitorId) {
      options.push(`<option value="${escapeHtml(targetMonitorId)}" selected>${escapeHtml(targetMonitorId)}</option>`);
    }
    return options.join('');
  }

  function getProfileStructureMeta(prof) {
    const key = prof.key;
    const isExpanded = !!state.expandedProfiles[key];
    const advOpen = getSubState(key, 'advanced', true);
    const matchingOpen = getSubState(key, 'matching', false);
    const isConfirmingDelete = state.confirmingDeleteKey === key;
    return {
      key,
      isExpanded,
      advOpen,
      matchingOpen,
      isConfirmingDelete,
      isCustom: prof.sizeMode === 'Custom',
      subsSig: `${advOpen ? '1' : '0'}${matchingOpen ? '1' : '0'}${isConfirmingDelete ? '1' : '0'}`
    };
  }

  function renderProfiles() {
    const listEl = document.getElementById('profilesList');
    const prevScroll = listEl.scrollTop;

    if (!state.profiles || state.profiles.length === 0) {
      listEl.innerHTML = `
        <div class="empty-state">
          <span>${escapeHtml(tr('profiles.emptyTitle'))}</span>
          <span>${escapeHtml(tr('profiles.emptyHintPrefix'))}<strong>${escapeHtml(tr('profiles.emptyHintStrong'))}</strong>.</span>
        </div>`;
      return;
    }

    listEl.innerHTML = state.profiles.map((prof) => {
      const meta = getProfileStructureMeta(prof);
      const { key, isExpanded, advOpen, matchingOpen, isConfirmingDelete, isCustom, subsSig } = meta;
      const monitorOptions = buildMonitorOptionsHtml(prof.targetMonitorId);

      const customBoundsHtml = isCustom ? `
        <div class="custom-bounds-box">
          <div class="quad-grid">
            <div class="mini-field">
              <label>X</label>
              <input class="dark-input" type="number" data-field="posX" value="${prof.posX}" />
            </div>
            <div class="mini-field">
              <label>Y</label>
              <input class="dark-input" type="number" data-field="posY" value="${prof.posY}" />
            </div>
            <div class="mini-field">
              <label>${escapeHtml(tr('profiles.width'))}</label>
              <input class="dark-input" type="number" min="1" data-field="posW" value="${prof.posW}" />
            </div>
            <div class="mini-field">
              <label>${escapeHtml(tr('profiles.height'))}</label>
              <input class="dark-input" type="number" min="1" data-field="posH" value="${prof.posH}" />
            </div>
          </div>
          <button class="btn-secondary" type="button" data-action="select-area">${escapeHtml(tr('profiles.selectArea'))}</button>
        </div>` : '';

      const bodyHtml = isExpanded ? `
        <div class="profile-body">
          <label class="check-row">
            <input class="custom-check" type="checkbox" data-field="borderlessMode" ${prof.borderlessMode ? 'checked' : ''} />
            <span>${escapeHtml(tr('profiles.enableBorderless'))}</span>
          </label>

          <div class="field-row">
            <span class="field-label">${escapeHtml(tr('profiles.sizePositionLabel'))}</span>
            <select class="dark-select" data-field="sizeMode">
              <option value="NoChange" ${prof.sizeMode === 'NoChange' ? 'selected' : ''}>${escapeHtml(tr('profiles.sizeNoChange'))}</option>
              <option value="FullScreen" ${prof.sizeMode === 'FullScreen' ? 'selected' : ''}>${escapeHtml(tr('profiles.sizeFullScreen'))}</option>
              <option value="FullScreenNoMax" ${prof.sizeMode === 'FullScreenNoMax' ? 'selected' : ''}>${escapeHtml(tr('profiles.sizeFullScreenNoMax'))}</option>
              <option value="Custom" ${prof.sizeMode === 'Custom' ? 'selected' : ''}>${escapeHtml(tr('profiles.sizeCustom'))}</option>
            </select>
          </div>

          ${customBoundsHtml}

          <label class="check-row">
            <input class="custom-check" type="checkbox" data-field="useCurrentMonitor" ${prof.useCurrentMonitor ? 'checked' : ''} />
            <span>${escapeHtml(tr('profiles.useCurrentMonitor'))}</span>
          </label>

          <div class="field-row">
            <span class="field-label">${escapeHtml(tr('profiles.targetMonitorLabel'))}</span>
            <select class="dark-select" data-field="targetMonitorId" data-monitors-sig="${escapeHtml(getMonitorOptionsSig(prof.targetMonitorId))}" ${prof.useCurrentMonitor ? 'disabled' : ''}>
              ${monitorOptions}
            </select>
          </div>

          <!-- Advanced Options -->
          <div class="subsection">
            <button class="subsection-toggle" type="button" data-action="toggle-sub" data-sub="advanced" aria-expanded="${advOpen ? 'true' : 'false'}">
              <span>${escapeHtml(tr('profiles.advancedOptions'))}</span>
              <span class="sub-sign">${advOpen ? '−' : '+'}</span>
            </button>
            ${advOpen ? `
              <div class="subsection-content">
                <div class="checkbox-grid-2col">
                  <label class="check-row">
                    <input class="custom-check" type="checkbox" data-field="removeMenus" ${prof.removeMenus ? 'checked' : ''} />
                    <span>${escapeHtml(tr('profiles.removeMenus'))}</span>
                  </label>
                  <label class="check-row">
                    <input class="custom-check" type="checkbox" data-field="topMost" ${prof.topMost ? 'checked' : ''} />
                    <span>${escapeHtml(tr('profiles.alwaysOnTop'))}</span>
                  </label>
                  <label class="check-row">
                    <input class="custom-check" type="checkbox" data-field="hideWindowsTaskbar" ${prof.hideWindowsTaskbar ? 'checked' : ''} />
                    <span>${escapeHtml(tr('profiles.hideTaskbar'))}</span>
                  </label>
                  <label class="check-row">
                    <input class="custom-check" type="checkbox" data-field="hideMouseCursor" ${prof.hideMouseCursor ? 'checked' : ''} />
                    <span>${escapeHtml(tr('profiles.hideMouseCursor'))}</span>
                  </label>
                  <label class="check-row">
                    <input class="custom-check" type="checkbox" data-field="clipCursor" ${prof.clipCursor ? 'checked' : ''} />
                    <span>${escapeHtml(tr('profiles.clipCursor'))}</span>
                  </label>
                  <label class="check-row">
                    <input class="custom-check" type="checkbox" data-field="muteInBackground" ${prof.muteInBackground ? 'checked' : ''} />
                    <span>${escapeHtml(tr('profiles.muteInBackground'))}</span>
                  </label>
                  <label class="check-row">
                    <input class="custom-check" type="checkbox" data-field="preventDisplaySleep" ${prof.preventDisplaySleep !== false ? 'checked' : ''} />
                    <span>${escapeHtml(tr('profiles.preventDisplaySleep'))}</span>
                  </label>
                </div>

                <div class="field-row">
                  <span class="field-label">${escapeHtml(tr('profiles.cpuPriorityLabel'))}</span>
                  <select class="dark-select" data-field="processPriority">
                    <option value="Normal" ${(!prof.processPriority || prof.processPriority === 'Normal') ? 'selected' : ''}>${escapeHtml(tr('profiles.priorityNormal'))}</option>
                    <option value="AboveNormal" ${prof.processPriority === 'AboveNormal' ? 'selected' : ''}>${escapeHtml(tr('profiles.priorityAboveNormal'))}</option>
                    <option value="High" ${prof.processPriority === 'High' ? 'selected' : ''}>${escapeHtml(tr('profiles.priorityHigh'))}</option>
                  </select>
                </div>

                <div class="field-row">
                  <span class="field-label">${escapeHtml(tr('profiles.delaySeconds'))}</span>
                  <div class="stepper-wrap">
                    <input class="stepper-input" type="number" min="0" max="120" data-field="delaySeconds" value="${prof.delaySeconds}" />
                    <div class="stepper-btns">
                      <button class="stepper-btn" type="button" data-action="step-delay" data-delta="1" aria-label="${escapeHtml(tr('profiles.increaseDelay'))}">▲</button>
                      <button class="stepper-btn" type="button" data-action="step-delay" data-delta="-1" aria-label="${escapeHtml(tr('profiles.decreaseDelay'))}">▼</button>
                    </div>
                  </div>
                </div>
              </div>
            ` : ''}
          </div>

          <!-- Window Matching & Margins -->
          <div class="subsection">
            <button class="subsection-toggle" type="button" data-action="toggle-sub" data-sub="matching" aria-expanded="${matchingOpen ? 'true' : 'false'}">
              <span>${escapeHtml(tr('profiles.windowMatching'))}</span>
              <span class="sub-sign">${matchingOpen ? '−' : '+'}</span>
            </button>
            ${matchingOpen ? `
              <div class="subsection-content">
                <div class="field-row">
                  <span class="field-label">${escapeHtml(tr('profiles.matchTypeLabel'))}</span>
                  <select class="dark-select" data-field="matchType">
                    <option value="Process" ${prof.matchType === 'Process' ? 'selected' : ''}>${escapeHtml(tr('profiles.matchProcess'))}</option>
                    <option value="Title" ${prof.matchType === 'Title' ? 'selected' : ''}>${escapeHtml(tr('profiles.matchTitle'))}</option>
                    <option value="Regex" ${prof.matchType === 'Regex' ? 'selected' : ''}>${escapeHtml(tr('profiles.matchRegex'))}</option>
                  </select>
                </div>
                <div class="field-row">
                  <span class="field-label">${escapeHtml(tr('profiles.matchTargetLabel'))}</span>
                  <input class="dark-input" type="text" style="max-width: 240px;" data-field="searchText" value="${escapeHtml(prof.searchText)}" />
                </div>
                <div class="quad-grid">
                  <div class="mini-field">
                    <label>${escapeHtml(tr('profiles.offsetL'))}</label>
                    <input class="dark-input" type="number" data-field="offsetL" value="${prof.offsetL}" />
                  </div>
                  <div class="mini-field">
                    <label>${escapeHtml(tr('profiles.offsetT'))}</label>
                    <input class="dark-input" type="number" data-field="offsetT" value="${prof.offsetT}" />
                  </div>
                  <div class="mini-field">
                    <label>${escapeHtml(tr('profiles.offsetR'))}</label>
                    <input class="dark-input" type="number" data-field="offsetR" value="${prof.offsetR}" />
                  </div>
                  <div class="mini-field">
                    <label>${escapeHtml(tr('profiles.offsetB'))}</label>
                    <input class="dark-input" type="number" data-field="offsetB" value="${prof.offsetB}" />
                  </div>
                </div>
              </div>
            ` : ''}
          </div>

          <div class="profile-card-footer">
            <button class="btn-secondary" type="button" data-action="export-profile">${escapeHtml(tr('profiles.exportJson'))}</button>
            <div class="profile-delete-group">
              ${isConfirmingDelete ? `
                <button class="btn-secondary" type="button" data-action="cancel-delete-profile">${escapeHtml(tr('common.cancel'))}</button>
                <button class="btn-danger-confirm" type="button" data-action="confirm-delete-profile">${escapeHtml(tr('profiles.confirmDelete'))}</button>
              ` : `
                <button class="btn-danger-ghost" type="button" data-action="arm-delete-profile">${escapeHtml(tr('profiles.deleteProfile'))}</button>
              `}
            </div>
          </div>
        </div>
      ` : '';

      return `
        <div class="profile-card" data-key="${escapeHtml(key)}" data-expanded="${isExpanded ? '1' : '0'}" data-custom="${isCustom ? '1' : '0'}" data-subs="${subsSig}">
          <div class="profile-card-head">
            <div class="profile-name" title="${escapeHtml(prof.searchText)}">${escapeHtml(prof.displayName)}</div>
            <div class="profile-enable-wrap">
              <span class="profile-enable-label">${escapeHtml(tr('profiles.enableProfile'))}</span>
              <label class="toggle-switch">
                <input type="checkbox" data-field="isEnabled" ${prof.isEnabled ? 'checked' : ''} />
                <span class="toggle-slider"></span>
              </label>
            </div>
          </div>

          <button class="profile-expand-trigger" type="button" data-action="toggle-expand" aria-expanded="${isExpanded ? 'true' : 'false'}" aria-label="${escapeHtml(prof.displayName)}" title="${escapeHtml(prof.displayName)}">
            <span class="expand-symbol">${isExpanded ? '−' : '+'}</span>
          </button>

          ${bodyHtml}
        </div>`;
    }).join('');

    listEl.scrollTop = prevScroll;
  }

  function captureProfilesFocus() {
    const listEl = document.getElementById('profilesList');
    const active = document.activeElement;
    if (!listEl || !active || !listEl.contains(active)) return null;
    const card = active.closest('.profile-card');
    if (!card) return null;
    const snap = {
      key: resolveProfileKey(card.getAttribute('data-key')),
      field: active.getAttribute('data-field') || null,
      action: active.getAttribute('data-action') || null,
      sub: active.getAttribute('data-sub') || null,
      delta: active.getAttribute('data-delta') || null,
      selectionStart: null,
      selectionEnd: null,
      selectionDirection: 'none'
    };
    try {
      if (typeof active.selectionStart === 'number') {
        snap.selectionStart = active.selectionStart;
        snap.selectionEnd = active.selectionEnd;
        snap.selectionDirection = active.selectionDirection || 'none';
      }
    } catch {
      // Ignored for input types that forbid selectionStart
    }
    return snap;
  }

  function restoreProfilesFocus(snap) {
    if (!snap) return;
    const listEl = document.getElementById('profilesList');
    if (!listEl) return;
    if (document.activeElement && listEl.contains(document.activeElement)) return;
    const resolvedKey = resolveProfileKey(snap.key);
    const card = Array.from(listEl.querySelectorAll(':scope > .profile-card'))
      .find((el) => el.getAttribute('data-key') === resolvedKey);
    if (!card) return;

    let target = null;
    if (snap.field) {
      target = card.querySelector(`[data-field="${CSS.escape(snap.field)}"]`);
    } else if (snap.action) {
      let sel = `[data-action="${CSS.escape(snap.action)}"]`;
      if (snap.sub) sel += `[data-sub="${CSS.escape(snap.sub)}"]`;
      if (snap.delta) sel += `[data-delta="${CSS.escape(snap.delta)}"]`;
      target = card.querySelector(sel);
    }
    if (!target || target.disabled) return;
    target.focus({ preventScroll: true });
    if (snap.selectionStart !== null) {
      try {
        target.setSelectionRange(snap.selectionStart, snap.selectionEnd, snap.selectionDirection);
      } catch {
        // Ignored
      }
    }
  }

  function patchProfileCardInPlace(cardEl, prof, forceSyncFocused = false) {
    const nameEl = cardEl.querySelector('.profile-name');
    if (nameEl) {
      const nextName = prof.displayName || '';
      if (nameEl.textContent !== nextName) nameEl.textContent = nextName;
      if (nameEl.getAttribute('title') !== (prof.searchText || '')) {
        nameEl.setAttribute('title', prof.searchText || '');
      }
    }

    const expandBtn = cardEl.querySelector('.profile-expand-trigger');
    if (expandBtn) {
      const isExpanded = !!state.expandedProfiles[prof.key];
      expandBtn.setAttribute('aria-expanded', isExpanded ? 'true' : 'false');
      expandBtn.setAttribute('aria-label', prof.displayName || '');
      const sym = expandBtn.querySelector('.expand-symbol');
      if (sym) sym.textContent = isExpanded ? '−' : '+';
    }

    cardEl.querySelectorAll('[data-field]').forEach((el) => {
      const field = el.getAttribute('data-field');
      if (!field) return;
      if (el === document.activeElement && !forceSyncFocused) {
        if (field === 'targetMonitorId') {
          el.disabled = !!prof.useCurrentMonitor;
        }
        return;
      }

      if (el.type === 'checkbox') {
        el.checked = field === 'preventDisplaySleep' ? prof.preventDisplaySleep !== false : !!prof[field];
      } else if (field === 'targetMonitorId') {
        const sig = getMonitorOptionsSig(prof.targetMonitorId);
        if (el.dataset.monitorsSig !== sig) {
          el.innerHTML = buildMonitorOptionsHtml(prof.targetMonitorId);
          el.dataset.monitorsSig = sig;
        }
        el.value = prof.targetMonitorId || '';
        el.disabled = !!prof.useCurrentMonitor;
      } else if (el.tagName === 'SELECT') {
        const fallback = field === 'processPriority' ? 'Normal' : '';
        el.value = prof[field] || fallback;
      } else {
        const targetVal = String(prof[field] ?? '');
        if (el.value !== targetVal) {
          el.value = targetVal;
        }
      }
    });
  }

  function syncProfilesDom(options = {}) {
    const forceSyncFocused = !!options.forceSyncFocused;
    const listEl = document.getElementById('profilesList');
    if (!listEl) return;

    const profiles = Array.isArray(state.profiles) ? state.profiles : [];
    const cards = Array.from(listEl.querySelectorAll(':scope > .profile-card'));

    const structureMatches = profiles.length > 0 &&
      cards.length === profiles.length &&
      profiles.every((prof, i) => {
        const meta = getProfileStructureMeta(prof);
        const c = cards[i];
        return c.getAttribute('data-key') === meta.key &&
          c.getAttribute('data-expanded') === (meta.isExpanded ? '1' : '0') &&
          c.getAttribute('data-custom') === (meta.isCustom ? '1' : '0') &&
          c.getAttribute('data-subs') === meta.subsSig;
      });

    if (structureMatches) {
      for (let i = 0; i < profiles.length; i++) {
        patchProfileCardInPlace(cards[i], profiles[i], forceSyncFocused);
      }
      return;
    }

    const focusSnap = captureProfilesFocus();
    renderProfiles();
    restoreProfilesFocus(focusSnap);
  }

  function resolveProfileKey(key) {
    let cur = key;
    const seen = new Set();
    while (cur && profileKeyAliases.has(cur) && !seen.has(cur)) {
      seen.add(cur);
      cur = profileKeyAliases.get(cur);
    }
    return cur;
  }

  function findProfile(key) {
    const resolved = resolveProfileKey(key);
    return state.profiles.find((p) => p.key === resolved) || state.profiles.find((p) => p.key === key);
  }

  function migrateProfileUiStateKey(oldKey, newKey) {
    if (!oldKey || !newKey || oldKey === newKey) return;
    profileKeyAliases.set(oldKey, newKey);
    if (state.confirmingDeleteKey === oldKey) {
      state.confirmingDeleteKey = newKey;
    }
    if (state.expandedProfiles[oldKey]) {
      state.expandedProfiles[newKey] = true;
      delete state.expandedProfiles[oldKey];
    }
    const oldPrefix = `${oldKey}::`;
    for (const subKey of Object.keys(state.subsectionState)) {
      if (subKey.startsWith(oldPrefix)) {
        const section = subKey.slice(oldPrefix.length);
        state.subsectionState[`${newKey}::${section}`] = state.subsectionState[subKey];
        delete state.subsectionState[subKey];
      }
    }
  }

  function cleanupProfileUiStateKey(key) {
    if (!key) return;
    if (state.confirmingDeleteKey === key) {
      setConfirmingDelete(null);
    }
    delete state.expandedProfiles[key];
    const prefix = `${key}::`;
    for (const subKey of Object.keys(state.subsectionState)) {
      if (subKey.startsWith(prefix)) {
        delete state.subsectionState[subKey];
      }
    }
  }

  function findProfileIndexByMatcher(profiles, searchText, matchType) {
    if (!Array.isArray(profiles) || !searchText) return -1;
    const normSearch = String(searchText).trim().toLowerCase();
    return profiles.findIndex((p) =>
      p &&
      p.matchType === matchType &&
      String(p.searchText || '').trim().toLowerCase() === normSearch);
  }

  function applyPendingProfileMigrationFromList(incoming) {
    if (!pendingProfileUpdate || !Array.isArray(incoming)) return;
    const { origKey, origSearchText, origMatchType, nextSearchText, nextMatchType } = pendingProfileUpdate;
    if (incoming.some((p) => p && p.key === origKey)) {
      pendingProfileUpdate.resolvedKey = origKey;
      return;
    }

    let idx = findProfileIndexByMatcher(incoming, nextSearchText, nextMatchType);
    if (idx < 0) {
      idx = findProfileIndexByMatcher(incoming, origSearchText, origMatchType);
    }
    if (idx >= 0 && incoming[idx] && incoming[idx].key) {
      migrateProfileUiStateKey(origKey, incoming[idx].key);
      pendingProfileUpdate.resolvedKey = incoming[idx].key;
    }
  }

  function saveProfilePatch(rawKey, patch) {
    return enqueueProfileSave(async () => {
      const key = resolveProfileKey(rawKey);
      const idx = state.profiles.findIndex((p) => p.key === key);
      if (idx < 0) return;

      const prevSnapshot = { ...state.profiles[idx] };
      const origSearchText = prevSnapshot.searchText;
      const origMatchType = prevSnapshot.matchType;
      const updated = { ...prevSnapshot, ...patch };

      pendingProfileUpdate = {
        origKey: key,
        origSearchText,
        origMatchType,
        nextSearchText: updated.searchText,
        nextMatchType: updated.matchType,
        resolvedKey: key
      };

      state.profiles[idx] = updated;
      syncProfilesDom();

      try {
        const saved = await invoke('profile.update', {
          key,
          originalSearchText: origSearchText,
          originalMatchType: origMatchType,
          profile: updated
        });
        const pendingResolved = pendingProfileUpdate ? pendingProfileUpdate.resolvedKey : key;
        pendingProfileUpdate = null;

        if (!saved) {
          let rollbackIdx = state.profiles.findIndex((p) => p.key === key || p.key === pendingResolved || p.key === updated.key);
          if (rollbackIdx < 0) {
            rollbackIdx = findProfileIndexByMatcher(state.profiles, origSearchText, origMatchType);
          }
          if (rollbackIdx >= 0) {
            state.profiles[rollbackIdx] = prevSnapshot;
            syncProfilesDom({ forceSyncFocused: true });
          }
          showToast(tr('toasts.saveProfileFailed'), true);
          return;
        }

        migrateProfileUiStateKey(key, saved.key);
        if (pendingResolved && pendingResolved !== saved.key) {
          migrateProfileUiStateKey(pendingResolved, saved.key);
        }

        let curIdx = state.profiles.findIndex((p) =>
          p.key === saved.key || p.key === key || p.key === pendingResolved || p.key === updated.key);
        if (curIdx < 0) {
          curIdx = findProfileIndexByMatcher(state.profiles, saved.searchText, saved.matchType);
        }
        if (curIdx >= 0) {
          state.profiles[curIdx] = saved;
          syncProfilesDom();
        }
      } catch (err) {
        const pendingResolved = pendingProfileUpdate ? pendingProfileUpdate.resolvedKey : key;
        pendingProfileUpdate = null;
        if (pendingResolved && pendingResolved !== key) {
          migrateProfileUiStateKey(pendingResolved, key);
        }
        let rollbackIdx = state.profiles.findIndex((p) => p.key === key || p.key === pendingResolved || p.key === updated.key);
        if (rollbackIdx < 0) {
          rollbackIdx = findProfileIndexByMatcher(state.profiles, updated.searchText, updated.matchType);
        }
        if (rollbackIdx >= 0) {
          state.profiles[rollbackIdx] = prevSnapshot;
          syncProfilesDom({ forceSyncFocused: true });
        }
        showToast((err && err.message) || tr('toasts.saveProfileFailed'), true);
      }
    });
  }

  // Titlebar Controls
  document.getElementById('btnMinimize').addEventListener('click', () => invoke('window.minimize').catch(() => {}));
  document.getElementById('btnMaximize').addEventListener('click', () => invoke('window.maximize').catch(() => {}));
  document.getElementById('btnClose').addEventListener('click', () => invoke('window.close').catch(() => {}));

  const dragRegion = document.getElementById('titlebarDrag');
  dragRegion.addEventListener('mousedown', (e) => {
    if (e.button === 0 && e.detail === 1) {
      invoke('window.drag').catch(() => {});
    }
  });
  dragRegion.addEventListener('dblclick', () => invoke('window.maximize').catch(() => {}));

  // Top Header Links & Buttons
  document.getElementById('btnGithub').addEventListener('click', () =>
    invoke('external.open', { url: 'https://github.com/EmikoTabaka/BorderlessGaming-Modern' }).catch(() => {}));
  document.getElementById('btnSteam').addEventListener('click', () => openSteamLibraryModal());
  document.getElementById('updateAvailablePill').addEventListener('click', () => {
    const url = state.updateInfo && state.updateInfo.releaseUrl;
    if (url) {
      invoke('external.open', { url }).catch(() => {});
    }
  });

  document.getElementById('btnHelp').addEventListener('click', () => openHelpModal());
  document.getElementById('btnSettings').addEventListener('click', () => openSettingsModal(true));

  // Left Column Actions
  function syncSearchClearBtn(inputEl, clearBtnEl) {
    if (clearBtnEl) {
      clearBtnEl.classList.toggle('hidden', !inputEl || !inputEl.value);
    }
  }

  const mainSearchInput = document.getElementById('searchInput');
  const clearSearchBtn = document.getElementById('btnClearSearch');
  mainSearchInput.addEventListener('input', (e) => {
    state.searchQuery = e.target.value;
    syncSearchClearBtn(mainSearchInput, clearSearchBtn);
    renderProcesses();
  });
  if (clearSearchBtn) {
    clearSearchBtn.addEventListener('click', () => {
      mainSearchInput.value = '';
      state.searchQuery = '';
      syncSearchClearBtn(mainSearchInput, clearSearchBtn);
      renderProcesses();
      mainSearchInput.focus();
    });
  }

  document.getElementById('btnRefresh').addEventListener('click', async () => {
    const btn = document.getElementById('btnRefresh');
    btn.classList.add('spinning');
    try {
      if (!state.initialized) {
        await init();
        return;
      }
      const list = await invoke('process.refresh');
      if (Array.isArray(list)) {
        state.processes = list;
        renderProcesses();
      }
    } catch (err) {
      showToast((err && err.message) || tr('common.unknownError'), true);
    } finally {
      setTimeout(() => btn.classList.remove('spinning'), 350);
    }
  });

  // Floating Menus
  const processMenu = document.getElementById('processContextMenu');
  const overflowMenu = document.getElementById('overflowToolsMenu');
  const createProfileWrap = document.getElementById('ctxCreateProfileWrap');
  const createProfileSub = document.getElementById('ctxCreateProfileSubmenu');
  const overflowBtn = document.getElementById('btnAppsOverflow');
  const createProfileBtn = document.getElementById('ctxCreateProfile');
  let lastMenuTriggerEl = null;

  function getVisibleMenuItems(menuEl) {
    if (!menuEl) return [];
    const isTopProcessMenu = menuEl === processMenu;
    return Array.from(menuEl.querySelectorAll('.ctx-item')).filter((el) => {
      if (el.classList.contains('hidden') || el.disabled) return false;
      if (isTopProcessMenu && el.closest('.context-submenu')) return false;
      return true;
    });
  }

  function closeCreateProfileSubmenu(restoreToParent = false) {
    createProfileSub.classList.add('hidden');
    createProfileSub.classList.remove('flip-left');
    createProfileSub.style.top = '';
    if (createProfileBtn) createProfileBtn.setAttribute('aria-expanded', 'false');
    if (restoreToParent && createProfileBtn) {
      createProfileBtn.focus();
    }
  }

  function openCreateProfileSubmenu(focusFirst = false) {
    createProfileSub.classList.remove('flip-left');
    createProfileSub.style.top = '';
    createProfileSub.classList.remove('hidden');
    if (createProfileBtn) createProfileBtn.setAttribute('aria-expanded', 'true');
    const subRect = createProfileSub.getBoundingClientRect();
    if (subRect.right > window.innerWidth - 10) {
      createProfileSub.classList.add('flip-left');
    }
    if (subRect.bottom > window.innerHeight - 10) {
      const shift = subRect.bottom - (window.innerHeight - 10);
      createProfileSub.style.top = `${-4 - shift}px`;
    }
    if (focusFirst) {
      const items = getVisibleMenuItems(createProfileSub);
      if (items.length > 0) items[0].focus();
    }
  }

  function hideAllMenus(restoreFocus = false) {
    const trigger = lastMenuTriggerEl;
    lastMenuTriggerEl = null;
    processMenu.classList.add('hidden');
    overflowMenu.classList.add('hidden');
    closeCreateProfileSubmenu(false);
    if (overflowBtn) overflowBtn.setAttribute('aria-expanded', 'false');
    state.activeProcessMenuHwnd = null;
    document.querySelectorAll('.card-menu-btn.active').forEach((el) => el.classList.remove('active'));
    document.querySelectorAll('.card-menu-btn[aria-expanded="true"]').forEach((el) => el.setAttribute('aria-expanded', 'false'));
    if (restoreFocus && trigger && trigger.isConnected && typeof trigger.focus === 'function') {
      trigger.focus();
    }
  }

  function positionMenu(menuEl, anchorRect, alignRight = false, focusFirst = false) {
    menuEl.classList.remove('hidden');
    const menuRect = menuEl.getBoundingClientRect();
    let left = alignRight ? anchorRect.right - menuRect.width : anchorRect.left - 80;
    let top = anchorRect.bottom + 6;
    if (left < 10) left = 10;
    if (left + menuRect.width > window.innerWidth - 10) {
      left = window.innerWidth - menuRect.width - 10;
    }
    if (top + menuRect.height > window.innerHeight - 10) {
      top = Math.max(10, anchorRect.top - menuRect.height - 6);
    }
    menuEl.style.left = `${left}px`;
    menuEl.style.top = `${top}px`;
    if (focusFirst) {
      const items = getVisibleMenuItems(menuEl);
      if (items.length > 0) items[0].focus();
    }
  }

  function setupMenuKeyboardNav(menuEl, isSubmenu = false) {
    menuEl.addEventListener('keydown', (e) => {
      if (menuEl.classList.contains('hidden')) return;
      if (!isSubmenu && e.target.closest('.context-submenu')) return;
      const items = getVisibleMenuItems(menuEl);
      if (items.length === 0) return;

      const idx = items.indexOf(document.activeElement);
      if (e.key === 'ArrowDown') {
        e.preventDefault();
        e.stopPropagation();
        items[(idx + 1) % items.length].focus();
      } else if (e.key === 'ArrowUp') {
        e.preventDefault();
        e.stopPropagation();
        items[idx <= 0 ? items.length - 1 : idx - 1].focus();
      } else if (e.key === 'Home') {
        e.preventDefault();
        e.stopPropagation();
        items[0].focus();
      } else if (e.key === 'End') {
        e.preventDefault();
        e.stopPropagation();
        items[items.length - 1].focus();
      } else if (e.key === 'ArrowRight' && !isSubmenu && document.activeElement === createProfileBtn) {
        e.preventDefault();
        e.stopPropagation();
        openCreateProfileSubmenu(true);
      } else if (e.key === 'ArrowLeft' && isSubmenu) {
        e.preventDefault();
        e.stopPropagation();
        closeCreateProfileSubmenu(true);
      } else if (e.key === 'Escape') {
        e.preventDefault();
        e.stopPropagation();
        if (isSubmenu) {
          closeCreateProfileSubmenu(true);
        } else {
          hideAllMenus(true);
        }
      } else if (e.key === 'Tab') {
        hideAllMenus(false);
      }
    });
  }

  setupMenuKeyboardNav(processMenu, false);
  setupMenuKeyboardNav(overflowMenu, false);
  setupMenuKeyboardNav(createProfileSub, true);

  function openOverflowMenu(focusFirst = false) {
    hideAllMenus();
    lastMenuTriggerEl = overflowBtn;
    overflowBtn.setAttribute('aria-expanded', 'true');
    positionMenu(overflowMenu, overflowBtn.getBoundingClientRect(), true, focusFirst);
  }

  overflowBtn.addEventListener('click', (e) => {
    e.stopPropagation();
    const wasHidden = overflowMenu.classList.contains('hidden');
    if (wasHidden) {
      openOverflowMenu(e.detail === 0);
    } else {
      hideAllMenus();
    }
  });
  overflowBtn.addEventListener('keydown', (e) => {
    if (e.key === 'ArrowDown') {
      e.preventDefault();
      e.stopPropagation();
      openOverflowMenu(true);
    }
  });

  function expandCreatedProfile(created) {
    if (created && created.key) {
      state.expandedProfiles[created.key] = true;
      if (!state.profiles.some((p) => p.key === created.key)) {
        state.profiles.push(created);
      }
      syncProfilesDom();
      return true;
    }
    showToast(tr('toasts.saveProfileFailed'), true);
    return false;
  }

  function openProcessMenuForButton(btn, focusFirst = false) {
    const hwnd = btn.getAttribute('data-hwnd');
    const isSame = state.activeProcessMenuHwnd === hwnd && !processMenu.classList.contains('hidden');
    hideAllMenus();
    if (isSame) return;

    const proc = state.processes.find((p) => p.hwnd === hwnd);
    document.getElementById('ctxRestoreBorders').classList.toggle('hidden', !(proc && proc.madeBorderless));
    const showAdminRestart = !!(proc && (proc.requiresAdmin || (!state.isAppElevated && proc.isElevated)));
    document.getElementById('ctxAdminDivider').classList.toggle('hidden', !showAdminRestart);
    document.getElementById('ctxRestartAsAdmin').classList.toggle('hidden', !showAdminRestart);

    lastMenuTriggerEl = btn;
    state.activeProcessMenuHwnd = hwnd;
    btn.classList.add('active');
    btn.setAttribute('aria-expanded', 'true');
    positionMenu(processMenu, btn.getBoundingClientRect(), false, focusFirst);
  }

  const processListEl = document.getElementById('processList');
  processListEl.addEventListener('keydown', (e) => {
    if (e.key !== 'ArrowDown') return;
    const btn = e.target.closest('[data-action="open-process-menu"]');
    if (!btn) return;
    e.preventDefault();
    e.stopPropagation();
    openProcessMenuForButton(btn, true);
  });

  processListEl.addEventListener('click', async (e) => {
    const adminBtn = e.target.closest('[data-action="quick-restart-admin"]');
    if (adminBtn) {
      e.stopPropagation();
      await restartAsAdmin();
      return;
    }

    const quickProfileBtn = e.target.closest('[data-action="quick-create-profile"]');
    if (quickProfileBtn) {
      e.stopPropagation();
      const hwnd = quickProfileBtn.getAttribute('data-hwnd');
      if (!hwnd) return;
      try {
        const created = await invoke('profile.create', { hwnd, matchType: 'Process' });
        expandCreatedProfile(created);
      } catch (err) {
        showToast((err && err.message) || tr('common.unknownError'), true);
      }
      return;
    }

    const btn = e.target.closest('[data-action="open-process-menu"]');
    if (!btn) return;
    e.stopPropagation();
    openProcessMenuForButton(btn, e.detail === 0);
  });

  createProfileWrap.addEventListener('mouseenter', () => openCreateProfileSubmenu(false));
  createProfileWrap.addEventListener('mouseleave', () => closeCreateProfileSubmenu(false));

  document.getElementById('ctxMakeBorderless').addEventListener('click', async () => {
    const hwnd = state.activeProcessMenuHwnd;
    hideAllMenus();
    if (!hwnd) return;
    try {
      const res = await invoke('process.makeBorderless', { hwnd });
      if (res && res.requiresAdmin) {
        showToast(tr('uipi.bannerText'), true);
      }
    } catch (err) {
      showToast((err && err.message) || tr('common.unknownError'), true);
    }
  });

  document.getElementById('ctxRestoreBorders').addEventListener('click', async () => {
    const hwnd = state.activeProcessMenuHwnd;
    hideAllMenus();
    if (!hwnd) return;
    try {
      const res = await invoke('process.restore', { hwnd });
      if (res && res.requiresAdmin) {
        showToast(tr('uipi.bannerText'), true);
      }
    } catch (err) {
      showToast((err && err.message) || tr('common.unknownError'), true);
    }
  });

  document.getElementById('ctxCreateProfile').addEventListener('click', async () => {
    const hwnd = state.activeProcessMenuHwnd;
    hideAllMenus();
    if (!hwnd) return;
    try {
      const created = await invoke('profile.create', { hwnd, matchType: 'Process' });
      expandCreatedProfile(created);
    } catch (err) {
      showToast((err && err.message) || tr('common.unknownError'), true);
    }
  });

  createProfileSub.addEventListener('click', async (e) => {
    const btn = e.target.closest('[data-match-type]');
    if (!btn) return;
    const matchType = btn.getAttribute('data-match-type');
    const hwnd = state.activeProcessMenuHwnd;
    const proc = state.processes.find((p) => p.hwnd === hwnd);
    hideAllMenus();
    if (!hwnd) return;

    try {
      if (matchType === 'Regex') {
        const pattern = await promptInputModal(
          tr('prompts.regexTitle'),
          tr('prompts.regexLabel'),
          proc ? proc.title : ''
        );
        if (pattern === null) return;
        const trimmedPattern = pattern.trim();
        if (!trimmedPattern) {
          showToast(tr('toasts.saveProfileFailed'), true);
          return;
        }
        const created = await invoke('profile.create', { hwnd, matchType: 'Regex', customPattern: trimmedPattern });
        expandCreatedProfile(created);
        return;
      }

      const created = await invoke('profile.create', { hwnd, matchType });
      expandCreatedProfile(created);
    } catch (err) {
      showToast((err && err.message) || tr('common.unknownError'), true);
    }
  });

  document.getElementById('ctxSetWindowTitle').addEventListener('click', async () => {
    const hwnd = state.activeProcessMenuHwnd;
    const proc = state.processes.find((p) => p.hwnd === hwnd);
    hideAllMenus();
    if (!hwnd || !proc) return;
    try {
      const newTitle = await promptInputModal(tr('prompts.windowTitleTitle'), tr('prompts.windowTitleLabel'), proc.title);
      if (newTitle !== null) {
        await invoke('process.setTitle', { hwnd, title: newTitle });
      }
    } catch (err) {
      showToast((err && err.message) || tr('common.unknownError'), true);
    }
  });

  async function restartAsAdmin() {
    hideAllMenus();
    try {
      const res = await invoke('app:restartAsAdmin');
      if (!res || !res.restarted) {
        showToast(tr('toasts.adminCancelled'), true);
      }
    } catch (err) {
      showToast((err && err.message) || tr('toasts.adminFailed'), true);
    }
  }

  document.getElementById('ctxHideProcess').addEventListener('click', async () => {
    const hwnd = state.activeProcessMenuHwnd;
    hideAllMenus();
    if (!hwnd) return;
    try {
      await invoke('process.hide', { hwnd });
    } catch (err) {
      showToast((err && err.message) || tr('common.unknownError'), true);
    }
  });

  document.getElementById('ctxRestartAsAdmin').addEventListener('click', restartAsAdmin);
  document.getElementById('btnBannerRestartAdmin').addEventListener('click', restartAsAdmin);

  // Overflow tools
  document.getElementById('toolToggleCursorClip').addEventListener('click', async () => {
    hideAllMenus();
    try {
      await invoke('tools.toggleCursorClip');
    } catch (err) {
      showToast((err && err.message) || tr('common.unknownError'), true);
    }
  });
  document.getElementById('toolToggleTaskbar').addEventListener('click', async () => {
    hideAllMenus();
    try {
      await invoke('tools.toggleTaskbar');
    } catch (err) {
      showToast((err && err.message) || tr('common.unknownError'), true);
    }
  });
  document.getElementById('toolToggleMouseCursor').addEventListener('click', async () => {
    hideAllMenus();
    try {
      await invoke('tools.toggleMouseCursor');
    } catch (err) {
      showToast((err && err.message) || tr('common.unknownError'), true);
    }
  });

  function formatImportedProfilesToast(count) {
    if (count === 1) return tr('toasts.importedOne');
    try {
      const locale = state.languageLocale || (window.I18n && window.I18n.getLanguage()) || 'en-US';
      const cat = new Intl.PluralRules(locale).select(count);
      if (cat === 'few' || cat === 'two') {
        return tr('toasts.importedFew', { count });
      }
    } catch {
      // Fallback below
    }
    return tr('toasts.importedMany', { count });
  }

  document.getElementById('toolExportAllProfiles').addEventListener('click', async () => {
    hideAllMenus();
    try {
      const ok = await invoke('profile.exportAll');
      if (ok) showToast(tr('toasts.exportedAll'));
    } catch (err) {
      showToast((err && err.message) || tr('common.unknownError'), true);
    }
  });
  document.getElementById('toolResetHidden').addEventListener('click', async () => {
    hideAllMenus();
    try {
      await invoke('tools.resetHidden');
    } catch (err) {
      showToast((err && err.message) || tr('common.unknownError'), true);
    }
  });
  document.getElementById('toolOpenDataFolder').addEventListener('click', async () => {
    hideAllMenus();
    try {
      await invoke('tools.openDataFolder');
    } catch (err) {
      showToast((err && err.message) || tr('common.unknownError'), true);
    }
  });

  document.addEventListener('click', (e) => {
    if (!e.target.closest('#processContextMenu') && !e.target.closest('#overflowToolsMenu')) {
      hideAllMenus();
    }
  });

  async function importProfileJsonText(jsonText) {
    const res = await invoke('profile.importJson', { json: jsonText, resolution: 'Preview' });
    if (res && res.hasConflicts) {
      await showImportConflictModal(res.conflictNames, jsonText);
    } else {
      await handleImportedProfileResponse(res);
    }
  }

  // Right Column: Import & Profile Interactions
  document.getElementById('btnImportProfile').addEventListener('click', async () => {
    try {
      const picked = await invoke('profile.pickImportFiles');
      if (!picked || picked.cancelled) return;
      if (Array.isArray(picked.errors) && picked.errors.length > 0) {
        showToast(picked.errors[0], true);
      }
      const files = Array.isArray(picked.files) ? picked.files : [];
      for (const file of files) {
        if (!file || !file.json) continue;
        await importProfileJsonText(file.json);
      }
    } catch (err) {
      showToast((err && err.message) || tr('common.unknownError'), true);
    }
  });

  const profilesListEl = document.getElementById('profilesList');

  profilesListEl.addEventListener('click', async (e) => {
    const card = e.target.closest('.profile-card');
    if (!card) return;
    const rawKey = card.getAttribute('data-key');
    const key = resolveProfileKey(rawKey);
    const prof = findProfile(key);
    if (!prof) return;

    const actionEl = e.target.closest('[data-action]');
    if (!actionEl) return;
    const action = actionEl.getAttribute('data-action');

    if (action === 'toggle-expand') {
      if (state.confirmingDeleteKey === prof.key) {
        setConfirmingDelete(null);
      }
      state.expandedProfiles[prof.key] = !state.expandedProfiles[prof.key];
      syncProfilesDom();
    } else if (action === 'toggle-sub') {
      const sub = actionEl.getAttribute('data-sub');
      const def = sub !== 'matching';
      toggleSubState(prof.key, sub, def);
    } else if (action === 'step-delay') {
      const delta = parseInt(actionEl.getAttribute('data-delta'), 10) || 0;
      const next = Math.max(0, Math.min(120, (prof.delaySeconds || 0) + delta));
      await saveProfilePatch(prof.key, { delaySeconds: next });
    } else if (action === 'select-area') {
      await enqueueProfileSave(async () => {
        const curKey = resolveProfileKey(prof.key);
        const current = findProfile(curKey);
        if (!current) return;
        try {
          const updated = await invoke('profile.selectArea', {
            key: current.key,
            searchText: current.searchText,
            matchType: current.matchType
          });
          if (updated) {
            migrateProfileUiStateKey(current.key, updated.key);
            const idx = state.profiles.findIndex((p) => p.key === updated.key || p.key === current.key);
            if (idx >= 0) {
              state.profiles[idx] = updated;
              syncProfilesDom();
            }
          } else {
            showToast(tr('toasts.saveProfileFailed'), true);
          }
        } catch (err) {
          showToast((err && err.message) || tr('common.unknownError'), true);
        }
      });
    } else if (action === 'export-profile') {
      try {
        const ok = await invoke('profile.export', {
          key: prof.key,
          searchText: prof.searchText,
          matchType: prof.matchType
        });
        if (ok) showToast(tr('toasts.exportedSingle'));
      } catch (err) {
        showToast((err && err.message) || tr('common.unknownError'), true);
      }
    } else if (action === 'arm-delete-profile') {
      setConfirmingDelete(prof.key);
      syncProfilesDom();
      const resolved = resolveProfileKey(prof.key);
      const nextCard = Array.from(profilesListEl.querySelectorAll(':scope > .profile-card'))
        .find((el) => el.getAttribute('data-key') === resolved);
      const confirmBtn = nextCard && nextCard.querySelector('[data-action="confirm-delete-profile"]');
      if (confirmBtn) confirmBtn.focus({ preventScroll: true });
    } else if (action === 'cancel-delete-profile') {
      setConfirmingDelete(null);
      syncProfilesDom();
      const resolved = resolveProfileKey(prof.key);
      const nextCard = Array.from(profilesListEl.querySelectorAll(':scope > .profile-card'))
        .find((el) => el.getAttribute('data-key') === resolved);
      const armBtn = nextCard && nextCard.querySelector('[data-action="arm-delete-profile"]');
      if (armBtn) armBtn.focus({ preventScroll: true });
    } else if (action === 'confirm-delete-profile') {
      setConfirmingDelete(null);
      await enqueueProfileSave(async () => {
        const curKey = resolveProfileKey(prof.key);
        const current = findProfile(curKey);
        if (!current) return;
        try {
          const deleted = await invoke('profile.delete', {
            key: current.key,
            searchText: current.searchText,
            matchType: current.matchType
          });
          if (deleted) {
            cleanupProfileUiStateKey(current.key);
          } else {
            showToast(tr('toasts.saveProfileFailed'), true);
          }
        } catch (err) {
          showToast((err && err.message) || tr('common.unknownError'), true);
        }
      });
    }
  });

  profilesListEl.addEventListener('change', async (e) => {
    const card = e.target.closest('.profile-card');
    if (!card) return;
    const rawKey = card.getAttribute('data-key');
    const key = resolveProfileKey(rawKey);
    const prof = findProfile(key);
    const field = e.target.getAttribute('data-field');
    if (!field || !prof) return;

    let value;
    if (e.target.type === 'checkbox') {
      value = e.target.checked;
    } else if (e.target.type === 'number') {
      const parsed = parseInt(String(e.target.value || '').trim(), 10);
      if (Number.isNaN(parsed)) {
        e.target.value = String(prof[field] ?? 0);
        showToast(tr('toasts.saveProfileFailed'), true);
        return;
      }
      value = parsed;
      if (field === 'delaySeconds') {
        value = Math.max(0, Math.min(120, value));
        e.target.value = String(value);
      } else if ((field === 'posW' || field === 'posH') && value < 1) {
        value = 1;
        e.target.value = '1';
        showToast(`${tr(field === 'posW' ? 'profiles.width' : 'profiles.height')}: min 1`, true);
      }
    } else if (field === 'searchText') {
      const trimmed = String(e.target.value || '').trim();
      if (!trimmed) {
        e.target.value = prof.searchText || '';
        showToast(tr('toasts.saveProfileFailed'), true);
        return;
      }
      value = trimmed;
      e.target.value = trimmed;
    } else {
      value = e.target.value;
    }

    const patch = { [field]: value };
    if (field === 'useCurrentMonitor' && value === true) {
      patch.targetMonitorId = '';
    }
    if (field === 'sizeMode' && value === 'Custom') {
      if (!prof.posW || prof.posW < 1) patch.posW = 1280;
      if (!prof.posH || prof.posH < 1) patch.posH = 720;
    }
    await saveProfilePatch(key, patch);
  });

  function updateMaximizeButtonState(isMax) {
    state.isMaximized = !!isMax;
    const btn = document.getElementById('btnMaximize');
    if (!btn) return;
    const label = state.isMaximized ? tr('window.restore') : tr('window.maximize');
    btn.setAttribute('title', label);
    btn.setAttribute('aria-label', label);
    btn.innerHTML = state.isMaximized
      ? '<svg width="10" height="10" viewBox="0 0 10 10"><path d="M3 1H9V7" fill="none" stroke="currentColor" stroke-width="1.2"/><rect x="1" y="3" width="6" height="6" rx="0.8" fill="none" stroke="currentColor" stroke-width="1.2"/></svg>'
      : '<svg width="10" height="10" viewBox="0 0 10 10"><rect x="1" y="1" width="8" height="8" rx="1" fill="none" stroke="currentColor" stroke-width="1.2"/></svg>';
  }

  // Modal helpers
  const modalBackdrop = document.getElementById('modalBackdrop');
  const modalDialog = document.getElementById('modalDialog');
  const modalTitle = document.getElementById('modalTitle');
  const modalBody = document.getElementById('modalBody');
  let toastTimer = null;

  function showToast(message, isError = false) {
    const el = document.getElementById('toastBanner');
    if (!el || !message) return;
    el.textContent = message;
    el.classList.toggle('toast-error', !!isError);
    el.classList.remove('hidden');
    if (toastTimer) clearTimeout(toastTimer);
    toastTimer = setTimeout(() => el.classList.add('hidden'), 3500);
  }

  function detachHotkeyListener() {
    state.hotkeyRecordGen++;
    if (state.hotkeyKeydownHandler) {
      document.removeEventListener('keydown', state.hotkeyKeydownHandler, true);
      state.hotkeyKeydownHandler = null;
    }
    state.recordingHotkeyAction = null;
  }

  function cancelHotkeyRecording() {
    const hadRecording = !!state.recordingHotkeyAction;
    if (!hadRecording && !state.hotkeysSuspended) return Promise.resolve();
    detachHotkeyListener();
    if (state.activeModalType === 'settings') {
      renderHotkeyRows();
    }
    return enqueueHotkeyOp(async () => {
      if (state.recordingHotkeyAction) return;
      if (!state.hotkeysSuspended) return;
      try {
        await invoke('hotkeys:resume');
        state.hotkeysSuspended = false;
      } catch (err) {
        console.error(err);
      }
    });
  }

  function closeModal(options = {}) {
    const restoreFocus = !(options && options.restoreFocus === false);
    state.modalSessionGen++;
    if (state.recordingHotkeyAction || state.hotkeysSuspended) {
      cancelHotkeyRecording();
    }
    state.languageRefreshGen++;
    const onClose = state.activeModalOnClose;
    state.activeModalOnClose = null;
    state.activeModalType = null;
    state.libraryModalHandler = null;
    modalBackdrop.classList.add('hidden');
    modalDialog.classList.remove('modal-wide');
    modalBody.innerHTML = '';
    if (typeof onClose === 'function') {
      onClose();
    }
    if (restoreFocus && state.lastModalOpener) {
      const opener = state.lastModalOpener;
      state.lastModalOpener = null;
      if (opener.isConnected && typeof opener.focus === 'function' && !opener.disabled) {
        opener.focus({ preventScroll: true });
      }
    }
  }

  function prepareModal(type, { wide = false, onClose = null } = {}) {
    const opener = !state.activeModalType ? document.activeElement : state.lastModalOpener;
    closeModal({ restoreFocus: false });
    state.lastModalOpener = opener || null;
    state.activeModalType = type;
    state.activeModalOnClose = onClose;
    modalDialog.classList.toggle('modal-wide', !!wide);
    return state.modalSessionGen;
  }

  function getFocusableElements(root) {
    if (!root) return [];
    const selector = 'button:not([disabled]), [href], input:not([disabled]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex="-1"])';
    return Array.from(root.querySelectorAll(selector)).filter((el) => {
      if (el.disabled || (typeof el.closest === 'function' && el.closest('.hidden'))) return false;
      if (typeof el.getClientRects === 'function' && typeof window.getComputedStyle === 'function') {
        const style = window.getComputedStyle(el);
        if (style.display === 'none' || style.visibility === 'hidden') return false;
        return el.getClientRects().length > 0;
      }
      return true;
    });
  }

  document.getElementById('modalCloseBtn').addEventListener('click', () => closeModal());
  modalBackdrop.addEventListener('click', (e) => {
    if (e.target === modalBackdrop) closeModal();
  });
  document.addEventListener('keydown', (e) => {
    if (!modalBackdrop.classList.contains('hidden')) {
      if (state.recordingHotkeyAction) return;
      if (e.key === 'Escape') {
        e.preventDefault();
        closeModal();
        return;
      }
      if (e.key === 'Tab') {
        const focusables = getFocusableElements(modalDialog);
        if (focusables.length === 0) {
          e.preventDefault();
          modalDialog.focus();
          return;
        }
        const first = focusables[0];
        const last = focusables[focusables.length - 1];
        const active = document.activeElement;
        if (!modalDialog.contains(active)) {
          e.preventDefault();
          (e.shiftKey ? last : first).focus();
          return;
        }
        if (e.shiftKey && (active === first || active === modalDialog)) {
          e.preventDefault();
          last.focus();
          return;
        }
        if (!e.shiftKey && active === last) {
          e.preventDefault();
          first.focus();
        }
      }
      return;
    }

    if (e.key === 'Escape' &&
        (!processMenu.classList.contains('hidden') || !overflowMenu.classList.contains('hidden'))) {
      hideAllMenus(true);
    }
  });

  function promptInputModal(title, labelText, initialValue) {
    return new Promise((resolve) => {
      let settled = false;
      const resolveOnce = (val) => {
        if (settled) return;
        settled = true;
        resolve(val);
      };

      prepareModal('prompt', { onClose: () => resolveOnce(null) });
      modalTitle.textContent = title;
      modalBody.innerHTML = `
        <div class="field-label">${escapeHtml(labelText)}</div>
        <input class="dark-input" id="modalPromptInput" type="text" value="${escapeHtml(initialValue)}" />
        <div class="modal-actions">
          <button class="btn-secondary" id="modalCancel" type="button">${escapeHtml(tr('common.cancel'))}</button>
          <button class="btn-primary" id="modalOk" style="width:auto;padding:0 18px;" type="button">${escapeHtml(tr('common.confirm'))}</button>
        </div>`;
      modalBackdrop.classList.remove('hidden');

      const input = document.getElementById('modalPromptInput');
      input.focus();
      input.select();

      const finish = (val) => {
        state.activeModalOnClose = null;
        closeModal();
        resolveOnce(val);
      };

      document.getElementById('modalCancel').addEventListener('click', () => finish(null));
      document.getElementById('modalOk').addEventListener('click', () => finish(input.value));
      input.addEventListener('keydown', (ev) => {
        if (ev.key === 'Enter') finish(input.value);
        if (ev.key === 'Escape') {
          ev.preventDefault();
          ev.stopPropagation();
          finish(null);
        }
      });
    });
  }

  function getHotkeyDisplay(actionId) {
    const b = state.hotkeys && state.hotkeys[actionId];
    return b && b.isBound && b.display ? b.display : tr('hotkeys.unassigned');
  }

  function openHelpModal() {
    prepareModal('help');
    modalTitle.textContent = tr('help.modalTitle');
    modalBody.innerHTML = `
      <div class="help-section">
        <div class="help-section-title">${escapeHtml(tr('hotkeys.sectionTitle'))}</div>
        <div class="settings-list">
          ${HOTKEY_ACTION_ORDER.map((actionId) => `
            <div class="shortcut-row">
              <span>${escapeHtml(tr(`hotkeys.actions.${actionId}`))}</span>
              <span class="kbd">${escapeHtml(getHotkeyDisplay(actionId))}</span>
            </div>`).join('')}
        </div>
      </div>
      <div class="help-section">
        <div class="help-section-title">${escapeHtml(tr('apps.actionsAria'))}</div>
        <div class="settings-list">
          <div class="help-tip-row">
            <span class="help-tip-title">⋮ ${escapeHtml(tr('contextMenu.createProfile'))} / ${escapeHtml(tr('contextMenu.makeBorderless'))}</span>
            <span class="help-tip-desc">${escapeHtml(tr('contextMenu.byProcess'))} · ${escapeHtml(tr('contextMenu.byTitle'))} · ${escapeHtml(tr('contextMenu.byRegex'))} · ${escapeHtml(tr('contextMenu.setWindowTitle'))}</span>
          </div>
          <div class="help-tip-row">
            <span class="help-tip-title">${escapeHtml(tr('profiles.sizeCustom'))} — ${escapeHtml(tr('profiles.selectArea'))}</span>
            <span class="help-tip-desc">${escapeHtml(tr('native.areaSelectorInstruction'))}</span>
          </div>
          <div class="help-tip-row">
            <span class="help-tip-title">${escapeHtml(tr('profiles.importBtn'))} — ${escapeHtml(tr('dropZone.title'))}</span>
            <span class="help-tip-desc">${escapeHtml(tr('dropZone.subtitle'))}</span>
          </div>
          <div class="help-tip-row">
            <span class="help-tip-title">${escapeHtml(tr('apps.moreToolsTitle'))}</span>
            <span class="help-tip-desc">${escapeHtml(tr('toolsMenu.toggleCursorClip'))} · ${escapeHtml(tr('toolsMenu.toggleTaskbar'))} · ${escapeHtml(tr('toolsMenu.toggleMouseCursor'))}</span>
          </div>
        </div>
      </div>
      <div class="help-section">
        <div class="help-section-title">${escapeHtml(tr('help.aboutTitle'))}</div>
        <div class="help-about-card">
          <p class="help-about-text">${escapeHtml(tr('help.aboutText'))}</p>
          <div class="help-doc-links">
            <button class="btn-secondary" type="button" id="helpOpenLicense">${escapeHtml(tr('help.viewLicense'))}</button>
            <button class="btn-secondary" type="button" id="helpOpenNotices">${escapeHtml(tr('help.viewNotices'))}</button>
          </div>
        </div>
      </div>
      <div class="modal-actions">
        <button class="btn-secondary" type="button" id="helpOpenGuide">${escapeHtml(tr('help.usageGuide'))}</button>
        <button class="btn-secondary" type="button" id="helpReportBug">${escapeHtml(tr('help.reportBug'))}</button>
        <button class="btn-primary" style="width:auto;padding:0 18px;" type="button" id="helpDone">${escapeHtml(tr('common.close'))}</button>
      </div>`;
    modalBackdrop.classList.remove('hidden');

    document.getElementById('helpOpenLicense').addEventListener('click', () =>
      invoke('app:openDocFile', { doc: 'license' }).catch(() => {}));
    document.getElementById('helpOpenNotices').addEventListener('click', () =>
      invoke('app:openDocFile', { doc: 'notices' }).catch(() => {}));
    document.getElementById('helpOpenGuide').addEventListener('click', () =>
      invoke('external.open', { url: 'https://github.com/EmikoTabaka/BorderlessGaming-Modern#readme' }).catch(() => {}));
    document.getElementById('helpReportBug').addEventListener('click', () =>
      invoke('external.open', { url: 'https://github.com/EmikoTabaka/BorderlessGaming-Modern/issues' }).catch(() => {}));
    const helpDone = document.getElementById('helpDone');
    helpDone.addEventListener('click', () => closeModal());
    helpDone.focus();
  }

  const MODIFIER_KEY_NAMES = new Set(['Control', 'Shift', 'Alt', 'AltGraph', 'Meta']);
  const MODIFIER_CODE_NAMES = new Set([
    'ControlLeft', 'ControlRight',
    'ShiftLeft', 'ShiftRight',
    'AltLeft', 'AltRight',
    'MetaLeft', 'MetaRight'
  ]);

  function isModifierKeyEvent(ev) {
    return MODIFIER_KEY_NAMES.has(ev.key) || MODIFIER_CODE_NAMES.has(ev.code);
  }

  // Hotkey KeyboardEvent -> Win32 VirtualKey mapper
  function mapKeyboardEventToVirtualKey(ev) {
    if (isModifierKeyEvent(ev)) {
      return 0;
    }

    const code = ev.code || '';
    if (/^F([1-9]|1[0-9]|2[0-4])$/.test(code)) {
      return 0x70 + (parseInt(code.slice(1), 10) - 1);
    }
    if (/^Key([A-Z])$/.test(code)) {
      return code.charCodeAt(3);
    }
    if (/^Digit([0-9])$/.test(code)) {
      return code.charCodeAt(5);
    }
    if (/^Numpad([0-9])$/.test(code)) {
      return 0x60 + parseInt(code.slice(6), 10);
    }

    const codeMap = {
      NumpadMultiply: 0x6A,
      NumpadAdd: 0x6B,
      NumpadSubtract: 0x6D,
      NumpadDecimal: 0x6E,
      NumpadDivide: 0x6F,
      ScrollLock: 0x91,
      Pause: 0x13,
      Insert: 0x2D,
      Home: 0x24,
      End: 0x23,
      PageUp: 0x21,
      PageDown: 0x22,
      Delete: 0x2E,
      Space: 0x20,
      Tab: 0x09,
      Backspace: 0x08,
      Enter: 0x0D,
      ArrowLeft: 0x25,
      ArrowUp: 0x26,
      ArrowRight: 0x27,
      ArrowDown: 0x28,
      Backquote: 0xC0,
      Minus: 0xBD,
      Equal: 0xBB,
      BracketLeft: 0xDB,
      BracketRight: 0xDD,
      Backslash: 0xDC,
      Semicolon: 0xBA,
      Quote: 0xDE,
      Comma: 0xBC,
      Period: 0xBE,
      Slash: 0xBF
    };

    if (codeMap[code]) return codeMap[code];
    if (ev.keyCode && ev.keyCode > 0 && ev.keyCode < 255) return ev.keyCode;
    return 0;
  }

  function showHotkeyError(message) {
    const errEl = document.getElementById('hotkeyErrorBanner');
    if (!errEl) return;
    if (!message) {
      errEl.textContent = '';
      errEl.classList.add('hidden');
    } else {
      errEl.textContent = message;
      errEl.classList.remove('hidden');
    }
  }

  function formatHotkeyError(res) {
    if (!res) return tr('hotkeys.errors.registrationFailed');
    if (res.errorCode === 'duplicate') {
      const actionLabel = tr(`hotkeys.actions.${res.conflictingAction}`);
      return tr('hotkeys.errors.duplicate', { action: actionLabel });
    }
    if (res.errorCode === 'alreadyRegistered') {
      return tr('hotkeys.errors.alreadyRegistered');
    }
    if (res.errorCode === 'invalid') {
      return tr('hotkeys.errors.invalid');
    }
    return tr('hotkeys.errors.registrationFailed');
  }

  function renderHotkeyRows(focusSelector = null) {
    const container = document.getElementById('hotkeyRowsContainer');
    if (!container) return;

    let activeSelector = focusSelector;
    if (!activeSelector && document.activeElement && container.contains(document.activeElement)) {
      const rec = document.activeElement.getAttribute('data-hotkey-record');
      const clr = document.activeElement.getAttribute('data-hotkey-clear');
      if (rec) activeSelector = `[data-hotkey-record="${rec}"]`;
      else if (clr) activeSelector = `[data-hotkey-clear="${clr}"]`;
    }

    container.innerHTML = HOTKEY_ACTION_ORDER.map((actionId) => {
      const isRecording = state.recordingHotkeyAction === actionId;
      const binding = state.hotkeys && state.hotkeys[actionId];
      const isBound = !!(binding && binding.isBound);
      const pillText = isRecording
        ? tr('hotkeys.recording')
        : (isBound ? binding.display : tr('hotkeys.unassigned'));
      const pillClasses = [
        'hotkey-pill',
        isRecording ? 'recording' : '',
        !isRecording && !isBound ? 'unassigned' : ''
      ].filter(Boolean).join(' ');

      return `
        <div class="hotkey-row">
          <span class="hotkey-action-label">${escapeHtml(tr(`hotkeys.actions.${actionId}`))}</span>
          <div class="hotkey-controls">
            <button class="${pillClasses}" type="button" data-hotkey-record="${actionId}">${escapeHtml(pillText)}</button>
            <button class="hotkey-clear-btn" type="button" data-hotkey-clear="${actionId}" title="${escapeHtml(tr('hotkeys.clearTitle'))}" aria-label="${escapeHtml(tr('hotkeys.clearTitle'))}" ${!isBound ? 'disabled' : ''}>×</button>
          </div>
        </div>`;
    }).join('');

    if (activeSelector) {
      const target = container.querySelector(activeSelector);
      if (target && !target.disabled) {
        target.focus({ preventScroll: true });
      }
    }
  }

  async function resumeHotkeysIfNeeded() {
    if (state.recordingHotkeyAction || !state.hotkeysSuspended) return;
    try {
      await invoke('hotkeys:resume');
      state.hotkeysSuspended = false;
    } catch (err) {
      console.error(err);
    }
  }

  function startHotkeyRecording(actionId) {
    if (state.recordingHotkeyAction === actionId) {
      return cancelHotkeyRecording();
    }

    if (state.recordingHotkeyAction) {
      detachHotkeyListener();
    }

    const myGen = ++state.hotkeyRecordGen;
    showHotkeyError('');
    state.recordingHotkeyAction = actionId;

    const onKeyDown = async (ev) => {
      if (!state.recordingHotkeyAction || state.hotkeyRecordGen !== myGen) return;
      ev.preventDefault();
      ev.stopPropagation();

      if (ev.key === 'Escape') {
        await cancelHotkeyRecording();
        return;
      }

      if (isModifierKeyEvent(ev)) {
        return;
      }

      const vk = mapKeyboardEventToVirtualKey(ev);
      let mods = 0;
      if (ev.altKey) mods |= 0x01;
      if (ev.ctrlKey) mods |= 0x02;
      if (ev.shiftKey) mods |= 0x04;
      if (ev.metaKey) mods |= 0x08;

      const targetAction = state.recordingHotkeyAction;
      detachHotkeyListener();

      if (vk === 0) {
        showHotkeyError(tr('hotkeys.errors.invalid'));
        if (state.activeModalType === 'settings') {
          renderHotkeyRows(`[data-hotkey-record="${targetAction}"]`);
        }
        await enqueueHotkeyOp(resumeHotkeysIfNeeded);
        return;
      }

      if (state.activeModalType === 'settings') {
        renderHotkeyRows(`[data-hotkey-record="${targetAction}"]`);
      }

      await enqueueHotkeyOp(async () => {
        try {
          const res = await invoke('hotkeys:update', {
            actionId: targetAction,
            modifiers: mods,
            virtualKey: vk
          });
          state.hotkeysSuspended = false;
          if (res && res.hotkeys) {
            state.hotkeys = res.hotkeys;
          }
          if (!res || !res.ok) {
            showHotkeyError(formatHotkeyError(res));
            if (res && res.errorCode === 'invalid') {
              await resumeHotkeysIfNeeded();
            }
          } else {
            showHotkeyError('');
          }
        } catch (err) {
          showHotkeyError((err && err.message) || tr('hotkeys.errors.registrationFailed'));
          await resumeHotkeysIfNeeded();
        }
        if (state.activeModalType === 'settings') {
          renderHotkeyRows(`[data-hotkey-record="${targetAction}"]`);
        }
      });
    };

    state.hotkeyKeydownHandler = onKeyDown;
    document.addEventListener('keydown', onKeyDown, true);
    renderHotkeyRows(`[data-hotkey-record="${actionId}"]`);

    return enqueueHotkeyOp(async () => {
      if (state.hotkeyRecordGen !== myGen || state.recordingHotkeyAction !== actionId) {
        return;
      }
      try {
        await invoke('hotkeys:suspend');
        state.hotkeysSuspended = true;
      } catch (err) {
        console.error(err);
        if (state.hotkeyRecordGen === myGen && state.recordingHotkeyAction === actionId) {
          detachHotkeyListener();
          showHotkeyError((err && err.message) || tr('hotkeys.errors.registrationFailed'));
          if (state.activeModalType === 'settings') {
            renderHotkeyRows(`[data-hotkey-record="${actionId}"]`);
          }
        }
      }
    });
  }

  function renderHeaderUpdatePill() {
    const pill = document.getElementById('updateAvailablePill');
    if (!pill) return;
    const info = state.updateInfo;
    if (info && info.isUpdateAvailable && info.latestVersion) {
      pill.textContent = tr('header.updateAvailable', { version: info.latestVersion });
      pill.title = info.releaseUrl || '';
      pill.classList.remove('hidden');
    } else {
      pill.classList.add('hidden');
    }
  }

  function formatTimestamp(isoString) {
    if (!isoString) return tr('updates.never');
    const parsed = new Date(isoString);
    if (Number.isNaN(parsed.getTime())) return tr('updates.never');
    const locale = state.languageLocale || 'en-US';
    const opts = {
      year: 'numeric',
      month: '2-digit',
      day: '2-digit',
      hour: '2-digit',
      minute: '2-digit'
    };
    try {
      return parsed.toLocaleString(locale, opts);
    } catch {
      return parsed.toLocaleString('en-US', opts);
    }
  }

  let pendingAutoCheckOverride = null;

  function renderSettingsUpdateSection(isChecking = false) {
    const info = state.updateInfo || {};
    const autoCheckInput = document.getElementById('settingsAutoCheckUpdates');
    if (autoCheckInput) {
      if (pendingAutoCheckOverride !== null) {
        autoCheckInput.checked = !!pendingAutoCheckOverride;
      } else if (typeof info.checkForUpdatesAutomatically === 'boolean') {
        autoCheckInput.checked = info.checkForUpdatesAutomatically;
      }
    }

    const currEl = document.getElementById('settingsCurrentVersion');
    if (currEl) {
      currEl.textContent = 'v' + (info.currentVersion || '1.0.0');
    }

    const lastEl = document.getElementById('settingsLastChecked');
    if (lastEl) {
      lastEl.textContent = formatTimestamp(info.lastUpdateCheckUtc);
    }

    const statusEl = document.getElementById('settingsUpdateStatus');
    if (statusEl) {
      statusEl.classList.remove('is-available', 'is-offline');
      statusEl.onclick = null;

      if (isChecking) {
        statusEl.textContent = tr('updates.checking');
      } else if (info.isUpdateAvailable && info.latestVersion) {
        statusEl.textContent = tr('updates.available', { version: info.latestVersion });
        statusEl.classList.add('is-available');
        if (info.releaseUrl) {
          statusEl.onclick = () => invoke('external.open', { url: info.releaseUrl });
        }
      } else if (info.status === 'OfflineOrError') {
        statusEl.textContent = tr('updates.offline');
        statusEl.classList.add('is-offline');
      } else if (info.status === 'Throttled') {
        statusEl.textContent = tr('updates.throttled');
      } else if (info.status === 'NeverChecked') {
        statusEl.textContent = tr('updates.never');
      } else {
        statusEl.textContent = tr('updates.upToDate', { version: info.currentVersion || '1.0.0' });
      }
    }

    const checkBtn = document.getElementById('btnCheckUpdatesNow');
    if (checkBtn) {
      checkBtn.disabled = !!isChecking;
    }
  }

  function syncSettingsModalInputs() {
    if (state.activeModalType !== 'settings') return;
    const s = state.settings || {};
    modalBody.querySelectorAll('[data-setting]').forEach((input) => {
      const key = input.getAttribute('data-setting');
      if (!key) return;
      if (pendingSettingOverrides.has(key)) {
        input.checked = !!pendingSettingOverrides.get(key).value;
        return;
      }
      if (Object.prototype.hasOwnProperty.call(s, key)) {
        input.checked = !!s[key];
      }
    });
  }

  function syncLauncherModalInputs() {
    if (state.activeModalType !== 'settings') return;
    const launchers = state.enabledLaunchers || {};
    modalBody.querySelectorAll('[data-launcher-toggle]').forEach((input) => {
      const key = input.getAttribute('data-launcher-toggle');
      if (!key) return;
      if (pendingLauncherOverrides.has(key)) {
        input.checked = !!pendingLauncherOverrides.get(key).value;
        return;
      }
      input.checked = launchers[key] !== false;
    });
  }

  function buildLanguageOptionsHtml(languages, selectedCode) {
    const fallbackCode = selectedCode || 'en';
    const list = (Array.isArray(languages) && languages.length > 0)
      ? languages
      : [{ code: fallbackCode, name: fallbackCode.toUpperCase() }];
    return list.map((lang) => {
      const code = lang.code || 'en';
      const label = lang.isUserOverride ? `${lang.name || code} *` : (lang.name || code);
      const selected = code.toLowerCase() === String(fallbackCode).toLowerCase() ? 'selected' : '';
      return `<option value="${escapeHtml(code)}" ${selected}>${escapeHtml(label)}</option>`;
    }).join('');
  }

  async function refreshAvailableLanguagesInModal() {
    const myGen = ++state.languageRefreshGen;
    try {
      const res = await invoke('app:listLanguages');
      if (myGen !== state.languageRefreshGen || state.activeModalType !== 'settings') return;
      if (!res || !Array.isArray(res.availableLanguages)) return;
      state.availableLanguages = res.availableLanguages;
      if (res.language) state.language = res.language;
      if (res.languageLocale) state.languageLocale = res.languageLocale;

      const sel = document.getElementById('settingsLanguageSelect');
      if (sel) {
        sel.innerHTML = buildLanguageOptionsHtml(state.availableLanguages, state.language);
      }
    } catch {
      // Non-fatal
    }
  }

  function renderSettingsModalContent(refreshList = true) {
    const s = state.settings || {};
    const launchers = state.enabledLaunchers || {
      steam: true,
      epicGames: true,
      gogGalaxy: true,
      xboxGamePass: true
    };
    const updateInfo = state.updateInfo || {};
    const toggles = [
      ['autoHandleFavorites', tr('settings.autoHandleFavorites')],
      ['runOnStartup', tr('settings.runOnStartup')],
      ['startMinimized', tr('settings.startMinimized')],
      ['closeToTray', tr('settings.closeToTray')],
      ['hideBalloonTips', tr('settings.hideBalloonTips')],
      ['slowWindowDetection', tr('settings.slowWindowDetection')],
      ['viewAllProcessDetails', tr('settings.viewAllProcessDetails')]
    ];

    const launcherToggles = [
      ['steam', tr('launchers.Steam')],
      ['epicGames', tr('launchers.EpicGames')],
      ['gogGalaxy', tr('launchers.GogGalaxy')],
      ['xboxGamePass', tr('launchers.XboxGamePass')]
    ];

    modalTitle.textContent = tr('settings.modalTitle');
    modalBody.innerHTML = `
      <div class="settings-list">
        <div class="settings-item" style="flex-wrap:wrap;gap:8px;">
          <span>${escapeHtml(tr('settings.languageLabel'))}</span>
          <div style="display:flex;align-items:center;gap:8px;">
            <select class="dark-select" id="settingsLanguageSelect" style="max-width:180px;">
              ${buildLanguageOptionsHtml(state.availableLanguages, state.language)}
            </select>
            <button class="btn-secondary" type="button" id="btnOpenLanguagesFolder" style="white-space:nowrap;">${escapeHtml(tr('settings.openLanguagesFolder'))}</button>
          </div>
        </div>

        ${toggles.map(([key, label]) => `
          <label class="settings-item" style="cursor:pointer;">
            <span>${escapeHtml(label)}</span>
            <span class="toggle-switch">
              <input type="checkbox" data-setting="${key}" ${s[key] ? 'checked' : ''} />
              <span class="toggle-slider"></span>
            </span>
          </label>`).join('')}
      </div>

      <div class="hotkey-section">
        <div class="hotkey-section-header">
          <span class="hotkey-section-title">${escapeHtml(tr('launchers.sectionTitle'))}</span>
        </div>
        <div class="settings-list">
          ${launcherToggles.map(([key, label]) => `
            <label class="settings-item" style="cursor:pointer;">
              <span>${escapeHtml(label)}</span>
              <span class="toggle-switch">
                <input type="checkbox" data-launcher-toggle="${key}" ${launchers[key] !== false ? 'checked' : ''} />
                <span class="toggle-slider"></span>
              </span>
            </label>`).join('')}
        </div>
      </div>

      <div class="hotkey-section">
        <div class="hotkey-section-header">
          <span class="hotkey-section-title">${escapeHtml(tr('updates.sectionTitle'))}</span>
          <button class="btn-secondary" type="button" id="btnCheckUpdatesNow">${escapeHtml(tr('updates.checkNow'))}</button>
        </div>
        <label class="settings-item" style="cursor:pointer;">
          <span>${escapeHtml(tr('updates.autoCheck'))}</span>
          <span class="toggle-switch">
            <input type="checkbox" id="settingsAutoCheckUpdates" ${updateInfo.checkForUpdatesAutomatically !== false ? 'checked' : ''} />
            <span class="toggle-slider"></span>
          </span>
        </label>
        <div class="update-meta-card">
          <div class="update-meta-row">
            <span class="update-meta-label">${escapeHtml(tr('updates.currentVersion'))}</span>
            <span class="update-meta-value" id="settingsCurrentVersion"></span>
          </div>
          <div class="update-meta-row">
            <span class="update-meta-label">${escapeHtml(tr('updates.lastChecked'))}</span>
            <span class="update-meta-value" id="settingsLastChecked"></span>
          </div>
          <div class="update-status-line" id="settingsUpdateStatus"></div>
        </div>
      </div>

      <div class="hotkey-section">
        <div class="hotkey-section-header">
          <span class="hotkey-section-title">${escapeHtml(tr('hotkeys.sectionTitle'))}</span>
          <button class="btn-secondary" type="button" id="hotkeysResetBtn">${escapeHtml(tr('hotkeys.resetDefaults'))}</button>
        </div>
        <div class="hotkey-error hidden" id="hotkeyErrorBanner"></div>
        <div class="settings-list" id="hotkeyRowsContainer"></div>
      </div>

      <div class="modal-actions">
        ${!state.isAppElevated ? `<button class="btn-amber" type="button" id="settingsRestartAdmin" style="height:32px;margin-right:auto;">${escapeHtml(tr('uipi.restartAdmin'))}</button>` : ''}
        <button class="btn-secondary" type="button" id="settingsResetHidden">${escapeHtml(tr('settings.restoreHidden'))}</button>
        <button class="btn-secondary" type="button" id="settingsOpenData">${escapeHtml(tr('settings.openDataFolder'))}</button>
        <button class="btn-primary" style="width:auto;padding:0 18px;" type="button" id="settingsClose">${escapeHtml(tr('settings.done'))}</button>
      </div>`;
    modalBackdrop.classList.remove('hidden');

    syncSettingsModalInputs();
    syncLauncherModalInputs();
    renderHotkeyRows();
    renderSettingsUpdateSection(state.isCheckingUpdates);

    document.getElementById('btnOpenLanguagesFolder').addEventListener('click', () =>
      invoke('app:openLanguagesFolder').catch((err) => showToast((err && err.message) || tr('common.unknownError'), true)));

    document.getElementById('settingsLanguageSelect').addEventListener('change', async (e) => {
      const nextLang = e.target.value;
      state.languageRefreshGen++;
      try {
        const res = await invoke('app:setLanguage', { language: nextLang });
        state.language = (res && res.language) || nextLang;
        if (res && res.languageLocale) {
          state.languageLocale = res.languageLocale;
        }
        if (res && Array.isArray(res.availableLanguages)) {
          state.availableLanguages = res.availableLanguages;
        }
        if (res && Array.isArray(res.monitors)) {
          state.monitors = res.monitors;
        }
        if (window.I18n) {
          window.I18n.setDictionary(state.language, (res && res.translations) || {});
          window.I18n.applyToDom(document);
        }
        updateMaximizeButtonState(state.isMaximized);
        renderHeaderUpdatePill();
        renderProcesses();
        renderProfiles();
        if (state.activeModalType === 'settings') {
          const prevScroll = modalBody.scrollTop;
          const errEl = document.getElementById('hotkeyErrorBanner');
          const prevErr = errEl && !errEl.classList.contains('hidden') ? errEl.textContent : '';
          renderSettingsModalContent(false);
          modalBody.scrollTop = prevScroll;
          if (prevErr) showHotkeyError(prevErr);
          const nextLangSelect = document.getElementById('settingsLanguageSelect');
          if (nextLangSelect) nextLangSelect.focus({ preventScroll: true });
        }
      } catch (err) {
        showToast((err && err.message) || tr('common.unknownError'), true);
      }
    });

    if (refreshList) {
      refreshAvailableLanguagesInModal();
    }

    modalBody.querySelectorAll('[data-setting]').forEach((input) => {
      input.addEventListener('change', () => {
        const key = input.getAttribute('data-setting');
        const checked = input.checked;
        const prev = pendingSettingOverrides.get(key);
        pendingSettingOverrides.set(key, { value: checked, count: (prev ? prev.count : 0) + 1 });

        enqueueSettingsSave(async () => {
          const nextSettings = { ...state.settings, [key]: checked };
          try {
            const saved = await invoke('settings.update', nextSettings);
            if (saved) state.settings = saved;
          } catch (err) {
            showToast((err && err.message) || tr('common.unknownError'), true);
          } finally {
            const cur = pendingSettingOverrides.get(key);
            if (cur) {
              if (cur.count <= 1) pendingSettingOverrides.delete(key);
              else cur.count -= 1;
            }
            syncSettingsModalInputs();
          }
        });
      });
    });

    modalBody.querySelectorAll('[data-launcher-toggle]').forEach((input) => {
      input.addEventListener('change', () => {
        const key = input.getAttribute('data-launcher-toggle');
        const checked = input.checked;
        const prev = pendingLauncherOverrides.get(key);
        pendingLauncherOverrides.set(key, { value: checked, count: (prev ? prev.count : 0) + 1 });

        enqueueSettingsSave(async () => {
          const next = { ...state.enabledLaunchers, [key]: checked };
          try {
            const saved = await invoke('settings:updateLaunchers', next);
            if (saved) state.enabledLaunchers = saved;
          } catch (err) {
            showToast((err && err.message) || tr('common.unknownError'), true);
          } finally {
            const cur = pendingLauncherOverrides.get(key);
            if (cur) {
              if (cur.count <= 1) pendingLauncherOverrides.delete(key);
              else cur.count -= 1;
            }
            syncLauncherModalInputs();
          }
        });
      });
    });

    document.getElementById('settingsAutoCheckUpdates').addEventListener('change', (e) => {
      const checked = e.target.checked;
      pendingAutoCheckOverride = checked;
      enqueueSettingsSave(async () => {
        try {
          const saved = await invoke('updates:setAutoCheck', { enabled: checked });
          if (saved) state.updateInfo = saved;
        } catch (err) {
          showToast((err && err.message) || tr('common.unknownError'), true);
        } finally {
          pendingAutoCheckOverride = null;
          if (state.activeModalType === 'settings') {
            renderSettingsUpdateSection(state.isCheckingUpdates);
          }
        }
      });
    });

    document.getElementById('btnCheckUpdatesNow').addEventListener('click', async () => {
      state.isCheckingUpdates = true;
      renderSettingsUpdateSection(true);
      try {
        state.updateInfo = await invoke('updates:checkNow');
        renderHeaderUpdatePill();
      } catch (err) {
        console.error(err);
      } finally {
        state.isCheckingUpdates = false;
      }
      if (state.activeModalType === 'settings') {
        renderSettingsUpdateSection(false);
      }
    });

    document.getElementById('hotkeyRowsContainer').addEventListener('click', async (e) => {
      const recBtn = e.target.closest('[data-hotkey-record]');
      if (recBtn) {
        const actionId = recBtn.getAttribute('data-hotkey-record');
        await startHotkeyRecording(actionId);
        return;
      }

      const clearBtn = e.target.closest('[data-hotkey-clear]');
      if (clearBtn && !clearBtn.disabled) {
        const actionId = clearBtn.getAttribute('data-hotkey-clear');
        if (state.recordingHotkeyAction) {
          detachHotkeyListener();
        }
        showHotkeyError('');
        await enqueueHotkeyOp(async () => {
          try {
            const res = await invoke('hotkeys:update', { actionId, modifiers: 0, virtualKey: 0 });
            state.hotkeysSuspended = false;
            if (res && res.hotkeys) {
              state.hotkeys = res.hotkeys;
            }
            if (!res || !res.ok) {
              showHotkeyError(formatHotkeyError(res));
              if (res && res.errorCode === 'invalid') {
                await resumeHotkeysIfNeeded();
              }
            }
          } catch (err) {
            showHotkeyError((err && err.message) || tr('hotkeys.errors.registrationFailed'));
            await resumeHotkeysIfNeeded();
          }
          if (state.activeModalType === 'settings') {
            renderHotkeyRows(`[data-hotkey-record="${actionId}"]`);
          }
        });
      }
    });

    document.getElementById('hotkeysResetBtn').addEventListener('click', async () => {
      if (state.recordingHotkeyAction) {
        detachHotkeyListener();
      }
      showHotkeyError('');
      await enqueueHotkeyOp(async () => {
        try {
          const res = await invoke('hotkeys:resetDefaults');
          state.hotkeysSuspended = false;
          if (res && res.hotkeys) {
            state.hotkeys = res.hotkeys;
          }
          if (state.activeModalType === 'settings') {
            renderHotkeyRows();
          }
          showToast(tr('toasts.hotkeysReset'));
        } catch (err) {
          showHotkeyError((err && err.message) || tr('hotkeys.errors.registrationFailed'));
          await resumeHotkeysIfNeeded();
          if (state.activeModalType === 'settings') {
            renderHotkeyRows();
          }
        }
      });
    });

    const restartBtn = document.getElementById('settingsRestartAdmin');
    if (restartBtn) {
      restartBtn.addEventListener('click', restartAsAdmin);
    }
    document.getElementById('settingsResetHidden').addEventListener('click', () =>
      invoke('tools.resetHidden').catch((err) => showToast((err && err.message) || tr('common.unknownError'), true)));
    document.getElementById('settingsOpenData').addEventListener('click', () =>
      invoke('tools.openDataFolder').catch((err) => showToast((err && err.message) || tr('common.unknownError'), true)));
    document.getElementById('settingsClose').addEventListener('click', () => closeModal());
  }

  function openSettingsModal(shouldRefreshLanguages = true) {
    const refreshList = typeof shouldRefreshLanguages === 'boolean' ? shouldRefreshLanguages : true;
    prepareModal('settings');
    renderSettingsModalContent(refreshList);
    const langSel = document.getElementById('settingsLanguageSelect');
    if (langSel) langSel.focus({ preventScroll: true });
  }

  async function openSteamLibraryModal() {
    const sessionGen = prepareModal('steam', { wide: true });
    modalTitle.textContent = tr('library.modalTitle');
    modalBody.innerHTML = `
      <p class="library-subtitle">${escapeHtml(tr('library.modalSubtitle'))}</p>
      <div class="steam-toolbar">
        <div class="search-box" style="flex:1;">
          <svg class="search-icon" width="15" height="15" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">
            <circle cx="11" cy="11" r="7"></circle>
            <line x1="20" y1="20" x2="16.65" y2="16.65"></line>
          </svg>
          <input type="text" id="steamSearchInput" placeholder="${escapeHtml(tr('library.filterPlaceholder'))}" autocomplete="off" spellcheck="false" />
          <button class="search-clear-btn hidden" id="btnClearSteamSearch" type="button" title="Clear" aria-label="Clear">×</button>
        </div>
        <button class="btn-secondary" id="steamRescanBtn" type="button">${escapeHtml(tr('library.rescan'))}</button>
      </div>
      <div class="launcher-filter-bar" id="launcherFilterBar"></div>
      <div class="steam-games-list" id="steamGamesList">
        <div class="empty-state"><span>${escapeHtml(tr('library.scanning'))}</span></div>
      </div>`;
    modalBackdrop.classList.remove('hidden');

    let discoveredGames = [];
    let filterText = '';
    let selectedLauncher = 'All';

    const launcherOrder = ['Steam', 'EpicGames', 'GogGalaxy', 'XboxGamePass'];

    function renderLauncherPills() {
      const bar = document.getElementById('launcherFilterBar');
      if (!bar) return;

      const counts = { All: discoveredGames.length };
      for (const l of launcherOrder) counts[l] = 0;
      for (const g of discoveredGames) {
        if (g.launcher && counts[g.launcher] !== undefined) {
          counts[g.launcher]++;
        }
      }

      const pills = [
        { key: 'All', label: tr('library.filterAll'), count: counts.All },
        ...launcherOrder.map((l) => ({
          key: l,
          label: tr(`launchers.short${l}`),
          count: counts[l] || 0
        }))
      ];

      bar.innerHTML = pills.map((p) => `
        <button class="launcher-filter-pill ${selectedLauncher === p.key ? 'active' : ''}" type="button" data-launcher-filter="${p.key}">
          <span>${escapeHtml(p.label)}</span>
          <span class="launcher-count">${p.count}</span>
        </button>`).join('');
    }

    function renderLibraryGames() {
      if (state.activeModalType !== 'steam' || state.modalSessionGen !== sessionGen) return;
      renderLauncherPills();
      const container = document.getElementById('steamGamesList');
      if (!container) return;
      const prevScroll = container.scrollTop;
      const q = filterText.trim().toLowerCase();

      const visible = discoveredGames.filter((g) => {
        if (selectedLauncher !== 'All' && g.launcher !== selectedLauncher) {
          return false;
        }
        if (!q) return true;
        return (g.title && g.title.toLowerCase().includes(q)) ||
               (g.appId && String(g.appId).toLowerCase().includes(q)) ||
               (g.executablePath && g.executablePath.toLowerCase().includes(q));
      });

      if (visible.length === 0) {
        container.innerHTML = `<div class="empty-state"><span>${escapeHtml(tr('library.empty'))}</span></div>`;
        return;
      }

      container.innerHTML = visible.map((g) => {
        const iconHtml = g.iconUrl
          ? `<img class="steam-game-icon" src="${escapeHtml(g.iconUrl)}" alt="" />`
          : `<div class="steam-game-icon" style="display:flex;align-items:center;justify-content:center;color:#8A787A;">★</div>`;

        const cands = Array.isArray(g.executableCandidates) ? g.executableCandidates : [];
        const exeSelectHtml = cands.length > 1
          ? `<select class="dark-select steam-exe-select" data-game-exe="${escapeHtml(g.id)}">
              ${cands.map((c) => `<option value="${escapeHtml(c.path)}" ${c.path === g.executablePath ? 'selected' : ''}>${escapeHtml(c.fileName)}</option>`).join('')}
            </select>`
          : `<span class="steam-exe-path" title="${escapeHtml(g.executablePath || '')}">${escapeHtml(g.executableName || tr('library.noExecutable'))}</span>`;

        const btnHtml = g.hasProfile
          ? `<button class="btn-secondary" type="button" disabled>${escapeHtml(tr('library.profileAdded'))}</button>`
          : `<button class="btn-primary" style="width:auto;padding:0 14px;height:32px;" type="button" data-game-add="${escapeHtml(g.id)}" ${!g.executablePath ? 'disabled' : ''}>${escapeHtml(tr('library.createProfile'))}</button>`;

        const launcherKey = (g.launcher || 'Steam').toLowerCase();
        const launcherLabel = tr(`launchers.short${g.launcher || 'Steam'}`);

        return `
          <div class="steam-game-card">
            ${iconHtml}
            <div class="steam-game-meta">
              <div class="steam-game-title-row">
                <span class="steam-game-title" title="${escapeHtml(g.title)}">${escapeHtml(g.title)}</span>
                <span class="launcher-badge launcher-${escapeHtml(launcherKey)}">${escapeHtml(launcherLabel)}</span>
                ${g.appId ? `<span class="steam-appid">${escapeHtml(g.appId)}</span>` : ''}
              </div>
              <div class="steam-exe-row">${exeSelectHtml}</div>
            </div>
            ${btnHtml}
          </div>`;
      }).join('');
      container.scrollTop = prevScroll;
    }

    state.libraryModalHandler = (updatedGames) => {
      if (state.activeModalType !== 'steam' || state.modalSessionGen !== sessionGen) return;
      discoveredGames = updatedGames;
      renderLibraryGames();
    };

    async function loadDiscoveredGames(forceRefresh = false) {
      try {
        const res = await invoke('library.scan', { forceRefresh }) || [];
        if (state.activeModalType !== 'steam' || state.modalSessionGen !== sessionGen) return;
        discoveredGames = res;
        renderLibraryGames();
      } catch (err) {
        if (state.activeModalType !== 'steam' || state.modalSessionGen !== sessionGen) return;
        const container = document.getElementById('steamGamesList');
        if (container) {
          container.innerHTML = `<div class="empty-state"><span>${escapeHtml(tr('library.scanFailed', { error: (err && err.message) || tr('common.unknownError') }))}</span></div>`;
        }
      }
    }

    const searchInputEl = document.getElementById('steamSearchInput');
    const clearSteamBtn = document.getElementById('btnClearSteamSearch');
    searchInputEl.addEventListener('input', (e) => {
      filterText = e.target.value;
      syncSearchClearBtn(searchInputEl, clearSteamBtn);
      renderLibraryGames();
    });
    if (clearSteamBtn) {
      clearSteamBtn.addEventListener('click', () => {
        searchInputEl.value = '';
        filterText = '';
        syncSearchClearBtn(searchInputEl, clearSteamBtn);
        renderLibraryGames();
        searchInputEl.focus();
      });
    }
    searchInputEl.focus();

    document.getElementById('launcherFilterBar').addEventListener('click', (e) => {
      const pill = e.target.closest('[data-launcher-filter]');
      if (!pill) return;
      selectedLauncher = pill.getAttribute('data-launcher-filter') || 'All';
      renderLibraryGames();
    });
    document.getElementById('steamRescanBtn').addEventListener('click', () => loadDiscoveredGames(true));

    const gamesListEl = document.getElementById('steamGamesList');
    gamesListEl.addEventListener('error', (e) => {
      const img = e.target;
      if (img && img.tagName === 'IMG' && img.classList.contains('steam-game-icon')) {
        const fallback = document.createElement('div');
        fallback.className = 'steam-game-icon';
        fallback.style.cssText = 'display:flex;align-items:center;justify-content:center;color:#8A787A;';
        fallback.textContent = '★';
        img.replaceWith(fallback);
      }
    }, true);

    gamesListEl.addEventListener('change', (e) => {
      const sel = e.target.closest('select[data-game-exe]');
      if (!sel) return;
      const id = sel.getAttribute('data-game-exe');
      const game = discoveredGames.find((g) => g.id === id);
      if (!game) return;
      game.executablePath = sel.value;
      const opt = sel.options[sel.selectedIndex];
      if (opt) game.executableName = opt.textContent;
    });

    gamesListEl.addEventListener('click', async (e) => {
      const btn = e.target.closest('[data-game-add]');
      if (!btn) return;
      const id = btn.getAttribute('data-game-add');
      const game = discoveredGames.find((g) => g.id === id);
      if (!game) return;
      const select = Array.from(document.querySelectorAll('[data-game-exe]'))
        .find((el) => el.getAttribute('data-game-exe') === id);
      const exePath = select ? select.value : game.executablePath;
      try {
        const created = await invoke('library.createProfile', {
          launcher: game.launcher,
          appId: game.appId,
          title: game.title,
          executablePath: exePath
        });
        if (created && created.key) {
          state.expandedProfiles[created.key] = true;
          if (!state.profiles.some((p) => p.key === created.key)) {
            state.profiles.push(created);
          }
          syncProfilesDom();
          game.hasProfile = true;
          renderLibraryGames();
          showToast(tr('library.createdToast', { name: game.title }));
        } else {
          showToast(tr('toasts.saveProfileFailed'), true);
        }
      } catch (err) {
        showToast((err && err.message) || tr('common.unknownError'), true);
      }
    });

    await loadDiscoveredGames(false);
  }

  function renderInitFailureState(errMessage) {
    const safeMsg = errMessage || tr('common.unknownError');
    const processListEl = document.getElementById('processList');
    if (processListEl) {
      processListEl.innerHTML = `
        <div class="empty-state init-error-state" role="alert">
          <span class="init-error-detail">${escapeHtml(safeMsg)}</span>
          <button class="btn-secondary" type="button" id="btnRetryInit">${escapeHtml(tr('apps.refreshTitle'))}</button>
        </div>`;
      const retryBtn = document.getElementById('btnRetryInit');
      if (retryBtn) {
        retryBtn.addEventListener('click', () => init());
      }
    }
    const profilesListElRef = document.getElementById('profilesList');
    if (profilesListElRef) {
      profilesListElRef.innerHTML = `
        <div class="empty-state init-error-state" role="alert">
          <span class="init-error-detail">${escapeHtml(safeMsg)}</span>
        </div>`;
    }
    showToast(safeMsg, true);
  }

  async function init() {
    try {
      if (!window.chrome || !window.chrome.webview) {
        throw new Error(tr('common.bridgeUnavailable'));
      }
      const full = await invoke('app.init');
      if (!full) {
        throw new Error(tr('common.unknownError'));
      }
      state.initialized = true;
      state.initError = null;
      state.versionString = full.versionString || 'v1.0.0 (x64)';
      state.isAppElevated = !!full.isAppElevated;
      state.language = full.language || 'en';
      state.languageLocale = full.languageLocale || 'en-US';
      state.availableLanguages = Array.isArray(full.availableLanguages) ? full.availableLanguages : [];
      state.hotkeys = full.hotkeys || {};
      state.updateInfo = full.updateInfo || null;
      state.enabledLaunchers = full.enabledLaunchers || {
        steam: true,
        epicGames: true,
        gogGalaxy: true,
        xboxGamePass: true
      };
      state.processes = Array.isArray(full.processes) ? full.processes : [];
      state.profiles = Array.isArray(full.profiles) ? full.profiles : [];
      state.monitors = Array.isArray(full.monitors) ? full.monitors : [];
      state.settings = full.settings || {};

      if (window.I18n) {
        window.I18n.setDictionary(state.language, full.translations || {});
        window.I18n.applyToDom(document);
      }

      document.getElementById('buildVersion').textContent = state.versionString;
      document.getElementById('adminBadge').classList.toggle('hidden', !state.isAppElevated);
      updateMaximizeButtonState(!!full.isMaximized);
      renderHeaderUpdatePill();

      if (state.profiles.length > 0 && Object.keys(state.expandedProfiles).length === 0) {
        state.expandedProfiles[state.profiles[0].key] = true;
      }

      renderProcesses();
      renderProfiles();
    } catch (err) {
      console.error('Initialization failed:', err);
      state.initialized = false;
      state.initError = (err && err.message) || tr('common.unknownError');
      renderInitFailureState(state.initError);
    }
  }

  async function handleImportedProfileResponse(res) {
    if (!res || res.cancelled) return;
    if (Array.isArray(res.profiles)) {
      state.profiles = res.profiles;
      syncProfilesDom();
    }
    if (res.errors && res.errors.length > 0) {
      showToast(res.errors[0], true);
    } else if (res.warnings && res.warnings.length > 0 && res.warnings[0]) {
      const summary = res.importedCount > 0 ? `${formatImportedProfilesToast(res.importedCount)} ` : '';
      showToast(`${summary}${res.warnings[0]}`);
    } else if (res.importedCount > 0) {
      showToast(formatImportedProfilesToast(res.importedCount));
    } else if (res.candidateCount > 0) {
      showToast(tr('toasts.importSkippedAll'));
    }
  }

  function showImportConflictModal(conflictNames, jsonText) {
    return new Promise((resolve) => {
      let settled = false;
      const resolveOnce = (val) => {
        if (settled) return;
        settled = true;
        resolve(val);
      };

      prepareModal('importConflict', { onClose: () => resolveOnce(null) });
      modalTitle.textContent = tr('importConflict.modalTitle');
      const itemsHtml = (conflictNames || [])
        .map((n) => `<div>• ${escapeHtml(n)}</div>`)
        .join('');

      modalBody.innerHTML = `
        <p class="modal-desc-text">${escapeHtml(tr('importConflict.description'))}</p>
        <div class="conflict-list">${itemsHtml}</div>
        <div class="modal-actions-wrap">
          <button class="btn-secondary" id="conflictCancel" type="button">${escapeHtml(tr('common.cancel'))}</button>
          <button class="btn-secondary" id="conflictSkip" type="button">${escapeHtml(tr('importConflict.skip'))}</button>
          <button class="btn-secondary" id="conflictKeepBoth" type="button">${escapeHtml(tr('importConflict.keepBoth'))}</button>
          <button class="btn-primary" style="width:auto;padding:0 16px;" id="conflictOverwrite" type="button">${escapeHtml(tr('importConflict.overwrite'))}</button>
        </div>`;
      modalBackdrop.classList.remove('hidden');

      const choose = async (resolution) => {
        state.activeModalOnClose = null;
        closeModal();
        if (!resolution) {
          resolveOnce(null);
          return;
        }
        try {
          const applied = await invoke('profile.importJson', { json: jsonText, resolution });
          await handleImportedProfileResponse(applied);
          resolveOnce(applied);
        } catch (err) {
          showToast((err && err.message) || tr('common.unknownError'), true);
          resolveOnce(null);
        }
      };

      document.getElementById('conflictCancel').addEventListener('click', () => choose(null));
      document.getElementById('conflictSkip').addEventListener('click', () => choose('Skip'));
      document.getElementById('conflictKeepBoth').addEventListener('click', () => choose('KeepBoth'));
      const overwriteBtn = document.getElementById('conflictOverwrite');
      overwriteBtn.addEventListener('click', () => choose('Overwrite'));
      overwriteBtn.focus();
    });
  }

  function setupDragAndDropImport() {
    const overlay = document.getElementById('dropOverlay');
    if (!overlay) return;
    let dragCounter = 0;

    const hasFiles = (e) => {
      const dt = e.dataTransfer;
      if (!dt || !dt.types) return false;
      return Array.from(dt.types).includes('Files');
    };

    window.addEventListener('dragenter', (e) => {
      if (!hasFiles(e)) return;
      e.preventDefault();
      e.stopPropagation();
      dragCounter++;
      overlay.classList.remove('hidden');
    });

    window.addEventListener('dragover', (e) => {
      if (!hasFiles(e)) return;
      e.preventDefault();
      e.stopPropagation();
      if (e.dataTransfer) {
        e.dataTransfer.dropEffect = 'copy';
      }
      overlay.classList.remove('hidden');
    });

    window.addEventListener('dragleave', (e) => {
      e.preventDefault();
      e.stopPropagation();
      dragCounter = Math.max(0, dragCounter - 1);
      if (dragCounter === 0) {
        overlay.classList.add('hidden');
      }
    });

    window.addEventListener('drop', async (e) => {
      e.preventDefault();
      e.stopPropagation();
      dragCounter = 0;
      overlay.classList.add('hidden');

      const files = e.dataTransfer && e.dataTransfer.files ? Array.from(e.dataTransfer.files) : [];
      if (files.length === 0) return;

      const jsonFiles = files.filter((f) => f && f.name && f.name.toLowerCase().endsWith('.json'));
      if (jsonFiles.length === 0) {
        showToast(tr('toasts.dropJsonOnly'), true);
        return;
      }

      for (const file of jsonFiles) {
        try {
          if (typeof file.size === 'number' && file.size > 10 * 1024 * 1024) {
            showToast(`${file.name} (> 10 MB)`, true);
            continue;
          }
          const text = await file.text();
          await importProfileJsonText(text);
        } catch (err) {
          showToast((err && err.message) || tr('common.unknownError'), true);
        }
      }
    });
  }

  setupDragAndDropImport();
  init();
})();
