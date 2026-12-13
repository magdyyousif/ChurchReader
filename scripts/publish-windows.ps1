<#
.SYNOPSIS
    Builds a turnkey, self-contained Windows Mini PC (win-x64) release folder and .zip archive,
    including the compiled React PWA frontend, Windows Service/firewall/backup scripts,
    and a cleanly checkpointed copy of the SQLite database (data\churchreader.db).
#>
param(
    [string]$OutputDir = "",
    [string]$DatabasePath = "",
    [string]$AdminPin = "",
    [switch]$SkipWebBuild,
    [switch]$NoZip
)

$ErrorActionPreference = 'Stop'
$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$WebDir = Join-Path $RepoRoot 'src\ChurchReader.Web'
$ServerProj = Join-Path $RepoRoot 'src\ChurchReader.Server\ChurchReader.Server.csproj'
$DeployScriptsDir = Join-Path $RepoRoot 'deploy\windows'

if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $RepoRoot 'dist\ChurchReader-win-x64'
}
if ([string]::IsNullOrWhiteSpace($DatabasePath)) {
    $DatabasePath = Join-Path $RepoRoot 'data\churchreader.db'
}

Write-Host "=== ChurchReader Windows Mini PC Release Builder ===" -ForegroundColor Yellow
Write-Host "Repo Root : $RepoRoot"
Write-Host "Output    : $OutputDir"
Write-Host "Source DB : $DatabasePath"

# 1. Build React + Vite production frontend into src/ChurchReader.Server/wwwroot
if (-not $SkipWebBuild) {
    Write-Host "`n[1/5] Building React PWA frontend..." -ForegroundColor Cyan
    Push-Location $WebDir
    try {
        npm.cmd run build
        if ($LASTEXITCODE -ne 0) { throw "Frontend build failed with exit code $LASTEXITCODE" }
    } finally {
        Pop-Location
    }
} else {
    Write-Host "`n[1/5] Skipping frontend build (-SkipWebBuild)." -ForegroundColor DarkGray
}

# 2. Clean output directory and publish self-contained win-x64 .NET 8 server
Write-Host "`n[2/5] Publishing self-contained win-x64 server..." -ForegroundColor Cyan
if (Test-Path $OutputDir) {
    Remove-Item -Recurse -Force $OutputDir
}
New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null

dotnet publish $ServerProj `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=false `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -o $OutputDir

if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }

# 3. Copy Windows operator scripts & deployment guide
Write-Host "`n[3/5] Copying Windows deployment & backup scripts..." -ForegroundColor Cyan
Copy-Item -Path (Join-Path $DeployScriptsDir '*') -Destination $OutputDir -Recurse -Force
$deployGuide = Join-Path $RepoRoot 'DEPLOYMENT_GUIDE.md'
if (Test-Path $deployGuide) {
    Copy-Item -Path $deployGuide -Destination $OutputDir -Force
}

# Optional AdminPin override in packaged appsettings.Production.json
if (-not [string]::IsNullOrWhiteSpace($AdminPin)) {
    $prodSettingsPath = Join-Path $OutputDir 'appsettings.Production.json'
    $cfg = Get-Content $prodSettingsPath -Raw | ConvertFrom-Json
    $cfg.ChurchReader.AdminPin = $AdminPin
    $cfg | ConvertTo-Json -Depth 5 | Set-Content -Path $prodSettingsPath -Encoding UTF8
    Write-Host "Configured packaged AdminPin in appsettings.Production.json." -ForegroundColor Green
}

# 4. Bundle a clean, WAL-checkpointed snapshot of churchreader.db into <OutputDir>\data\churchreader.db
Write-Host "`n[4/5] Bundling SQLite database into package..." -ForegroundColor Cyan
$OutDataDir = Join-Path $OutputDir 'data'
New-Item -ItemType Directory -Force -Path $OutDataDir | Out-Null
$OutDbPath = Join-Path $OutDataDir 'churchreader.db'

if (-not (Test-Path $DatabasePath)) {
    throw "Source SQLite database not found at '$DatabasePath'. Import books first or pass -DatabasePath."
}

