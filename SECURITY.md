# Security Policy

## Supported Versions

| Version | Supported | Notes |
| :--- | :---: | :--- |
| **v1.0.x** (`.NET 8 win-x64`) | ✅ | Active security fixes and maintenance |
| `< 1.0` / Legacy `v9.6.0` (`.NET Framework 4.8`) | ❌ | Unsupported upstream / legacy builds |

---

## Reporting a Vulnerability

Please **do not** open a public GitHub Issue for security vulnerabilities, UAC/privilege-escalation findings, or remote code execution reports.

Report vulnerabilities privately through **GitHub Security Advisories**:

- https://github.com/EmikoTabaka/BorderlessGaming-Modern/security/advisories/new

Include in your report:

1. Affected version (`v1.0.x`), commit hash (if built from source), and installation mode (`Standard` or `Portable`).
2. Detailed reproduction steps or minimal proof-of-concept configuration.
3. Assessment of the impact and attack prerequisites (e.g., whether local file modification or user interaction is required).

We aim to acknowledge reports within **72 hours** and provide a coordinated fix or mitigation guidance once reproduced.

---

## Security Architecture & Boundaries

- **Least Privilege (`asInvoker`):** `BorderlessGaming.exe` launches under standard user privileges by default. When targeting Administrator-elevated windows blocked by Windows UIPI (`ERROR_ACCESS_DENIED`), the UI surfaces a clear warning and an optional user-initiated UAC restart (`--restart`).
- **WebView2 Host Isolation:** Embedded UI assets and extracted process icons are served from dedicated virtual hostnames (`https://app.borderless/` and `https://icons.borderless.local/`) mapped with `CoreWebView2HostResourceAccessKind.DenyCors`. External navigation is intercepted and delegated to explicit user-triggered `ShellExecute` HTTP(S) links.
- **No Unsolicited Network Telemetry:** Game discovery (Steam, Epic Games, GOG Galaxy, Xbox / PC Game Pass) scans strictly local manifests and registry keys offline. The only network request performed by the application is the optional, throttled GitHub Releases version check against `EmikoTabaka/BorderlessGaming-Modern`.
- **Untrusted Input Hardening:** All JSON profile imports (`ProfileSerializationService`), settings (`ModernSettingsStore`), language dictionaries (`LanguageCatalogService`), and game manifests (`VdfParser` / XML) validate paths cleanly, ignore comments/malformed payloads safely, clamp out-of-range delays, and explicitly block `Realtime` CPU process priority to preserve system stability.
- **Binary Integrity & VirusTotal:** Every GitHub Release publishes `BorderlessGaming-win-x64.zip.sha256` alongside VirusTotal verification details: when a release archive has been submitted via CI (`VT_API_KEY`), the release notes link the public VirusTotal file report (`https://www.virustotal.com/gui/file/<SHA256>`); otherwise, users can search the SHA-256 hash or upload the archive at https://www.virustotal.com/gui/home/search before executing unsigned community binaries.
