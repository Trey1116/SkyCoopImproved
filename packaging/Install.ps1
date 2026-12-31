# Installs this build of Sky Co-op Reborn, or puts the original DLLs back.
#   Install:   powershell -ExecutionPolicy Bypass -File .\Install.ps1 -Game "E:\SteamLibrary\steamapps\common\TheLongDark"
#   Swap back: add -Restore to the same command.
param(
    [Parameter(Mandatory = $true)][string]$Game,
    [string]$Saves = "$env:LOCALAPPDATA\Hinterland\TheLongDark",
    [switch]$Restore
)
$ErrorActionPreference = 'Stop'

$dlls = 'SkyCoopClient.dll', 'SkyCoopServer.dll'
$mods = Join-Path $Game 'Mods'
$originals = Join-Path $Game 'SkyCoop-original-dlls'

if (Get-Process -Name tld -ErrorAction SilentlyContinue) { throw 'Close The Long Dark first.' }
foreach ($dll in $dlls) {
    if (-not (Test-Path -LiteralPath (Join-Path $mods $dll))) {
        throw "$dll is not in $mods. Check -Game, and install the official Sky Co-op Reborn release first."
    }
}

# Check everything we are about to copy before touching the game or the saves.
if ($Restore) {
    $source = $originals
    foreach ($dll in $dlls) {
        if (-not (Test-Path -LiteralPath (Join-Path $source $dll))) { throw "No original $dll in $source." }
    }
} else {
    $source = Join-Path $PSScriptRoot 'Mods'
    foreach ($line in Get-Content -LiteralPath (Join-Path $PSScriptRoot 'SHA256SUMS.txt')) {
        $hash, $name = $line -split '\s+', 2
        if ((Get-FileHash -LiteralPath (Join-Path $PSScriptRoot $name) -Algorithm SHA256).Hash -ne $hash) {
            throw "$name does not match SHA256SUMS.txt. Unzip a fresh copy."
        }
    }
}

# Every run makes its own save backup. Nothing is ever overwritten or deleted.
if (Test-Path -LiteralPath $Saves) {
    $backup = "$Saves-backup-$(Get-Date -Format 'yyyyMMdd-HHmmss-fff')"
    Copy-Item -LiteralPath $Saves -Destination $backup -Recurse
    Write-Host "Saves backed up to $backup"
} else {
    throw "No saves at $Saves. Pass the right folder with -Saves."
}

# Keep the first DLLs we find. A later install must not replace them with a patched build.
if (-not $Restore) {
    if (-not (Test-Path -LiteralPath $originals)) { New-Item -ItemType Directory -Path $originals | Out-Null }
    foreach ($dll in $dlls) {
        $kept = Join-Path $originals $dll
        if (-not (Test-Path -LiteralPath $kept)) { Copy-Item -LiteralPath (Join-Path $mods $dll) -Destination $kept }
    }
    Write-Host "Original DLLs are in $originals"
}

foreach ($dll in $dlls) { Copy-Item -LiteralPath (Join-Path $source $dll) -Destination (Join-Path $mods $dll) -Force }

Write-Host 'Now in Mods. Both players must see the same two hashes:'
foreach ($dll in $dlls) { Write-Host "$((Get-FileHash -LiteralPath (Join-Path $mods $dll) -Algorithm SHA256).Hash)  $dll" }
