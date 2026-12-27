<#
.SYNOPSIS
    Plays a scenario with two instances of the game on this computer (a host and a guest) and compares, second by second,
    what each of them sees.

.DESCRIPTION
    Needs GearBlocks with BepInEx, Steam running, about 6 GB of free memory, and the game closed.
    The installed version of the mod and the window size are put back at the end.

    a  building: spawn, unfreeze, hand over, duplicate, take apart on both sides at once, paint, resize, destroy
    b  the game's own menus, undo, reserved constructions
    c  a guest leaves and comes back, then the host changes level (try it with -Level 'save:<name of a saved scene>')
    d  sitting in a vehicle and driving, Steam messages, menus
    e  takes the pictures of the README, in test-output (choose the place with -Level, the vehicle with GBMP_VEHICLE)
    f  everybody drives their own vehicle, then the one of the other, then with somebody standing in the way
    g  grabbing what the host simulates, a seat already taken, resetting the player
    h  building with the builder tool: take a part off, bring it back, attach it, spawn a single part
    i  time between a control and what the driver sees, and how smooth it is (GBMP_VEHICLE, GBMP_OBSTACLES)

    GBMP_LAG adds a delay to the connection, in milliseconds and in each direction.

.EXAMPLE
    tools\test.ps1 a
.EXAMPLE
    tools\test.ps1 -CompareOnly test-output
