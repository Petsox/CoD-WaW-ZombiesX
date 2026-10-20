# Builds release\ZombiesX-test\ (+ .zip): the files a player copies into their WaW folder.
$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root "release\ZombiesX-test"
Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $out | Out-Null

Copy-Item (Join-Path $root "t4m\t4m\Release\d3d9.dll") $out
Copy-Item (Join-Path $root "zombiesx") $out -Recurse

@'
@echo off
rem ZombiesX test launcher: console log on, server limit raised to 16.
cd /d "%~dp0"
set EXE=CoDWaW LanFixed.exe
if not exist "%EXE%" set EXE=CoDWaW.exe
start "" "%EXE%" +set logfile 2 +set developer 1 +set sv_maxclients 16 +set party_joinInProgressAllowed 1
'@ | Set-Content -Encoding ascii (Join-Path $out "ZombiesX.bat")

@'
ZombiesX test build  (more than 4 players in WaW Zombies, LAN)
==============================================================

Every PC that plays needs these files (host AND everyone who joins).

INSTALL
1. Go to your Call of Duty - World at War folder (where "CoDWaW LanFixed.exe" is).
2. If there is already a d3d9.dll there, rename it to d3d9.dll.bak (it is probably T4M; this
   build already contains T4M).
3. Copy d3d9.dll, the zombiesx folder and ZombiesX.bat into that folder.

FIRST START
- Start the game with ZombiesX.bat.
- T4M may show a message that it patched the .exe for 4GB memory and made a backup
  (CoDWaW LanFixed.exe.bak). Click OK; the game restarts by itself. This happens only once.

TEST 1: does joining work?
- Host a LAN co-op Zombies game on Nacht der Untoten the way you normally do.
- The second PC joins it the normal way.
- Host starts the match.

TEST 2: 16 players (host + you + bots)
- When both are in game, the HOST opens the console (~ key) and types:
      zx_addtestclient 14
- That adds 14 bots (they stand still). Walk around for a few minutes on the second PC.

TEST 3: joining a game that is already running (the way players 5-16 will join)
- Host: start a LAN co-op Zombies game ALONE (nobody else in the lobby) and get in game.
- Second PC: open the console (~ key) in the main menu and type:
      connect <host's IP address>        (for example: connect 192.168.1.119)
- Tell me what happens (joins / error message / nothing).

AFTER TESTING, send back from BOTH PCs:
- main\console.log
- zx_startup.log   (in the game folder)
- anything shown in error windows (a photo or screenshot is fine)

UNINSTALL
- Delete d3d9.dll, zombiesx and ZombiesX.bat (rename d3d9.dll.bak back if you had one).
'@ | Set-Content -Encoding ascii (Join-Path $out "README.txt")

$zip = Join-Path $root "release\ZombiesX-test.zip"
Remove-Item $zip -ErrorAction SilentlyContinue
Compress-Archive -Path (Join-Path $out "*") -DestinationPath $zip
Get-ChildItem $out -Recurse | Select-Object FullName, Length
"zip: $zip"
