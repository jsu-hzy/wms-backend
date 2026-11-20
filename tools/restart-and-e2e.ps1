<#
.SYNOPSIS
    Restart API/web servers and run E2E in one short command.

.DESCRIPTION
    Why kill the old processes first: web/playwright.config.ts sets
    webServer.reuseExistingServer = true. When 5173 or 5199 is already taken,
    Playwright reuses the OLD process, so "test after code change" would
    actually test stale binaries. Ports must be released before the run.

    Usage:
        tools\restart-and-e2e.cmd
        tools\restart-and-e2e.cmd -Filter "u2"

    Output:
        tools\e2e-restart.log
        tools\e2e-restart.log.err

.NOTES
    ASCII only: PowerShell 5.1 reads BOM-less files as ANSI.
    Async by design: returns right after kicking off the run; poll the logs.
#>
param(
    [string]$Filter = ''
)

$log = Join-Path $PSScriptRoot 'e2e-restart.log'
$err = Join-Path $PSScriptRoot 'e2e-restart.log.err'

# 1. Remove stale logs so a previous failure is not misread as this run.
foreach ($f in @($log, $err)) {
    if (Test-Path $f) { Remove-Item $f -Force -ErrorAction SilentlyContinue }
}

# 2. Release ports: by port owner first, then by process name as fallback.
foreach ($port in 5173, 5199) {
    Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue |
        ForEach-Object { Stop-Process -Id $_.OwningProcess -Force -ErrorAction SilentlyContinue }
}
Get-Process -Name 'Wms.Api' -ErrorAction SilentlyContinue |
    Stop-Process -Force -ErrorAction SilentlyContinue

Start-Sleep -Seconds 2

# 3. Hand off to run-e2e.ps1 (it owns the Playwright paths; webServer relaunches both apps).
$runnerArgs = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $PSScriptRoot 'run-e2e.ps1'))
if ($Filter) { $runnerArgs += @('-Filter', $Filter) }

$p = Start-Process 'powershell.exe' -ArgumentList $runnerArgs `
    -RedirectStandardOutput $log -RedirectStandardError $err `
    -WindowStyle Hidden -PassThru

Write-Host "[e2e] kicked pid=$($p.Id)"
Write-Host "[e2e] log: $log"
Write-Host "[e2e] err: $err"