#>
param(
    [ValidateSet('a', 'b', 'c', 'd', 'e', 'f', 'g', 'h', 'i')] [string]$Scenario = 'a',
    [string]$Level = 'Flat Plane',
    [int]$Seconds = 55,
    [string]$CompareOnly
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$out = "$root\test-output"

# { second = { construction id = fields } }, from the [DUMP] lines of a log
function Read-Dump([string]$path) {
    $seconds = @{}
    foreach ($line in Get-Content $path -Encoding UTF8) {
        if ($line -notmatch '\[DUMP\] (\d+) \S+ \S+ (.*)$') { continue }
        $second = [long]$Matches[1]; $constructions = @{}
        foreach ($entry in $Matches[2].Split('|')) {
            $f = $entry.Trim().Split(',')
            if ($f.Count -ge 10) { $constructions[$f[0]] = $f }
        }
        $seconds[$second] = $constructions
    }
    $seconds
}

function Compare-Logs([string]$folder) {
    $culture = [Globalization.CultureInfo]::InvariantCulture
    $h = Read-Dump "$folder\host.log"; $g = Read-Dump "$folder\guest.log"
    $common = @($h.Keys | Where-Object { $g.ContainsKey($_) } | Sort-Object)
    if ($common.Count -eq 0) { Write-Host 'Nothing to compare.' -ForegroundColor Red; return $false }
    $first = $common[0]; $same = 0; $lastDifferent = $null
    foreach ($s in $common) {
        $a = $h[$s]; $b = $g[$s]
        if ($a.Count -eq 0 -or $b.Count -eq 0) { "{0,4}s  one side is loading" -f ($s - $first); continue }
        $different = @(); $far = 0.0
        foreach ($id in @($a.Keys) + @($b.Keys) | Sort-Object -Unique) {
            if (-not $a.ContainsKey($id) -or -not $b.ContainsKey($id)) { $different += "$id (missing)"; continue }
            $x = $a[$id]; $y = $b[$id]
            # number of parts, fingerprint, frozen
            if ("$($x[3..5])" -ne "$($y[3..5])") { $different += "$id" }
            if ($x.Count -gt 11 -and [math]::Abs([double]::Parse($x[11], $culture) - [double]::Parse($y[11], $culture)) -gt 0.02 + 0.0005 * [int]$x[3]) { $different += "$id (shape $($x[11])/$($y[11]))" }
            $d = 0.0
            foreach ($i in 7..9) { $d += [math]::Pow([double]::Parse($x[$i], $culture) - [double]::Parse($y[$i], $culture), 2) }
            $far = [math]::Max($far, [math]::Sqrt($d))
        }
        if ($different.Count -eq 0) { $same++ } else { $lastDifferent = $s }
        "{0,4}s  {1,3} constructions  largest gap {2:0.000} m  {3}" -f ($s - $first), $a.Count, $far, ($different -join ', ')
    }
    $errors = @(Select-String -Path "$folder\*.log" -Pattern '^\[(Error|Fatal)' | Where-Object Line -notmatch 'error log file')
    $errors | Select-Object -First 10 | ForEach-Object { Write-Host $_.Line -ForegroundColor Red }
    # A difference is normal while an action is on its way, not at the end.
    $ok = $errors.Count -eq 0 -and ($null -eq $lastDifferent -or $common[-1] - $lastDifferent -ge 3)
    Write-Host ("{0}: {1} of {2} seconds identical, {3} errors" -f $(if ($ok) { 'OK' } else { 'FAILED' }), $same, $common.Count, $errors.Count) `
        -ForegroundColor $(if ($ok) { 'Green' } else { 'Red' })
    $script:passed = $ok
}

$passed = $false
if ($CompareOnly) { Compare-Logs $CompareOnly; exit [int](-not $passed) }

$game = (& dotnet msbuild "$root\GearBlocksMultiplayer.csproj" -getProperty:GameDir 2>$null | Out-String).Trim()
if (-not (Test-Path "$game\GearBlocks.exe")) {
    $props = "$root\GameDir.props"
    $game = if (Test-Path $props) { ([xml](Get-Content $props -Raw)).SelectSingleNode('//GameDir').InnerText }
            elseif ($env:GEARBLOCKS_DIR) { $env:GEARBLOCKS_DIR }
            else { 'C:\Program Files (x86)\Steam\steamapps\common\GearBlocks' }
}
if (-not (Test-Path "$game\GearBlocks.exe")) { throw "GearBlocks was not found in '$game' (see CONTRIBUTING.md)." }
if (Get-Process GearBlocks -ErrorAction SilentlyContinue) { throw 'Close GearBlocks first.' }
if (-not (Get-Process steam -ErrorAction SilentlyContinue)) { throw 'Start Steam first.' }

Remove-Item $out -Recurse -ErrorAction SilentlyContinue
New-Item -ItemType Directory $out | Out-Null
dotnet build "$root\GearBlocksMultiplayer.csproj" -c Release -v q --nologo -p:AutoTest=true -o "$out\build"
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }

$plugins = "$game\BepInEx\plugins\GearBlocksMultiplayer"; $dll = "$plugins\GearBlocksMultiplayer.dll"
New-Item -ItemType Directory -Force $plugins | Out-Null
$installed = Test-Path $dll
if ($installed) { Copy-Item $dll "$out\installed.dll" }
$key = 'HKCU:\Software\SmashHammer Games\GearBlocks'
$window = @{}
if (Test-Path $key) { (Get-Item $key).Property | Where-Object { $_ -like 'Screenmanager*' } | ForEach-Object { $window[$_] = (Get-ItemProperty $key).$_ } }

$processes = @()
try {
    Copy-Item "$out\build\GearBlocksMultiplayer.dll" $dll -Force
    Remove-Item "$game\BepInEx\LogOutput*.log" -ErrorAction SilentlyContinue
    $env:SteamAppId = '1305080'; $env:GBMP_SCRIPT = $Scenario; $env:GBMP_LEVEL = $Level; $env:GBMP_SHOTS = $out
    foreach ($role in 'host', 'guest') {
        $env:GBMP_TEST = $role; $env:GBMP_NAME = if ($role -eq 'host') { 'Sam' } else { 'Alex' }
        $processes += Start-Process "$game\GearBlocks.exe" -WorkingDirectory $game -PassThru -ArgumentList `
            '-screen-width', '1280', '-screen-height', '720', '-screen-fullscreen', '0', '-logFile', "`"$out\unity_$role.log`""
    }
    $start = Get-Date
    while (((Get-Date) - $start).TotalSeconds -lt $Seconds) {
        Start-Sleep 2
        if ($processes | Where-Object HasExited) { Write-Host 'An instance closed by itself.' -ForegroundColor Red; break }
        $logs = Get-ChildItem "$game\BepInEx\LogOutput*.log" -ErrorAction SilentlyContinue
        if ($logs -and @($logs | Select-String 'PAINTED').Count -ge 2) { Start-Sleep 3; break }
    }
}
finally {
    foreach ($p in $processes) { if (-not $p.HasExited) { Stop-Process -Id $p.Id } }
    Start-Sleep 2
    Remove-Item Env:GBMP_*, Env:SteamAppId -ErrorAction SilentlyContinue
    foreach ($log in Get-ChildItem "$game\BepInEx\LogOutput*.log" -ErrorAction SilentlyContinue) {
        $role = if (Select-String -Path $log -Pattern 'start server and load' -Quiet) { 'host' } else { 'guest' }
        Move-Item $log "$out\$role.log" -Force
    }
    if ($installed) { Copy-Item "$out\installed.dll" $dll -Force } else { Remove-Item $dll }
    if (Test-Path $key) {
        (Get-Item $key).Property | Where-Object { $_ -like 'Screenmanager*' -and -not $window.ContainsKey($_) } | ForEach-Object { Remove-ItemProperty $key $_ }
        foreach ($name in $window.Keys) { Set-ItemProperty $key $name $window[$name] }
    }
}
Compare-Logs $out
exit [int](-not $passed)
