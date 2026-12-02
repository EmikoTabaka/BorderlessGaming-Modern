# Third-Party Notices

Borderless Gaming Modern is licensed under the **GNU General Public License v2.0** (`LICENSE`).
Self-contained binary distributions (`dist/BorderlessGaming-win-x64`) bundle or depend on the runtime third-party components listed in Sections 1–5. Development and test-only packages listed in Section 6 are used solely when running the test suite and are **not** shipped in release distributions.

---

## 1. Upstream Project
- **Borderless Gaming (v9.6.0)**
  - **Copyright:** Copyright © 2014-2018 Andrew Sampson (`andrewmd5`)
  - **License:** GNU General Public License v2.0 (`GPL-2.0`, see `LICENSE`)
  - **Website:** https://github.com/andrewmd5/Borderless-Gaming
  - **Role:** Original codebase upon which Borderless Gaming Modern (.NET 8 x64 fork by EmikoTabaka) is derived.

---

## 2. Microsoft .NET 8 Runtime & Windows Desktop Runtime
- **Components:** `Microsoft.NETCore.App.Runtime.win-x64` (`8.0.34`) and `Microsoft.WindowsDesktop.App.Runtime.win-x64` (`8.0.34`, self-contained `win-x64`), including bundled runtime assemblies such as `System.CodeDom.dll`
- **Copyright:** Copyright (c) .NET Foundation and Contributors / Microsoft Corporation
- **License:** MIT License
- **Website:** https://github.com/dotnet/runtime / https://github.com/dotnet/windowsdesktop
- **Additional Notices:** Upstream third-party permissive notices embedded inside the .NET 8 runtime `THIRD-PARTY-NOTICES.TXT` (including Zlib, Brotli, xxHash, Unicode data, and Json.NET) are GPLv2-compatible and preserved in the NuGet runtime packs (`Microsoft.NETCore.App.Runtime.win-x64`).

### Verbatim MIT License (`Microsoft.NETCore.App.Runtime.win-x64` / `Microsoft.WindowsDesktop.App.Runtime.win-x64`)

```text
The MIT License (MIT)

Copyright (c) .NET Foundation and Contributors

All rights reserved.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

---

## 3. Microsoft Edge WebView2 SDK (`Microsoft.Web.WebView2`) & `WebView2Loader.dll`
- **Version:** `1.0.2903.40`
- **Copyright:** Copyright (C) Microsoft Corporation. All rights reserved.
- **License:** 3-Clause BSD License (`LICENSE.txt` in `Microsoft.Web.WebView2` `1.0.2903.40`)
- **Website:** https://aka.ms/webview
- **Notes:** Bundles the native `win-x64` loader (`WebView2Loader.dll`) and managed `Microsoft.Web.WebView2.Core.dll` / `Microsoft.Web.WebView2.WinForms.dll` assemblies, using the Evergreen WebView2 Runtime installed on Windows 10 / Windows 11.

### Verbatim `LICENSE.txt` (`Microsoft.Web.WebView2` `1.0.2903.40`)

```text
Copyright (C) Microsoft Corporation. All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are
met:

   * Redistributions of source code must retain the above copyright
notice, this list of conditions and the following disclaimer.
   * Redistributions in binary form must reproduce the above
copyright notice, this list of conditions and the following disclaimer
in the documentation and/or other materials provided with the
distribution.
   * The name of Microsoft Corporation, or the names of its contributors 
