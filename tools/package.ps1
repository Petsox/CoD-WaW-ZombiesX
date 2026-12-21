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
rem ZombiesX: join a game started with "ZombiesX Host.bat", by IP (any number of players).
rem Usage: double-click and type the host's IP (Enter reuses the last one),
rem        or pass it (and the map, default Nacht der Untoten) as arguments:
rem        "ZombiesX Join.bat" 192.168.1.119 nazi_zombie_prototype
setlocal
cd /d "%~dp0"
set EXE=CoDWaW LanFixed.exe
if not exist "%EXE%" set EXE=CoDWaW.exe
set IPFILE=zombiesx\join_ip.txt
set LASTIP=
set IP=%~1
set MAP=%~2
if not defined MAP set MAP=nazi_zombie_prototype
if exist "%IPFILE%" set /p LASTIP=<"%IPFILE%"
if not defined IP if defined LASTIP set /p IP=Host IP address [%LASTIP%]:
if not defined IP if not defined LASTIP set /p IP=Host IP address:
if not defined IP set IP=%LASTIP%
if not defined IP exit /b
>"%IPFILE%" echo %IP%
echo Joining %IP% ...
start "" "%EXE%" +set logfile 2 +set developer 1 +set zx_autostart "zx_connect %IP% %MAP%"
'@ | Set-Content -Encoding ascii (Join-Path $out "ZombiesX Join.bat")

@'
@echo off
rem ZombiesX: host a game that others join with "ZombiesX Join.bat" (no lobby, up to 16 players).
rem Usage: double-click (Nacht der Untoten), or pass a map:  "ZombiesX Host.bat" nazi_zombie_asylum
rem Game settings can follow the map:  "ZombiesX Host.bat" nazi_zombie_prototype +set zx_zombie_health 200
setlocal
cd /d "%~dp0"
set EXE=CoDWaW LanFixed.exe
if not exist "%EXE%" set EXE=CoDWaW.exe
set MAP=%~1
if not defined MAP set MAP=nazi_zombie_prototype
set EXTRA=
:args
shift
if "%~1"=="" goto run
set EXTRA=%EXTRA% %1
goto args
:run
start "" "%EXE%" +set logfile 2 +set developer 1 +set sv_maxclients 16 %EXTRA% +set zx_autostart "zx_host %MAP%"
'@ | Set-Content -Encoding ascii (Join-Path $out "ZombiesX Host.bat")

@'
ZombiesX test build  (more than 4 players in WaW Zombies, LAN)
==============================================================

Every PC that plays needs these files (host AND everyone who joins).

INSTALL
1. Go to your Call of Duty - World at War folder (where "CoDWaW LanFixed.exe" is).
2. If there is already a d3d9.dll there, rename it to d3d9.dll.bak (it is probably T4M; this
   build already contains T4M).
3. Copy d3d9.dll, the zombiesx folder and the three .bat files into that folder.

STARTING (no lobby needed, up to 16 players)
- Host: double-click "ZombiesX Host.bat". The game starts Nacht der Untoten by itself.
  Another map:  "ZombiesX Host.bat" nazi_zombie_asylum   (from a command prompt or a shortcut)
  Game settings, e.g. zombie health 200%:  "ZombiesX Host.bat" nazi_zombie_prototype +set zx_zombie_health 200
- Everyone else: double-click "ZombiesX Join.bat" and type the host's IP address (the host finds
  it with "ipconfig", e.g. 192.168.1.119). The game starts and joins by itself, also when the
  game is already running. Next time just press Enter to reuse the last address.
  For another map pass it after the IP:  "ZombiesX Join.bat" 192.168.1.119 nazi_zombie_asylum
- ZombiesX.bat starts the game normally (menu and lobby, max 4 players).

FIRST START
- T4M may show a message that it patched the .exe for 4GB memory and made a backup
  (CoDWaW LanFixed.exe.bak). Click OK; the game restarts by itself. This happens only once.

TEST: host with "ZombiesX Host.bat", the second PC joins with "ZombiesX Join.bat".
- For 16 players the HOST opens the console (~ key) and types:  zx_addtestclient 14

AFTER TESTING, send back from BOTH PCs:
- main\console.log
- zx_startup.log   (in the game folder)
- anything shown in error windows (a photo or screenshot is fine)

UNINSTALL
- Delete d3d9.dll, zombiesx and the three ZombiesX .bat files (rename d3d9.dll.bak back if
  you had one).
'@ | Set-Content -Encoding ascii (Join-Path $out "README.txt")

$zip = Join-Path $root "release\ZombiesX-test.zip"
Remove-Item $zip -ErrorAction SilentlyContinue
Compress-Archive -Path (Join-Path $out "*") -DestinationPath $zip
Get-ChildItem $out -Recurse | Select-Object FullName, Length
"zip: $zip"
