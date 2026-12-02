# Copyright (c) 2026 EmikoTabaka
# Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
param(
    [string]$Version = "1.0.0"
)

$ErrorActionPreference = "Stop"

$cleanVersion = if ([string]::IsNullOrWhiteSpace($Version)) { "1.0.0" } else { $Version.Trim() }
if ($cleanVersion.StartsWith("v", [System.StringComparison]::OrdinalIgnoreCase)) {
    $cleanVersion = $cleanVersion.Substring(1).Trim()
}

# Strip SemVer prerelease (-...) and build metadata (+...) for 4-part Win32 AssemblyVersion/FileVersion
$numericCore = ($cleanVersion -split '[-+]', 2)[0]
if ($numericCore -notmatch '^\d+(?:\.\d+){0,3}$') {
    throw "Invalid -Version '$Version'. Expected semantic version like '1.0.0' or 'v1.2.3'."
}

$parts = @($numericCore.Split('.'))
foreach ($part in $parts) {
    $num = 0
    if (-not [int]::TryParse($part, [ref]$num) -or $num -lt 0 -or $num -gt 65535) {
        throw "Invalid numeric version component '$part' in -Version '$Version' (must be 0..65535)."
    }
}
while ($parts.Count -lt 4) {
    $parts += "0"
}
$fourPart = $parts -join "."

$repoRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$userDotnet = Join-Path $env:USERPROFILE ".dotnet"

if (Test-Path (Join-Path $userDotnet "dotnet.exe")) {
    $env:DOTNET_ROOT = $userDotnet
    $env:PATH = "$userDotnet;$env:PATH"
}

$testProj = Join-Path $repoRoot "BorderlessGaming.Tests\BorderlessGaming.Tests.csproj"
$appProj = Join-Path $repoRoot "BorderlessGaming\BorderlessGaming.csproj"
$distRoot = Join-Path $repoRoot "dist"
$publishDir = Join-Path $distRoot "BorderlessGaming-win-x64"
$zipPath = Join-Path $distRoot "BorderlessGaming-win-x64.zip"

Write-Host "=== Publishing version $cleanVersion (AssemblyVersion / FileVersion: $fourPart) ==="

Write-Host "=== Step 1: Running xUnit tests (Release) ==="
dotnet test $testProj -c Release -m:1 `
    -p:Version=$cleanVersion `
    -p:AssemblyVersion=$fourPart `
    -p:FileVersion=$fourPart `
    -p:InformationalVersion=$cleanVersion
if ($LASTEXITCODE -ne 0) {
    throw "dotnet test failed with exit code $LASTEXITCODE."
}

Write-Host "=== Step 2: Cleaning dist directory ==="
if (Test-Path $publishDir) {
    Remove-Item $publishDir -Recurse -Force
}
if (Test-Path $zipPath) {
    Remove-Item $zipPath -Force
}
New-Item -ItemType Directory -Path $publishDir -Force | Out-Null

Write-Host "=== Step 3: Publishing self-contained win-x64 Release ==="
dotnet publish $appProj `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishReadyToRun=true `
    -p:PublishTrimmed=false `
    -p:DebugType=none `
    -p:DebugSymbols=false `
    -p:CopyOutputSymbolsToPublishDirectory=false `
    -p:Version=$cleanVersion `
    -p:AssemblyVersion=$fourPart `
    -p:FileVersion=$fourPart `
    -p:InformationalVersion=$cleanVersion `
    -o $publishDir
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE."
}

# Remove any third-party .pdb files if copied by NuGet packages
Get-ChildItem -Path $publishDir -Recurse -Filter "*.pdb" -File | ForEach-Object {
    Remove-Item $_.FullName -Force
}

$remainingPdbs = Get-ChildItem -Path $publishDir -Recurse -Filter "*.pdb" -File
if ($remainingPdbs.Count -gt 0) {
    throw "Unexpected .pdb files found in publish output."
}

# Remove duplicate runtimes\win-x64\native\WebView2Loader.dll when root loader exists
# (Microsoft.Web.WebView2.Core.dll falls back to LoadLibrary("WebView2Loader.dll") in app root)
$webViewLoaderRoot = Join-Path $publishDir "WebView2Loader.dll"
$webViewLoaderNative = Join-Path $publishDir "runtimes\win-x64\native\WebView2Loader.dll"
if ((Test-Path $webViewLoaderRoot) -and (Test-Path $webViewLoaderNative)) {
    Remove-Item $webViewLoaderNative -Force
    $runtimesDir = Join-Path $publishDir "runtimes"
    foreach ($dir in @(
        (Join-Path $runtimesDir "win-x64\native"),
        (Join-Path $runtimesDir "win-x64"),
        $runtimesDir
    )) {
        if ((Test-Path $dir) -and ((Get-ChildItem -Path $dir -Force).Count -eq 0)) {
            Remove-Item $dir -Force
        }
    }
}

Write-Host "=== Step 4: Verifying required release assets ==="
$requiredRelativePaths = @(
    "BorderlessGaming.exe",
    "UI\index.html",
    "UI\styles.css",
    "UI\app.js",
    "UI\i18n.js",
    "Languages\pl.json",
    "Languages\en.json",
    "Languages\de.json",
    "Languages\es.json",
    "Languages\fr.json",
    "Languages\it.json",
    "Languages\ja.json",
    "Languages\ko.json",
    "Languages\ru.json",
    "Languages\sl.json",
    "Languages\zh-cn.json",
    "Languages\zh-tw.json",
    "Languages\readme-how-to-translate.md",
    "LICENSE",
    "THIRD_PARTY_NOTICES.md"
)

foreach ($rel in $requiredRelativePaths) {
    $full = Join-Path $publishDir $rel
    if (-not (Test-Path $full)) {
        throw "Required release asset missing: $rel"
    }
}

if (-not (Test-Path $webViewLoaderRoot)) {
    throw "Required runtime asset missing: WebView2Loader.dll"
}
if (Test-Path $webViewLoaderNative) {
    throw "Unexpected duplicate WebView2Loader.dll found in runtimes\win-x64\native\."
}

Write-Host "=== Step 5: Creating zip archive ==="
Compress-Archive -Path (Join-Path $publishDir "*") -DestinationPath $zipPath -Force

$shaPath = "$zipPath.sha256"
$hash = (Get-FileHash -Path $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash *BorderlessGaming-win-x64.zip" | Out-File -FilePath $shaPath -Encoding ascii -NoNewline

$zipInfo = Get-Item $zipPath
$fileCount = (Get-ChildItem -Path $publishDir -Recurse -File).Count
$zipSizeMb = [Math]::Round($zipInfo.Length / 1MB, 2)
Write-Host ("Published {0} files to {1}" -f $fileCount, $publishDir)
Write-Host ("Created archive {0} ({1} MB)" -f $zipPath, $zipSizeMb)
Write-Host ("Created checksum {0} ({1})" -f $shaPath, $hash)

if ($env:GITHUB_ACTIONS -ne "true") {
    $appReadyDir = Join-Path $repoRoot "App-Ready"
    Write-Host "=== Step 6: Syncing local App-Ready directory ==="
    New-Item -ItemType Directory -Path $appReadyDir -Force | Out-Null
    Get-ChildItem -Path $appReadyDir -Force | Where-Object {
        $_.Name -notin @("data", "portable.flag", "portable.txt", ".portable")
    } | Remove-Item -Recurse -Force
    Copy-Item -Path (Join-Path $publishDir "*") -Destination $appReadyDir -Recurse -Force
    Write-Host ("Synced {0} files to {1}" -f $fileCount, $appReadyDir)
}
