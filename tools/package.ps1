# Builds release\ZombiesX-test\ (+ .zip): the files a player copies into their WaW folder.
$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root "release\ZombiesX-test"
Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $out | Out-Null

Copy-Item (Join-Path $root "t4m\t4m\Release\d3d9.dll") $out
Copy-Item (Join-Path $root "zombiesx") $out -Recurse

@'
@echo off
rem ZombiesX launcher (host or lobby): console log on, joining games in progress allowed.
cd /d "%~dp0"
set EXE=CoDWaW LanFixed.exe
if not exist "%EXE%" set EXE=CoDWaW.exe
start "" "%EXE%" +set logfile 2 +set developer 1 +set party_joinInProgressAllowed 1
'@ | Set-Content -Encoding ascii (Join-Path $out "ZombiesX.bat")

@'
@echo off
rem ZombiesX: join a running game by IP (for players 5 and up, no console needed).
rem Usage: double-click and type the host's IP (Enter reuses the last one),
rem        or pass it as an argument:  "ZombiesX Join.bat" 192.168.1.119
setlocal
cd /d "%~dp0"
set EXE=CoDWaW LanFixed.exe
if not exist "%EXE%" set EXE=CoDWaW.exe
set IPFILE=zombiesx\join_ip.txt
set LASTIP=
set IP=%~1
if exist "%IPFILE%" set /p LASTIP=<"%IPFILE%"
if not defined IP if defined LASTIP set /p IP=Host IP address [%LASTIP%]:
if not defined IP if not defined LASTIP set /p IP=Host IP address:
if not defined IP set IP=%LASTIP%
if not defined IP exit /b
>"%IPFILE%" echo %IP%
echo Joining %IP% ...
start "" "%EXE%" +set logfile 2 +set developer 1 +set zx_autostart "connect %IP%"
'@ | Set-Content -Encoding ascii (Join-Path $out "ZombiesX Join.bat")

@'
ZombiesX test build  (more than 4 players in WaW Zombies, LAN)
==============================================================

Every PC that plays needs these files (host AND everyone who joins).

INSTALL
1. Go to your Call of Duty - World at War folder (where "CoDWaW LanFixed.exe" is).
2. If there is already a d3d9.dll there, rename it to d3d9.dll.bak (it is probably T4M; this
   build already contains T4M).
3. Copy d3d9.dll, the zombiesx folder, ZombiesX.bat and "ZombiesX Join.bat" into that folder.

STARTING
- Host (and up to 3 friends in the lobby): start the game with ZombiesX.bat and use the lobby
  as usual.
- Everyone else (players 5-16): when the host is in game, double-click "ZombiesX Join.bat" and
  type the host's IP address (the host finds it with "ipconfig", e.g. 192.168.1.119). The game
  starts and joins by itself. Next time just press Enter to reuse the last address.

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
- Second PC: double-click "ZombiesX Join.bat" and type the host's IP (for example 192.168.1.119).
  (Same as typing  connect 192.168.1.119  in the console.)
- Tell me what happens (joins / error message / nothing).

AFTER TESTING, send back from BOTH PCs:
- main\console.log
- zx_startup.log   (in the game folder)
- anything shown in error windows (a photo or screenshot is fine)

UNINSTALL
- Delete d3d9.dll, zombiesx, ZombiesX.bat and "ZombiesX Join.bat" (rename d3d9.dll.bak back if
  you had one).
'@ | Set-Content -Encoding ascii (Join-Path $out "README.txt")

$zip = Join-Path $root "release\ZombiesX-test.zip"
Remove-Item $zip -ErrorAction SilentlyContinue
Compress-Archive -Path (Join-Path $out "*") -DestinationPath $zip
Get-ChildItem $out -Recurse | Select-Object FullName, Length
"zip: $zip"
