# Runs the bot test several times under the debugger and keeps each run's report and console log.
#   powershell -File tools\crash_hunt.ps1 -Runs 3 -Capacity 16 -Bots 15 [-Seconds 150] [-Tag name]
param([string]$Extra = "", [int]$Runs = 3, [int]$Capacity = 16, [int]$Bots = 15, [int]$Seconds = 150, [string]$Tag = "")
$root = Split-Path -Parent $PSScriptRoot
$outDir = Join-Path $root "re\out\crash_hunt"
New-Item -ItemType Directory -Force $outDir | Out-Null
# console.log is written to fs_homepath\main (the game folder here)
$log = Join-Path $root "testgame\main\console.log"
if (-not $Tag) { $Tag = "c$Capacity-b$Bots" }
for ($i = 1; $i -le $Runs; $i++) {
    Get-Process CoDWaW -ErrorAction SilentlyContinue | Stop-Process -Force -Confirm:$false
    Remove-Item $log -ErrorAction SilentlyContinue
    $report = Join-Path $outDir "$Tag-run$i.txt"
    python -I (Join-Path $root "tools\debug_run.py") --seconds $Seconds -- +set logfile 2 +set r_fullscreen 0 +set r_mode 1280x720 +set developer 1 +set zx_maxplayers $Capacity +set sv_maxclients $Capacity +set zx_autobots $Bots $Extra '+set zx_autostart "devmap nazi_zombie_prototype"' *> $report
    Copy-Item $log (Join-Path $outDir "$Tag-run$i.console.log") -ErrorAction SilentlyContinue
    $av = Select-String -Path $report -Pattern "ACCESS VIOLATION" -Quiet
    "{0} run {1}: {2}" -f $Tag, $i, $(if ($av) { "CRASH" } else { "ok" })
}
