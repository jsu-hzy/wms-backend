<#
.SYNOPSIS
    One-command acceptance check: build + test + reconcile + reports.

.DESCRIPTION
    Why a script? "It compiles" is not acceptance. Acceptance is four things at once:
    zero warnings/errors, all domain tests green, inventory reconciliation shows zero
    mismatch, and report views are queryable. Running those by hand tends to skip the
    reconciliation step, so it is scripted here.

.NOTES
    ASCII-only on purpose: Windows PowerShell 5.1 reads BOM-less files as ANSI,
    which corrupts non-ASCII characters and breaks parsing.
#>
param(
    [string]$BaseUrl = 'http://127.0.0.1:5199',
    [string]$UserName = 'admin',
    [string]$Password = 'Admin@12345'
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot

# Must use the .NET 10 SDK on D: - the one on PATH is 9.0.302 and global.json pins 10.
$dotnet = 'D:\01-DevEnv\dotnet10\dotnet.exe'
if (-not (Test-Path $dotnet)) { throw "dotnet 10 not found at $dotnet" }

Push-Location $repoRoot
$api = $null
$errors = @()

try {
    Write-Host '=== 1/4 build ===' -ForegroundColor Cyan
    & $dotnet build Wms.slnx --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw 'build failed' }

    Write-Host '=== 2/4 domain tests ===' -ForegroundColor Cyan
    & $dotnet test tests\Wms.Domain.Tests --no-build --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw 'tests failed' }

    Write-Host '=== 3/4 start api ===' -ForegroundColor Cyan
    $api = Start-Process $dotnet -ArgumentList 'run', '--project', 'src\Wms.Api', '--no-build', '--urls', $BaseUrl -PassThru -WindowStyle Hidden

    $ready = $false
    for ($i = 0; $i -lt 40; $i++) {
        Start-Sleep -Milliseconds 700
        try {
            Invoke-RestMethod ($BaseUrl + '/health') -TimeoutSec 2 | Out-Null
            $ready = $true
            break
        }
        catch { }
    }
    if (-not $ready) { throw 'api did not start' }

    $login = Invoke-RestMethod ($BaseUrl + '/api/auth/login') -Method Post -Body (@{ userName = $UserName; password = $Password } | ConvertTo-Json) -ContentType 'application/json' -TimeoutSec 10
    $headers = @{ Authorization = 'Bearer ' + $login.token }

    Write-Host '=== 4/4 reconcile + reports ===' -ForegroundColor Cyan
    $reconcile = Invoke-RestMethod ($BaseUrl + '/api/inventory/reconcile') -Headers $headers -TimeoutSec 30
    $onHand = Invoke-RestMethod ($BaseUrl + '/api/reports/inventory-onhand') -Headers $headers -TimeoutSec 30
    $daily = Invoke-RestMethod ($BaseUrl + '/api/reports/transaction-daily?days=7') -Headers $headers -TimeoutSec 30
    $progress = Invoke-RestMethod ($BaseUrl + '/api/reports/pick-progress') -Headers $headers -TimeoutSec 30

    Write-Host ('reconcile: groups={0} mismatches={1} onHandSum={2} deltaSum={3}' -f $reconcile.comparedGroups, $reconcile.mismatchCount, $reconcile.totalOnHand, $reconcile.totalTransactionDelta)
    Write-Host ('reports:   onHand={0} daily={1} progress={2}' -f $onHand.Count, $daily.Count, $progress.Count)

    if ($reconcile.mismatchCount -ne 0) {
        $reconcile.mismatches | Format-Table | Out-String | Write-Host
        $errors += ('reconcile mismatch: ' + $reconcile.mismatchCount)
    }

    if ($errors.Count -gt 0) { throw ($errors -join '; ') }

    Write-Host '=== ACCEPTANCE PASSED ===' -ForegroundColor Green
}
catch {
    Write-Host ('!!! ACCEPTANCE FAILED: ' + $_.Exception.Message) -ForegroundColor Red
    exit 1
}
finally {
    if ($api -and -not $api.HasExited) { Stop-Process -Id $api.Id -Force -ErrorAction SilentlyContinue }
    Get-NetTCPConnection -LocalPort ([uri]$BaseUrl).Port -ErrorAction SilentlyContinue | ForEach-Object { Stop-Process -Id $_.OwningProcess -Force -ErrorAction SilentlyContinue }
    Pop-Location
}
