<#
.SYNOPSIS
    Frontend smoke test: Vite dev server + proxy + auth + protected API.

.DESCRIPTION
    Verifies the whole chain the browser would exercise, without a browser:
      1. Vite dev server serves index.html (has the #app mount point)
      2. /api is proxied to the backend (login through 5173 works)
      3. Protected endpoint returns 200 with a token and 401 without one
    Starts whatever is not already running, and stops only what it started.

.NOTES
    ASCII only: Windows PowerShell 5.1 reads BOM-less files as ANSI and corrupts non-ASCII.
    Usage:  powershell -NoProfile -ExecutionPolicy Bypass -File tools\smoke-web.ps1
#>
param(
    [string]$ApiUrl = 'http://127.0.0.1:5199',
    [string]$WebUrl = 'http://127.0.0.1:5173',
    [string]$UserName = 'admin',
    [string]$Password = 'Admin@12345'
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$webRoot = Join-Path $repoRoot 'web'
$dotnet = 'D:\01-DevEnv\dotnet10\dotnet.exe'

$startedApi = $false
$startedWeb = $false
$failures = @()

function Test-Port([int]$port) {
    return [bool](Get-NetTCPConnection -LocalPort $port -ErrorAction SilentlyContinue)
}

function Wait-Port([int]$port, [int]$seconds) {
    for ($i = 0; $i -lt $seconds; $i++) {
        if (Test-Port $port) { return $true }
        Start-Sleep -Seconds 1
    }
    return $false
}

try {
    # --- backend ---
    if (-not (Test-Port 5199)) {
        Write-Host '[1] starting api ...'
        Start-Process $dotnet -ArgumentList 'run', '--project', 'src\Wms.Api', '--no-build', '--urls', $ApiUrl -WorkingDirectory $repoRoot -WindowStyle Hidden | Out-Null
        $startedApi = $true
        if (-not (Wait-Port 5199 40)) { throw 'api did not listen on 5199' }
    }
    else { Write-Host '[1] api already running' }

    # --- frontend ---
    if (-not (Test-Port 5173)) {
        Write-Host '[2] starting vite dev server ...'
        # --host 127.0.0.1 is required: vite defaults to "localhost", which on Windows
        # often binds ::1 only, so probing http://127.0.0.1:5173 gets connection refused
        Start-Process 'cmd.exe' -ArgumentList '/c', 'npm run dev -- --port 5173 --host 127.0.0.1' -WorkingDirectory $webRoot -WindowStyle Hidden | Out-Null
        $startedWeb = $true
        if (-not (Wait-Port 5173 40)) { throw 'vite did not listen on 5173' }
    }
    else { Write-Host '[2] vite already running' }

    Start-Sleep -Seconds 3

    # --- check 1: index page ---
    try {
        $index = Invoke-WebRequest ($WebUrl + '/') -UseBasicParsing -TimeoutSec 10
        $hasApp = $index.Content -match 'id="app"'
        if ($index.StatusCode -eq 200 -and $hasApp) { Write-Host '[PASS] index page served with #app mount point' }
        else { $failures += 'index page missing mount point'; Write-Host '[FAIL] index page' }
    }
    catch { $failures += ('index page: ' + $_.Exception.Message); Write-Host '[FAIL] index page' }

    # --- check 2: login through the proxy ---
    $token = $null
    try {
        $login = Invoke-WebRequest ($WebUrl + '/api/auth/login') -Method Post -Body (@{ userName = $UserName; password = $Password } | ConvertTo-Json) -ContentType 'application/json' -UseBasicParsing -TimeoutSec 15
        $token = ($login.Content | ConvertFrom-Json).token
        if ($login.StatusCode -eq 200 -and $token) { Write-Host '[PASS] login through vite proxy returns a token' }
        else { $failures += 'login via proxy returned no token'; Write-Host '[FAIL] login via proxy' }
    }
    catch { $failures += ('login via proxy: ' + $_.Exception.Message); Write-Host '[FAIL] login via proxy' }

    # --- check 3: protected endpoint with token ---
    if ($token) {
        try {
            $materials = Invoke-WebRequest ($WebUrl + '/api/master-data/materials') -Headers @{ Authorization = 'Bearer ' + $token } -UseBasicParsing -TimeoutSec 15
            $count = ($materials.Content | ConvertFrom-Json).Count
            if ($materials.StatusCode -eq 200) { Write-Host ('[PASS] protected endpoint returns {0} materials' -f $count) }
            else { $failures += 'protected endpoint failed'; Write-Host '[FAIL] protected endpoint' }
        }
        catch { $failures += ('protected endpoint: ' + $_.Exception.Message); Write-Host '[FAIL] protected endpoint' }
    }

    # --- check 4: protected endpoint without token -> 401 ---
    try {
        Invoke-WebRequest ($WebUrl + '/api/master-data/materials') -UseBasicParsing -TimeoutSec 10 | Out-Null
        $failures += 'protected endpoint allowed anonymous access'
        Write-Host '[FAIL] anonymous access was allowed'
    }
    catch {
        $status = $_.Exception.Response.StatusCode.value__
        if ($status -eq 401) { Write-Host '[PASS] anonymous access rejected with 401' }
        else { $failures += ('anonymous access returned ' + $status); Write-Host ('[FAIL] anonymous access returned ' + $status) }
    }

    if ($failures.Count -eq 0) { Write-Host '=== SMOKE PASSED ===' -ForegroundColor Green }
    else { Write-Host ('=== SMOKE FAILED: ' + ($failures -join '; ')) -ForegroundColor Red; exit 1 }
}
finally {
    if ($startedWeb) { Get-NetTCPConnection -LocalPort 5173 -ErrorAction SilentlyContinue | ForEach-Object { Stop-Process -Id $_.OwningProcess -Force -ErrorAction SilentlyContinue } }
    if ($startedApi) { Get-NetTCPConnection -LocalPort 5199 -ErrorAction SilentlyContinue | ForEach-Object { Stop-Process -Id $_.OwningProcess -Force -ErrorAction SilentlyContinue } }
}
