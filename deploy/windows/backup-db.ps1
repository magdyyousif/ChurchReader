<#
.SYNOPSIS
    Creates a timestamped backup of data\churchreader.db (plus JSON export when server is reachable)
    and prunes backups older than RetainCount.
#>
param(
    [int]$RetainCount = 30,
    [int]$Port = 5000
)

$ErrorActionPreference = 'Stop'
$AppRoot = $PSScriptRoot
$DbFile = Join-Path $AppRoot 'data\churchreader.db'
$BackupDir = Join-Path $AppRoot 'backups'

if (-not (Test-Path $DbFile)) {
    Write-Error "Database file not found: $DbFile"
    exit 1
}

New-Item -ItemType Directory -Force -Path $BackupDir | Out-Null
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$destDb = Join-Path $BackupDir "churchreader-$stamp.db"

# Use SQLite online backup API via bundled Microsoft.Data.Sqlite if available, else copy cleanly
$sqliteDll = Join-Path $AppRoot 'Microsoft.Data.Sqlite.dll'
if (Test-Path $sqliteDll) {
    try {
        Add-Type -Path (Join-Path $AppRoot 'SQLitePCLRaw.core.dll') -ErrorAction SilentlyContinue
        Add-Type -Path (Join-Path $AppRoot 'SQLitePCLRaw.batteries_v2.dll') -ErrorAction SilentlyContinue
        Add-Type -Path $sqliteDll -ErrorAction Stop
        [SQLitePCL.Batteries_V2]::Init()
        $src = New-Object Microsoft.Data.Sqlite.SqliteConnection("Data Source=$DbFile;Mode=ReadOnly")
        $dst = New-Object Microsoft.Data.Sqlite.SqliteConnection("Data Source=$destDb;Mode=ReadWriteCreate")
        $src.Open()
        $dst.Open()
        $src.BackupDatabase($dst)
        $dst.Close()
        $src.Close()
        Write-Host "Online SQLite backup created: $destDb" -ForegroundColor Green
    } catch {
        Write-Warning "SQLite online backup fallback to file copy: $_"
        Copy-Item -Path $DbFile -Destination $destDb -Force
        if (Test-Path "$DbFile-wal") { Copy-Item "$DbFile-wal" "$destDb-wal" -Force }
        Write-Host "Copied database backup: $destDb" -ForegroundColor Green
    }
} else {
    Copy-Item -Path $DbFile -Destination $destDb -Force
    Write-Host "Copied database backup: $destDb" -ForegroundColor Green
}

# Prune old backups beyond RetainCount
$old = Get-ChildItem -Path $BackupDir -Filter 'churchreader-*.db' |
    Sort-Object LastWriteTime -Descending |
    Select-Object -Skip $RetainCount
foreach ($f in $old) {
    Remove-Item $f.FullName -Force -ErrorAction SilentlyContinue
    Remove-Item "$($f.FullName)-wal" -Force -ErrorAction SilentlyContinue
}
