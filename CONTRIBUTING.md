# Contributing to Borderless Gaming Modern

Thank you for helping improve **Borderless Gaming Modern (.NET 8 `win-x64`)**!

## Prerequisites

- **Windows 10 / 11 (x64)**
- **.NET 8 SDK (`win-x64`)**
- **Microsoft Edge WebView2 Runtime** (pre-installed on Windows 10/11)
- **Node.js 20+** (optional, for `node --check` JS syntax verification)

## Local Build, Test & Packaging

```powershell
# Restore & build solution
dotnet restore .\BorderlessGaming.sln
dotnet build .\BorderlessGaming\BorderlessGaming.csproj -c Release -r win-x64

# Run xUnit test suite
dotnet test .\BorderlessGaming.Tests\BorderlessGaming.Tests.csproj -c Release -m:1 --verbosity normal

# Verify WebView2 JavaScript syntax
node --check .\BorderlessGaming\UI\i18n.js
node --check .\BorderlessGaming\UI\app.js

# Build self-contained release folder + zip (dist/)
.\publish-x64.ps1
```

## Localization (`Languages/`) Guidelines

- All 12 built-in language packs live inside the unified top-level `Languages/` directory (`en.json`, `pl.json`, `de.json`, `es.json`, `fr.json`, `it.json`, `ja.json`, `ko.json`, `ru.json`, `sl.json`, `zh-cn.json`, `zh-tw.json`), along with [Languages/readme-how-to-translate.md](Languages/readme-how-to-translate.md).
- Keep all built-in dictionaries strictly **1:1 key-matched** and placeholder-matched against `en.json` — `LocalizationParityTests` enforces `_meta` fields, key/placeholder parity across all 12 packs, empty-value rejection, and codebase-wide key usage across `index.html`, `app.js`, and C# backend resources (zero missing or dead keys).
- **Never** add comments (`//` or `/* */`) inside `.json` files.

## Licensing, Notices & Security

This repository is licensed under the **GNU General Public License, Version 2 (GPLv2)** (see [LICENSE](LICENSE)).

- Preserve all upstream copyright and license headers untouched.
- Mark any newly modified upstream file with a prominent GPLv2 Section 2(a) modification comment below existing upstream headers.
- Include the GPLv2 copyright header in newly created non-JSON source files.
- Review [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) when adding or updating NuGet dependencies (GPLv2-only compatibility required).
- For vulnerability reports, follow [SECURITY.md](SECURITY.md) instead of opening a public issue.
