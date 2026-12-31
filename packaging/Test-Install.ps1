# Runs Install.ps1 against a throwaway game folder. Used by the build workflow.
param([Parameter(Mandatory = $true)][string]$Dist)
$ErrorActionPreference = 'Stop'
function Check($ok, $what) { if (-not $ok) { throw "FAILED: $what" }; Write-Host "ok: $what" }
function Hash($path) { (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash }

$root = Join-Path ([IO.Path]::GetTempPath()) "skycoop test $([guid]::NewGuid())"
$game = Join-Path $root 'TheLongDark'; $saves = Join-Path $root 'saves'
$install = Join-Path (Resolve-Path $Dist) 'Install.ps1'
New-Item -ItemType Directory -Path "$game\Mods", $saves | Out-Null
Set-Content "$game\Mods\SkyCoopClient.dll" 'original client'
Set-Content "$game\Mods\SkyCoopServer.dll" 'original server'
Set-Content "$saves\slot1" 'my save'
$client = Hash "$game\Mods\SkyCoopClient.dll"; $server = Hash "$game\Mods\SkyCoopServer.dll"

& $install -Game $game -Saves $saves
Check ((Hash "$game\Mods\SkyCoopClient.dll") -eq (Hash "$Dist\Mods\SkyCoopClient.dll")) 'client installed'
Check ((Hash "$game\Mods\SkyCoopServer.dll") -eq (Hash "$Dist\Mods\SkyCoopServer.dll")) 'server installed'

& $install -Game $game -Saves $saves
Check ((Hash "$game\SkyCoop-original-dlls\SkyCoopClient.dll") -eq $client) 'second install keeps the originals'

& $install -Game $game -Saves $saves -Restore
Check ((Hash "$game\Mods\SkyCoopClient.dll") -eq $client) 'client restored'
Check ((Hash "$game\Mods\SkyCoopServer.dll") -eq $server) 'server restored'
$backups = @(Get-ChildItem $root -Directory -Filter 'saves-backup-*')
Check ($backups.Count -eq 3) 'one save backup per run'
Check ((Get-Content "$($backups[0].FullName)\slot1") -eq 'my save') 'backup holds the save'

Add-Content "$Dist\Mods\SkyCoopClient.dll" 'damage'
$refused = $false
try { & $install -Game $game -Saves $saves } catch { $refused = $true }
Check ($refused -and (Hash "$game\Mods\SkyCoopClient.dll") -eq $client) 'damaged zip is refused'
