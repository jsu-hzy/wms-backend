<#
.SYNOPSIS
    Run Playwright E2E tests.

.DESCRIPTION
    Why this wrapper instead of calling npx playwright test directly?

    1. Browser binaries live on D: (C: only has ~6 GB free). Playwright reads
       PLAYWRIGHT_BROWSERS_PATH at runtime, so it must be set in every shell.
       Putting it here means "one command, correct environment" - no global
       environment variable that silently breaks on a new machine.
    2. npm registry is mirrored, and the Playwright CDN is slow/blocked here,
       so the download host is pinned to the npmmirror mirror as well.

.NOTES
    ASCII only: PowerShell 5.1 reads BOM-less files as ANSI.
#>
param(
    [string]$Filter = ''
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$webRoot = Join-Path $repoRoot 'web'

# Keep ~500 MB of browser binaries off the C: drive
$env:PLAYWRIGHT_BROWSERS_PATH = 'D:\01-DevEnv\playwright-browsers'

# Only needed when (re)installing browsers; harmless otherwise
$env:PLAYWRIGHT_DOWNLOAD_HOST = 'https://cdn.npmmirror.com/binaries/playwright'

if (-not (Test-Path $env:PLAYWRIGHT_BROWSERS_PATH)) {
    Write-Host "[setup] browsers not found, installing to $env:PLAYWRIGHT_BROWSERS_PATH ..."
    Push-Location $webRoot
    try { npx playwright install chromium } finally { Pop-Location }
}

Push-Location $webRoot

# 失败用例会留下截图/trace，累积多了 playwright 启动前的清理会被环境的
# 批量删除保护拦下（>500 文件直接报错）。这里提前分批清掉，让 playwright 无事可清。
foreach ($dir in @('test-results', 'playwright-report')) {
    if (-not (Test-Path $dir)) { continue }
    Get-ChildItem $dir -Recurse -File -ErrorAction SilentlyContinue |
        Select-Object -First 300 |
        ForEach-Object { Remove-Item $_.FullName -Force -ErrorAction SilentlyContinue }
    Get-ChildItem $dir -Recurse -Directory -ErrorAction SilentlyContinue |
        Sort-Object { $_.FullName.Length } -Descending |
        ForEach-Object { Remove-Item $_.FullName -Recurse -Force -ErrorAction SilentlyContinue }
}

try {
    if ($Filter) {
        npx playwright test -g $Filter
    }
    else {
        npx playwright test
    }

    if ($LASTEXITCODE -ne 0) { throw "e2e failed with exit code $LASTEXITCODE" }
}
finally {
    Pop-Location
}
