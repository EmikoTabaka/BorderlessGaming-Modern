// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
(() => {
  'use strict';

  const RESERVED_KEYS = new Set(['__proto__', 'constructor', 'prototype']);
  const dictionaries = Object.create(null);
  const bootFallback = Object.assign(Object.create(null), {
    'common.modalDefault': 'Dialog',
    'common.cancel': 'Cancel',
    'common.confirm': 'Confirm',
    'common.close': 'Close',
    'common.bridgeUnavailable': 'WebView2 host bridge is unavailable.',
    'common.unknownError': 'Unknown backend error',
    'apps.refreshTitle': 'Refresh Applications'
  });
  let currentLang = 'en';

  function setDictionary(lang, flatDict) {
    const rawCode = String(lang || 'en').trim().toLowerCase() || 'en';
    const code = RESERVED_KEYS.has(rawCode) ? 'en' : rawCode;
    const dict = Object.create(null);
    if (flatDict && typeof flatDict === 'object') {
      for (const [k, v] of Object.entries(flatDict)) {
        if (!RESERVED_KEYS.has(k) && typeof v === 'string') {
          dict[k] = v;
        }
      }
    }
    dictionaries[code] = dict;
    currentLang = code;
    document.documentElement.lang = code;
    return dictionaries[code];
  }

  function t(key, vars = null) {
    const safeKey = typeof key === 'string' ? key : String(key ?? '');
    if (RESERVED_KEYS.has(safeKey)) {
      return safeKey;
    }
    const dict = (Object.prototype.hasOwnProperty.call(dictionaries, currentLang) && dictionaries[currentLang]) || Object.create(null);
    const fallback = (Object.prototype.hasOwnProperty.call(dictionaries, 'en') && dictionaries.en) || Object.create(null);
    let str = Object.prototype.hasOwnProperty.call(dict, safeKey)
      ? dict[safeKey]
      : (Object.prototype.hasOwnProperty.call(fallback, safeKey)
        ? fallback[safeKey]
        : (Object.prototype.hasOwnProperty.call(bootFallback, safeKey) ? bootFallback[safeKey] : safeKey));
    if (vars && typeof vars === 'object') {
      for (const [k, v] of Object.entries(vars)) {
        str = str.split(`{${k}}`).join(String(v ?? ''));
      }
    }
    return str;
  }

  function applyToDom(root = document) {
    if (!root) return;
    root.querySelectorAll('[data-i18n]').forEach((el) => {
      const key = el.getAttribute('data-i18n');
      if (key) el.textContent = t(key);
    });
    root.querySelectorAll('[data-i18n-placeholder]').forEach((el) => {
      const key = el.getAttribute('data-i18n-placeholder');
      if (key) el.setAttribute('placeholder', t(key));
    });
    root.querySelectorAll('[data-i18n-title]').forEach((el) => {
      const key = el.getAttribute('data-i18n-title');
      if (key) el.setAttribute('title', t(key));
    });
    root.querySelectorAll('[data-i18n-aria-label]').forEach((el) => {
      const key = el.getAttribute('data-i18n-aria-label');
      if (key) el.setAttribute('aria-label', t(key));
    });
  }

  function getLanguage() {
    return currentLang;
  }

  window.I18n = {
    setDictionary,
    t,
    applyToDom,
    getLanguage
  };
})();
