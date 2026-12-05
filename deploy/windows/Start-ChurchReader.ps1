<#
.SYNOPSIS
    Starts ChurchReader interactively in a console window (useful for testing or non-service use).
#>
$ErrorActionPreference = 'Stop'
$AppRoot = $PSScriptRoot
Set-Location $AppRoot

$Exe = Join-Path $AppRoot 'ChurchReader.Server.exe'
if (-not (Test-Path $Exe)) {
    Write-Error "ChurchReader.Server.exe not found in $AppRoot"
    exit 1
}

$ips = Get-NetIPAddress -AddressFamily IPv4 -ErrorAction SilentlyContinue |
    Where-Object { $_.IPAddress -notlike '127.*' -and $_.IPAddress -notlike '169.254.*' } |
    Select-Object -ExpandProperty IPAddress

Write-Host ""
Write-Host "==========================================================" -ForegroundColor Yellow
Write-Host "  ChurchReader Server Starting (Port 5000)" -ForegroundColor Yellow
Write-Host "==========================================================" -ForegroundColor Yellow
Write-Host "  Local Reader : http://localhost:5000/"
Write-Host "  Local Admin  : http://localhost:5000/admin"
foreach ($ip in $ips) {
    Write-Host "  LAN Reader   : http://${ip}:5000/" -ForegroundColor Green
    Write-Host "  LAN Admin    : http://${ip}:5000/admin" -ForegroundColor Cyan
}
Write-Host "  Database     : $(Join-Path $AppRoot 'data\churchreader.db')"
Write-Host "  Press Ctrl+C to stop."
Write-Host "==========================================================" -ForegroundColor Yellow
Write-Host ""

& $Exe --contentRoot $AppRoot --urls "http://0.0.0.0:5000"
