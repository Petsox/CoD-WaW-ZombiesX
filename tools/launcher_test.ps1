# End-to-end launcher test on one PC: a host launcher and a client launcher (own game profile/log).
# The host starts the game as soon as the client is ready; the client's game joins it.
#   powershell -File tools\launcher_test.ps1 [-Seconds 100] [-Shots <dir>] [-Map <custom map id>]
# With -Map the client has its own empty mods folder, so it downloads the map from the host.
param([int]$Seconds = 100, [string]$Shots = $env:TEMP, [string]$Map = "")
$root = Split-Path -Parent $PSScriptRoot
$game = Join-Path $root "testgame"
$bin = Join-Path $root "launcher\ZombiesX.Launcher\bin\Release\net48"
$exe = Join-Path $game "ZombiesX Launcher.exe"
$hostLog = Join-Path $game "main\console.log"
$home2 = Join-Path $env:TEMP "zx_client_home"
$clientLog = Join-Path $home2 "main\console.log"

Get-Process CoDWaW, "ZombiesX Launcher" -ErrorAction SilentlyContinue | Stop-Process -Force -Confirm:$false
Start-Sleep 1
Copy-Item (Join-Path $bin "ZombiesX Launcher.exe"), (Join-Path $bin "ZombiesX Launcher.exe.config") $game -Force
Remove-Item $hostLog, $clientLog -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force (Join-Path $home2 "main") | Out-Null
Copy-Item (Join-Path $env:LOCALAPPDATA "Activision\CoDWaW\players") $home2 -Recurse -Force
Remove-Item (Join-Path $home2 "mods") -Recurse -Force -ErrorAction SilentlyContinue
$mapArg = if ($Map) { "--map $Map " } else { "" }

# no developer 1: it makes script errors of custom maps fatal
# custom maps: no host log (it would create the shadow folder <game>\mods\<mod>, see GameEnv.RemoveShadowModDir)
$gameArgsHost = if ($Map) { "+set r_fullscreen 0 +set r_mode 1024x576" } else { "+set logfile 2 +set r_fullscreen 0 +set r_mode 1024x576" }
$profileCfg = Get-ChildItem (Join-Path $env:LOCALAPPDATA "Activision\CoDWaW\players\profiles") -Recurse -Filter config.cfg | Select-Object -First 1
$profileBackup = [IO.File]::ReadAllBytes($profileCfg.FullName)
$gameArgsClient = "+set fs_homepath $home2 +set logfile 2 +set r_fullscreen 0 +set r_mode 800x450"

$h = Start-Process $exe -WorkingDirectory $game -PassThru -ArgumentList ("--lang en --page host --name HostPC --test-start 2 $mapArg" +
    "--shot `"$Shots\lt_host.png`" --shot-delay 25000 --game-args `"$gameArgsHost`"")
Start-Sleep 5
$b = Start-Process $exe -WorkingDirectory $game -PassThru -ArgumentList "--lang en --page join --shot `"$Shots\lt_browse.png`" --shot-delay 4000 --quit"
$b.WaitForExit(20000) | Out-Null
$c = Start-Process $exe -WorkingDirectory $game -PassThru -ArgumentList ("--lang cs --join 127.0.0.1 --ready --name Klient --home $home2 " +
    "--shot `"$Shots\lt_client.png`" --shot-delay 25000 --game-args `"$gameArgsClient`"")
"launchers: host $($h.Id), client $($c.Id); waiting $Seconds s"
Start-Sleep $Seconds

"--- host game"
if (Test-Path $hostLog) {
    $hostLog = @($hostLog, (Join-Path $game "mods\$Map\console.log")) | Where-Object { Test-Path $_ } | Select-Object -Last 1
    Select-String -Path $hostLog -Pattern "zx: autostart|zx: settings|Going from CS_CLIENTLOADING to CS_ACTIVE|connecting with|lan address" | ForEach-Object Line
}
"--- client game"
if (Test-Path $clientLog) {
    Select-String -Path $clientLog -Pattern "zx: (autostart|connecting)|CS_ACTIVE|ERROR" | Select-Object -Last 6 | ForEach-Object Line
}
"--- host server"
try { $u = New-Object System.Net.Sockets.UdpClient; $u.Client.ReceiveTimeout = 1500; $pkt = [byte[]](255,255,255,255) + [Text.Encoding]::ASCII.GetBytes("getstatus"); [void]$u.Send($pkt, $pkt.Length, (New-Object System.Net.IPEndPoint ([System.Net.IPAddress]::Loopback), 28960)); $from = New-Object System.Net.IPEndPoint ([System.Net.IPAddress]::Any), 0; $r = [Text.Encoding]::ASCII.GetString($u.Receive([ref]$from)); if ($r -match '\\mapname\\([^\\]+)') { "running: $($Matches[1])" }; $players = ($r -split "`n" | Where-Object { $_ -match '^\d+ \d+ ' }).Count; "players in status: $players" } catch { "no answer" }
"--- launcher log"
Get-Content (Join-Path $env:APPDATA "ZombiesX\launcher.log") -Tail 6 -ErrorAction SilentlyContinue

Get-Process CoDWaW, "ZombiesX Launcher" -ErrorAction SilentlyContinue | Stop-Process -Force -Confirm:$false
Start-Sleep 1
[IO.File]::WriteAllBytes($profileCfg.FullName, $profileBackup)
"profile restored"