# Create a self-contained single-file SQLite snapshot (flushing WAL cleanly via Python sqlite3.backup or .NET Sqlite)
$venvPy = Join-Path $RepoRoot 'tools\pdf-importer\.venv\Scripts\python.exe'
$pythonExe = if (Test-Path $venvPy) { $venvPy } else { (Get-Command python -ErrorAction SilentlyContinue).Source }

if ($pythonExe) {
    $pyHelper = @"
import sqlite3, sys
src = sqlite3.connect(sys.argv[1])
dst = sqlite3.connect(sys.argv[2])
src.backup(dst)
# Reset transient live-session overrides so the packaged Mini PC starts on today's real Coptic date
cols = {r[1] for r in dst.execute('PRAGMA table_info(LiveState)').fetchall()}
sets = ['CopticDateOverride = NULL', 'UseVespersNextDay = 0', 'VariableOverridesJson = NULL', 'ActiveControllerId = NULL', 'ActiveControllerName = NULL']
if 'SeasonOverride' in cols:
    sets.append('SeasonOverride = NULL')
if 'DayOfWeekOverride' in cols:
    sets.append('DayOfWeekOverride = NULL')
if 'ActiveWindowJson' in cols:
    sets.append('ActiveWindowJson = NULL')
dst.execute(f"UPDATE LiveState SET {', '.join(sets)} WHERE SingletonId = 1;")
dst.execute('PRAGMA journal_mode=DELETE;')
dst.commit()
books = dst.execute('SELECT COUNT(*) FROM Book').fetchone()[0]
sections = dst.execute('SELECT COUNT(*) FROM Section').fetchone()[0]
chunks = dst.execute('SELECT COUNT(*) FROM Chunk').fetchone()[0]
playlists = dst.execute('SELECT COUNT(*) FROM Playlist').fetchone()[0]
dst.close()
src.close()
print(f'Verified bundled DB: books={books}, sections={sections}, chunks={chunks}, playlists={playlists}')
"@
    $tmpPy = Join-Path $env:TEMP "cr_bundle_db_$([guid]::NewGuid().ToString('N')).py"
    Set-Content -Path $tmpPy -Value $pyHelper -Encoding UTF8
    try {
        & $pythonExe $tmpPy $DatabasePath $OutDbPath
        if ($LASTEXITCODE -ne 0) { throw "SQLite backup verification failed." }
    } finally {
        Remove-Item $tmpPy -Force -ErrorAction SilentlyContinue
    }
} else {
    Copy-Item -Path $DatabasePath -Destination $OutDbPath -Force
    if (Test-Path "$DatabasePath-wal") {
        Copy-Item -Path "$DatabasePath-wal" -Destination "$OutDbPath-wal" -Force
    }
    Write-Warning "Python sqlite3 unavailable; copied raw DB files directly."
}

$dbMb = [math]::Round((Get-Item $OutDbPath).Length / 1MB, 2)
Write-Host "Bundled database size: $dbMb MB -> $OutDbPath" -ForegroundColor Green

# 5. Create distributable .zip archive
if (-not $NoZip) {
    Write-Host "`n[5/5] Creating distributable .zip archive..." -ForegroundColor Cyan
    $stamp = Get-Date -Format 'yyyyMMdd-HHmm'
    $zipPath = Join-Path (Split-Path $OutputDir -Parent) "ChurchReader-win-x64-$stamp.zip"
    if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
    Compress-Archive -Path (Join-Path $OutputDir '*') -DestinationPath $zipPath -CompressionLevel Optimal
    $zipMb = [math]::Round((Get-Item $zipPath).Length / 1MB, 2)
    Write-Host "Created turnkey Windows package: $zipPath ($zipMb MB)" -ForegroundColor Green
} else {
    Write-Host "`n[5/5] Skipping zip archive (-NoZip)." -ForegroundColor DarkGray
}

Write-Host "`nDone! Copy the zip/folder to your Windows Mini PC and run install-service.ps1 as Administrator." -ForegroundColor Yellow
