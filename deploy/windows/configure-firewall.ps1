<#
.SYNOPSIS
    Configures Windows Defender Firewall to allow LAN access to ChurchReader on TCP port 5000 (Private profile only).
    Run in an elevated (Administrator) PowerShell window.
#>
param(
    [int]$Port = 5000,
    [switch]$SetActiveProfilesToPrivate
)

$ErrorActionPreference = 'Stop'

$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(
    [Security.Principal.WindowsBuiltInRole]::Administrator
)
if (-not $isAdmin) {
    Write-Error "Please run this script as Administrator."
    exit 1
}

$RuleName = "ChurchReader LAN (TCP $Port)"

$existing = Get-NetFirewallRule -DisplayName $RuleName -ErrorAction SilentlyContinue
if ($existing) {
    Remove-NetFirewallRule -DisplayName $RuleName
}

New-NetFirewallRule `
    -DisplayName $RuleName `
    -Description "Allow local church tablets to connect to ChurchReader on Private LAN only." `
    -Direction Inbound `
    -Protocol TCP `
    -LocalPort $Port `
    -Profile Private `
    -Action Allow | Out-Null

Write-Host "Firewall rule '$RuleName' created (Private LAN profile only)." -ForegroundColor Green

$profiles = Get-NetConnectionProfile -ErrorAction SilentlyContinue
foreach ($p in $profiles) {
    if ($p.NetworkCategory -eq 'Public') {
        if ($SetActiveProfilesToPrivate) {
            Set-NetConnectionProfile -InterfaceIndex $p.InterfaceIndex -NetworkCategory Private
            Write-Host "Switched network '$($p.Name)' ($($p.InterfaceAlias)) from Public to Private." -ForegroundColor Green
        } else {
            Write-Warning "Network '$($p.Name)' ($($p.InterfaceAlias)) is currently 'Public'. Tablets cannot reach port $Port until it is switched to 'Private' (re-run with -SetActiveProfilesToPrivate or change it in Windows Network Settings)."
        }
    } else {
        Write-Host "Network '$($p.Name)' ($($p.InterfaceAlias)) is '$($p.NetworkCategory)' (OK)." -ForegroundColor Cyan
    }
}
