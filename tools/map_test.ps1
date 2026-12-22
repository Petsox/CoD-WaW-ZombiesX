# Loads a (custom) map in the test game and reports whether it runs.
#   powershell -File tools\map_test.ps1 -Map nazi_zombie_minecraft [-Mod nazi_zombie_minecraft] [-Extra "+set zx_skip all"] [-Seconds 90]
# Custom maps run without logfile: with fs_game the game writes console.log into <game>\mods\<mod>, and
# that folder shadows the real mod in %LOCALAPPDATA% (UGX maps then fail). The map counts as
# running once the server answers "getstatus" (its reply has the map name).
param([Parameter(Mandatory)][string]$Map, [string]$Mod = "", [string]$Extra = "", [int]$Seconds = 90, [string]$Command = "devmap")
$root = Split-Path -Parent $PSScriptRoot
$game = Join-Path $root "testgame"
Get-Process CoDWaW -ErrorAction SilentlyContinue | Stop-Process -Force -Confirm:$false
Start-Sleep 1
$fs = if ($Mod) { "+set fs_game mods/$Mod" } else { "" }
$log = if ($Mod) { "" } else { "+set logfile 2" }
if ($Mod) { Remove-Item (Join-Path $game "mods\$Mod") -Recurse -Force -ErrorAction SilentlyContinue }
# window settings given here are archived into the player's profile: put the profile back afterwards
$profileCfg = Get-ChildItem (Join-Path $env:LOCALAPPDATA "Activision\CoDWaW\players\profiles") -Recurse -Filter config.cfg | Select-Object -First 1
$profileBackup = if ($profileCfg) { [IO.File]::ReadAllBytes($profileCfg.FullName) } else { $null }
$p = Start-Process (Join-Path $game "CoDWaW.exe") -WorkingDirectory $game -PassThru -ArgumentList (
    "$log +set r_fullscreen 0 +set r_mode 1024x576 $fs $Extra +set zx_autostart `"$Command $Map`"")

function Get-Status {
    try {
        $u = New-Object System.Net.Sockets.UdpClient
        $u.Client.ReceiveTimeout = 800
        $pkt = [byte[]](255, 255, 255, 255) + [Text.Encoding]::ASCII.GetBytes("getstatus")
        [void]$u.Send($pkt, $pkt.Length, (New-Object System.Net.IPEndPoint ([System.Net.IPAddress]::Loopback), 28960))
        $from = New-Object System.Net.IPEndPoint ([System.Net.IPAddress]::Any), 0
        $r = $u.Receive([ref]$from)
        $u.Close()
        return [Text.Encoding]::ASCII.GetString($r, 4, $r.Length - 4)
    } catch { return $null }
}

$end = (Get-Date).AddSeconds($Seconds)
$state = "no server after $Seconds s (script error or still loading)"
while ((Get-Date) -lt $end -and -not $p.HasExited) {
    Start-Sleep 3
    $s = Get-Status
    if ($s -and $s -match '\\mapname\\([^\\]+)') {
        Start-Sleep 8   # a fatal script error in the first frames ends the server again
        $s = Get-Status
        if ($s -and $s -match '\\mapname\\([^\\]+)') { $state = "running: $($Matches[1])" }
        else { $state = "server ended right after loading (script error)" }
        break
    }
}
"result: $state"
if (-not $Mod) {
    Select-String -Path (Join-Path $game "main\console.log") -Pattern "script runtime error|script compile error" -Context 0, 3 -ErrorAction SilentlyContinue |
        Select-Object -First 1 | ForEach-Object { $_.Line; $_.Context.PostContext }
}
if (-not $p.HasExited) { Stop-Process -Id $p.Id -Force -Confirm:$false }
Start-Sleep 1
if ($profileBackup) { [IO.File]::WriteAllBytes($profileCfg.FullName, $profileBackup) }