may not be used to endorse or promote products derived from this
software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS
"AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT
LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR
A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT
OWNER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL,
SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT
LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE,
DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY
THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
(INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```

### Verbatim `NOTICE.txt` (`Microsoft.Web.WebView2` `1.0.2903.40`)

```text
NOTICES AND INFORMATION
Do Not Translate or Localize

This software incorporates material from third parties. Microsoft makes certain
open source code available at https://3rdpartysource.microsoft.com, or you may
send a check or money order for US $5.00, including the product name, the open
source component name, and version number, to:

Source Code Compliance Team
Microsoft Corporation
One Microsoft Way
Redmond, WA 98052
USA

Notwithstanding any other terms, you may reverse engineer this software to the
extent required to debug changes to any libraries licensed under the GNU Lesser
General Public License.

----------------------------------------------------------------

Antlr3.Runtime 3.5.2-rc1 - BSD 3-Clause

[The "BSD license"]
Copyright (c) 2011 The ANTLR Project
All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions
are met:

 1. Redistributions of source code must retain the above copyright
    notice, this list of conditions and the following disclaimer.
 2. Redistributions in binary form must reproduce the above copyright
    notice, this list of conditions and the following disclaimer in the
    documentation and/or other materials provided with the distribution.
 3. Neither the name of the copyright holder nor the names of its
    contributors may be used to endorse or promote products derived from
    this software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE AUTHOR ``AS IS'' AND ANY EXPRESS OR
IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED WARRANTIES
OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE DISCLAIMED.
IN NO EVENT SHALL THE AUTHOR BE LIABLE FOR ANY DIRECT, INDIRECT,
INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT
NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE,
DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY
THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
(INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF
THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.

---------------------------------------------------------

---------------------------------------------------------

StringTemplate4 4.0.9-rc1 - BSD 3-Clause

[The "BSD license"]
Copyright (c) 2011 The ANTLR Project
All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions
are met:

 1. Redistributions of source code must retain the above copyright
    notice, this list of conditions and the following disclaimer.
 2. Redistributions in binary form must reproduce the above copyright
    notice, this list of conditions and the following disclaimer in the
    documentation and/or other materials provided with the distribution.
 3. Neither the name of the copyright holder nor the names of its
    contributors may be used to endorse or promote products derived from
    this software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE AUTHOR ``AS IS'' AND ANY EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE ARE DISCLAIMED.
IN NO EVENT SHALL THE AUTHOR BE LIABLE FOR ANY DIRECT, INDIRECT,
INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT
NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE,
DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY
THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
(INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF
THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.

---------------------------------------------------------
```

---

## 4. TaskScheduler (`Microsoft.Win32.TaskScheduler`)
- **Version:** `2.11.0`
- **Copyright:** Copyright © 2002-2024 David Hall
- **License:** MIT License
- **Website:** https://github.com/dahall/taskscheduler

### Verbatim MIT License (`TaskScheduler`)

```text
The MIT License (MIT)

Copyright (c) 2002-2024 David Hall

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

---

## 5. Transitive Microsoft .NET Windows Runtime Libraries (NuGet & Runtime Pack)
- **Components:**
  - `Microsoft.Win32.Registry` (`5.0.0`) — transitive NuGet dependency of `TaskScheduler`
  - `System.Diagnostics.EventLog` (`8.0.0`) — transitive NuGet dependency of `TaskScheduler`
  - `System.Security.AccessControl` (`6.0.1`) — transitive NuGet dependency of `TaskScheduler` and `Microsoft.Win32.Registry`
  - `System.Security.Principal.Windows` (`5.0.0`) — transitive NuGet dependency of `Microsoft.Win32.Registry`
  - `System.CodeDom` (`8.0.0`, `System.CodeDom.dll`) — bundled via `Microsoft.WindowsDesktop.App.Runtime.win-x64` (`8.0.34`)
- **Copyright:** Copyright (c) .NET Foundation and Contributors / Microsoft Corporation
- **License:** MIT License (identical verbatim MIT License text as reproduced in Section 2)
- **Website:** https://github.com/dotnet/runtime

---

## 6. Development & Test-Only Dependencies (Not Shipped in `dist/` Release Archives)
The following packages are referenced solely by `BorderlessGaming.Tests` during local/CI test execution and are **not** linked into `BorderlessGaming.exe` or distributed in `dist/BorderlessGaming-win-x64` / `BorderlessGaming-win-x64.zip`:

- **xUnit.net (`xunit` `2.9.2`, `xunit.runner.visualstudio` `2.8.2`, plus `xunit.core` `2.9.2`, `xunit.assert` `2.9.2`, `xunit.analyzers` `1.16.0`, `xunit.abstractions` `2.0.3`, `xunit.extensibility.core` `2.9.2`, `xunit.extensibility.execution` `2.9.2`)**
  - **Copyright:** Copyright (C) .NET Foundation
  - **License:** Apache License, Version 2.0 (`Apache-2.0`, https://www.apache.org/licenses/LICENSE-2.0)
  - **Website:** https://github.com/xunit/xunit
- **Microsoft.NET.Test.Sdk (`17.11.1`, incl. `Microsoft.TestPlatform.ObjectModel` `17.11.1`, `Microsoft.TestPlatform.TestHost` `17.11.1`, `Microsoft.CodeCoverage` `17.11.1`, and `System.Reflection.Metadata` `1.6.0`)**
  - **Copyright:** Copyright © Microsoft Corporation
  - **License:** MIT License
  - **Website:** https://github.com/microsoft/vstest
- **Json.NET (`Newtonsoft.Json` `13.0.1`, transitive dependency of `Microsoft.TestPlatform.TestHost`)**
  - **Copyright:** Copyright (c) 2007 James Newton-King
  - **License:** MIT License
  - **Website:** https://www.newtonsoft.com/json
