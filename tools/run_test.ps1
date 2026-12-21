# Launches the isolated test game (testgame\) windowed into a zombie map and waits until the
# local player is in game (or an error appears). Prints the relevant console log lines.
#
#   powershell -File tools\run_test.ps1 [-Map nazi_zombie_prototype] [-Extra "+set foo 1"] [-Keep] [-Timeout 150]
#
# The map is started through zx_autostart, which our DLL runs only after the profile has signed in.
# A command-line devmap that runs before sign-in reloads the level after the level-start autosave
# and the reconnect fails with EXE_ERR_HOSTALREADYCONNECTED.
param(
    [string]$Map = "nazi_zombie_prototype",
    [string]$Extra = "",
    [switch]$Keep,
    [int]$Timeout = 150,
    [string]$PostCmds = "",
    [int]$Linger = 8
)

$root = Split-Path -Parent $PSScriptRoot
$game = Join-Path $root "testgame"
# console.log is written to fs_homepath\main (the game folder here)
$log = Join-Path $root "testgame\main\console.log"

Get-Process CoDWaW -ErrorAction SilentlyContinue | Stop-Process -Force -Confirm:$false
Start-Sleep 1
Remove-Item $log -ErrorAction SilentlyContinue

$auto = "devmap $Map"
if ($PostCmds) { $auto += "; $PostCmds" }
$argsLine = "+set logfile 2 +set r_fullscreen 0 +set r_mode 1280x720 +set developer 1 $Extra +set zx_autostart `"$auto`""
$p = Start-Process -FilePath (Join-Path $game "CoDWaW.exe") -WorkingDirectory $game -ArgumentList $argsLine -PassThru
$deadline = (Get-Date).AddSeconds($Timeout)
$state = "timeout"
while ((Get-Date) -lt $deadline) {
    Start-Sleep 3
    if (-not (Test-Path $log)) { continue }
    if ($p.HasExited) { $state = "exited ($($p.ExitCode))"; break }
    if (Select-String -Path $log -Pattern "^ERROR:(?! Pathnode)|EXE_ERR_" -CaseSensitive -Quiet -ErrorAction SilentlyContinue) { $state = "error"; Start-Sleep 3; break }
    if (Select-String -Path $log -Pattern "to CS_ACTIVE" -Quiet -ErrorAction SilentlyContinue) { $state = "in game"; Start-Sleep $Linger; break }
}

"result: $state (pid $($p.Id))"
"T4M loaded: $(Select-String -Path $log -Pattern 'version_t4me' -Quiet -ErrorAction SilentlyContinue)"
Get-Content $log -ErrorAction SilentlyContinue |
    Where-Object { $_ -notmatch "dvar set|^\s+\S+ `"|channel|Could not load material|Waited \d+ msec|spatialized alias" } |
    Select-String "ERROR|EXE_ERR|DirectConnect|Going from|zx:|Script error|script runtime" |
    Select-Object -Last 25 | ForEach-Object Line

if (-not $Keep -and -not $p.HasExited) { Stop-Process -Id $p.Id -Force -Confirm:$false }
