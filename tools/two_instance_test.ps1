# Starts a host and a client instance of the test game on this PC and lets the client join.
# The client gets its own fs_homepath (a copy of the profile) so it writes its own console.log.
#
#   powershell -File tools\two_instance_test.ps1 [-Map nazi_zombie_prototype] [-HostExtra "..."]
#       [-JoinCmd "zx_connect {ip} {map}"] [-Seconds 60] [-Keep]
param(
    [string]$Map = "nazi_zombie_prototype",
    [string]$HostExtra = "",
    [string]$ClientExtra = "",
    [string]$JoinCmd = "zx_connect {ip} {map}",
    [int]$Seconds = 60,
    [switch]$Keep
)
$root = Split-Path -Parent $PSScriptRoot
$game = Join-Path $root "testgame"
$hostLog = Join-Path $game "main\console.log"
$home2 = Join-Path $env:TEMP "zx_client_home"
$clientLog = Join-Path $home2 "main\console.log"

Get-Process CoDWaW -ErrorAction SilentlyContinue | Stop-Process -Force -Confirm:$false
Start-Sleep 1
Remove-Item $hostLog, $clientLog -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force (Join-Path $home2 "main") | Out-Null
Copy-Item (Join-Path $env:LOCALAPPDATA "Activision\CoDWaW\players") $home2 -Recurse -Force

# the address of the adapter with the default gateway (not a VPN adapter)
$ip = (Get-NetIPConfiguration | Where-Object { $_.IPv4DefaultGateway } | Select-Object -First 1).IPv4Address.IPAddress

$hostArgs = "+set logfile 2 +set r_fullscreen 0 +set r_mode 1024x576 +set developer 1 +set sv_maxclients 16 $HostExtra " +
    "+set zx_autostart `"zx_host $Map`""
$h = Start-Process (Join-Path $game "CoDWaW.exe") -WorkingDirectory $game -PassThru -ArgumentList $hostArgs

$deadline = (Get-Date).AddSeconds(120)
while ((Get-Date) -lt $deadline -and -not ((Test-Path $hostLog) -and (Select-String -Path $hostLog -Pattern "to CS_ACTIVE" -Quiet))) {
    Start-Sleep 2
}
if (-not ((Test-Path $hostLog) -and (Select-String -Path $hostLog -Pattern "to CS_ACTIVE" -Quiet))) { "host did not get in game"; return }
"host in game (pid $($h.Id)), client joins $ip"

$join = $JoinCmd.Replace("{ip}", $ip).Replace("{map}", $Map)
$clientArgs = "+set fs_homepath `"$home2`" +set logfile 2 +set developer 1 +set r_fullscreen 0 +set r_mode 800x450 $ClientExtra +set zx_autostart `"$join`""
$c = Start-Process (Join-Path $game "CoDWaW.exe") -WorkingDirectory $game -PassThru -ArgumentList $clientArgs
Start-Sleep $Seconds

"client running: $(-not $c.HasExited)"
"--- host"
Select-String -Path $hostLog -Pattern "DirectConnect|Going from|rejected|EXE_|zx: (test|connect)" | Select-Object -Last 10 | ForEach-Object Line
"--- client"
if (Test-Path $clientLog) {
    Select-String -Path $clientLog -Pattern "zx: |getchallenge|challenge|connectResponse|Going from|EXE_|ERROR|Unknown command|CL_|gamestate" |
        Where-Object { $_.Line -notmatch "patched script" } | Select-Object -Last 15 | ForEach-Object Line
}
if (-not $Keep) { Stop-Process -Id $h.Id, $c.Id -Force -Confirm:$false -ErrorAction SilentlyContinue }
