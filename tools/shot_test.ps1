# Starts testgame with bots, waits until they are in game, saves a screenshot of the primary screen.
#   powershell -File tools\shot_test.ps1 -Out shot.png [-Bots 3] [-Capacity 16] [-Extra "+set zx_skip x"] [-Delay 15]
param([string]$Out, [int]$Bots = 3, [int]$Capacity = 16, [string]$Extra = "", [int]$Delay = 15,
    [string]$After = "cg_thirdperson 1; cg_thirdPersonRange 250")
$root = Split-Path -Parent $PSScriptRoot
# console.log is written to fs_homepath\main (the game folder here)
$log = Join-Path $root "testgame\main\console.log"
Get-Process CoDWaW -ErrorAction SilentlyContinue | Stop-Process -Force -Confirm:$false
Start-Sleep -Milliseconds 500
Remove-Item $log -ErrorAction SilentlyContinue
$args = "+set logfile 2 +set r_fullscreen 0 +set r_mode 1280x720 +set developer 1 +set zx_maxplayers $Capacity +set sv_maxclients $Capacity +set zx_autobots $Bots +set zx_afterbots `"$After`" $Extra +set zx_autostart `"devmap nazi_zombie_prototype`""
Start-Process -FilePath (Join-Path $root "testgame\CoDWaW.exe") -ArgumentList $args -WorkingDirectory (Join-Path $root "testgame")
$deadline = (Get-Date).AddSeconds(150)
while ((Get-Date) -lt $deadline) {
    if ((Test-Path $log) -and (Select-String -Path $log -Pattern "test client 'bot$Bots' entered" -Quiet)) { break }
    Start-Sleep -Seconds 1
}
Start-Sleep -Seconds $Delay
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
$b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
$bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size)
$bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
Get-Process CoDWaW -ErrorAction SilentlyContinue | Stop-Process -Force -Confirm:$false
"saved $Out"
