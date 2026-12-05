<#
.SYNOPSIS
    Registers a daily Windows Scheduled Task at 03:00 AM to back up data\churchreader.db.
    Run in an elevated (Administrator) PowerShell window.
#>
param(
    [string]$TaskName = "ChurchReader-DailyBackup",
    [string]$Time = "03:00"
)

$ErrorActionPreference = 'Stop'

$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(
    [Security.Principal.WindowsBuiltInRole]::Administrator
)
if (-not $isAdmin) {
    Write-Error "Please run register-backup-task.ps1 in an Administrator PowerShell window."
    exit 1
}

$ScriptPath = Join-Path $PSScriptRoot 'backup-db.ps1'
if (-not (Test-Path $ScriptPath)) {
    Write-Error "backup-db.ps1 not found at $ScriptPath"
    exit 1
}

$action = New-ScheduledTaskAction -Execute "powershell.exe" -Argument "-NoProfile -ExecutionPolicy Bypass -File `"$ScriptPath`""
$trigger = New-ScheduledTaskTrigger -Daily -At $Time
$principal = New-ScheduledTaskPrincipal -UserId "SYSTEM" -LogonType ServiceAccount -RunLevel Highest
$settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries

Register-ScheduledTask -TaskName $TaskName -Action $action -Trigger $trigger -Principal $principal -Settings $settings -Force | Out-Null
Write-Host "Scheduled Task '$TaskName' registered to run daily at $Time." -ForegroundColor Green
