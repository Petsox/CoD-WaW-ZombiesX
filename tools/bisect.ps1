# Runs the test game once per zx_skip configuration and reports whether the host got in game.
#   powershell -File tools\bisect.ps1 -Configs "a,b","c" [-Extra "+set zx_maxplayers 4"]
param(
    [string]$Configs,
    [string]$Extra = "+set zx_maxplayers 4",
    [int]$Timeout = 110
)
$here = $PSScriptRoot
foreach ($c in ($Configs -split ";")) {
    $skip = if ($c) { "+set zx_skip $c" } else { "" }
    $out = powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $here "run_test.ps1") -Extra "$Extra $skip" -Linger 5 -Timeout $Timeout 2>$null | Select-Object -First 1
    "{0,-60} {1}" -f "skip=[$c]", $out
}
Get-Process CoDWaW -ErrorAction SilentlyContinue | Stop-Process -Force -Confirm:$false
