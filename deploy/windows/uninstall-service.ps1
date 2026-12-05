<#
.SYNOPSIS
    Stops and removes the ChurchReader Windows Service. Does NOT delete data\churchreader.db.
#>
param(
    [string]$ServiceName = "ChurchReader"
)

$ErrorActionPreference = 'Stop'

$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(
    [Security.Principal.WindowsBuiltInRole]::Administrator
)
if (-not $isAdmin) {
    Write-Error "Please run uninstall-service.ps1 in an Administrator PowerShell window."
    exit 1
}

$svc = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if (-not $svc) {
    Write-Host "Service '$ServiceName' is not installed."
    exit 0
}

if ($svc.Status -ne 'Stopped') {
    Write-Host "Stopping '$ServiceName'..."
    Stop-Service -Name $ServiceName -Force
    $svc.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(15))
}

sc.exe delete $ServiceName | Out-Null
Write-Host "Service '$ServiceName' removed. Your database in data\churchreader.db was preserved." -ForegroundColor Green
