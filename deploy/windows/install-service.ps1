<#
.SYNOPSIS
    Installs and starts ChurchReader as an automatic-start Windows Service with auto-restart on failure.
    Run in an elevated (Administrator) PowerShell window from the extracted ChurchReader folder.
#>
param(
    [string]$ServiceName = "ChurchReader",
    [int]$Port = 5000,
    [switch]$SetNetworkPrivate
)

$ErrorActionPreference = 'Stop'

$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(
    [Security.Principal.WindowsBuiltInRole]::Administrator
)
if (-not $isAdmin) {
    Write-Error "Please run install-service.ps1 in an Administrator PowerShell window."
    exit 1
}

$AppRoot = $PSScriptRoot
$Exe = Join-Path $AppRoot 'ChurchReader.Server.exe'
$DbPath = Join-Path $AppRoot 'data\churchreader.db'

if (-not (Test-Path $Exe)) {
    Write-Error "ChurchReader.Server.exe not found at $Exe"
    exit 1
}

if (Test-Path $DbPath) {
    $dbSizeMb = [math]::Round((Get-Item $DbPath).Length / 1MB, 2)
    Write-Host "Found bundled database: $DbPath ($dbSizeMb MB)" -ForegroundColor Green
} else {
    Write-Warning "No bundled database found at $DbPath; ChurchReader will initialize a fresh database on startup."
}

# Stop and remove existing service if reinstalling/upgrading
$existingSvc = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if ($existingSvc) {
    Write-Host "Stopping existing service '$ServiceName'..."
    if ($existingSvc.Status -ne 'Stopped') {
        Stop-Service -Name $ServiceName -Force
        $existingSvc.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(15))
    }
    sc.exe delete $ServiceName | Out-Null
    Start-Sleep -Seconds 2
}

$binPath = "`"$Exe`" --urls http://0.0.0.0:$Port"
Write-Host "Creating Windows Service '$ServiceName'..."
sc.exe create $ServiceName binPath= $binPath start= auto DisplayName= "ChurchReader Liturgical Server" | Out-Null
sc.exe description $ServiceName "Local-network Coptic liturgical prayer reader and tablet sync server." | Out-Null
# Automatically restart 5 seconds after any crash
sc.exe failure $ServiceName reset= 86400 actions= restart/5000/restart/5000/restart/10000 | Out-Null

# Configure Windows Defender Firewall
$fwScript = Join-Path $AppRoot 'configure-firewall.ps1'
if (Test-Path $fwScript) {
    & $fwScript -Port $Port -SetActiveProfilesToPrivate:$SetNetworkPrivate
}

Write-Host "Starting service '$ServiceName'..."
Start-Service -Name $ServiceName
Start-Sleep -Seconds 2

$svc = Get-Service -Name $ServiceName
Write-Host "Service status: $($svc.Status)" -ForegroundColor Cyan

# Verify health endpoint
try {
    $health = Invoke-RestMethod -Uri "http://127.0.0.1:$Port/api/health" -TimeoutSec 10
    Write-Host "Health check passed: $($health.status) ($($health.service))" -ForegroundColor Green
} catch {
    Write-Warning "Health check did not respond yet on http://127.0.0.1:$Port/api/health: $_"
}

$ips = Get-NetIPAddress -AddressFamily IPv4 -ErrorAction SilentlyContinue |
    Where-Object { $_.IPAddress -notlike '127.*' -and $_.IPAddress -notlike '169.254.*' } |
    Select-Object -ExpandProperty IPAddress

Write-Host ""
Write-Host "ChurchReader is installed and running!" -ForegroundColor Green
foreach ($ip in $ips) {
    Write-Host "  Tablet URL : http://${ip}:$Port/" -ForegroundColor Yellow
    Write-Host "  Admin URL  : http://${ip}:$Port/admin  (default PIN in appsettings.Production.json)" -ForegroundColor Yellow
}
