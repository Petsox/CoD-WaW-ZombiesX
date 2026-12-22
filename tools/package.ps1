# Builds release\ZombiesX\ (+ .zip): the launcher folder a player unpacks anywhere.
# Run tools\build.ps1 first.
$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root "release\ZombiesX"
Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $out | Out-Null

$launcher = Join-Path $root "launcher\ZombiesX.Launcher\bin\Release\net48"
Copy-Item (Join-Path $root "t4m\t4m\Release\d3d9.dll") $out
Copy-Item (Join-Path $launcher "ZombiesX Launcher.exe"), (Join-Path $launcher "ZombiesX Launcher.exe.config") $out
Copy-Item (Join-Path $root "zombiesx") $out -Recurse
Remove-Item (Join-Path $out "zombiesx\dump") -Recurse -Force -ErrorAction SilentlyContinue

@'
ZombiesX - World at War Nazi Zombies for up to 16 players
==========================================================

INSTALL (every player, host and everyone who joins)
1. Unpack this folder anywhere (e.g. Documents\ZombiesX). Keep its files together.
2. Start "ZombiesX Launcher.exe". The first time it asks for the language and where the game is:
   pick the game's exe ("CoDWaW LanFixed.exe" or "CoDWaW.exe").
   While the launcher runs, it copies ZombiesX (d3d9.dll and the zombiesx folder) next to the
   game; when it closes, it removes them again (a d3d9.dll you had there is put back).
   (Copying everything into the game folder like before works too.)

PLAY
- Start "ZombiesX Launcher.exe".
- Host: "Host a game", pick the map and the settings, wait until everyone is ready, "Start game".
- Others: "Join a game". Games on your network (also over VPNs like ZeroTier or Radmin) show up
  by themselves; otherwise type the host's IP. Click "I'm ready"; your game starts and joins as
  soon as the host's game is running. Late players can join a running game at any time.
- Custom maps: the host's map has to be in mods\<map> (as usual) or in the maps folder chosen in
  the launcher settings (gear icon). Players who don't have it, or have another version,
  download it from the host in the lobby.
- Launcher settings (gear icon): the game, an extra maps folder and on-screen counters (zombies
  alive, zombies left this round), each player for themselves.
- "Start the game normally" in the launcher opens the plain game (menu and lobby, max 4 players).
- Windows may ask to allow the launcher and the game in the firewall: allow both (private
  networks). Over the internet the host needs ports 28960 (UDP) and 28970-28972 (TCP/UDP), or
  use a VPN.

UNINSTALL
- Close the launcher and delete its folder. (If you copied the files into the game folder,
  delete d3d9.dll, the two "ZombiesX Launcher" files and the zombiesx folder there.)

-----------------------------------------------------------------------------------------------

INSTALACE (každý hráč, host i ti, kdo se připojují)
1. Rozbal tuhle složku kamkoli (třeba Dokumenty\ZombiesX). Soubory nech pohromadě.
2. Spusť "ZombiesX Launcher.exe". Poprvé se zeptá na jazyk a kde je hra: vyber exe hry
   ("CoDWaW LanFixed.exe" nebo "CoDWaW.exe").
   Dokud launcher běží, nakopíruje ZombiesX (d3d9.dll a složku zombiesx) ke hře; po jeho zavření
   je zase odstraní (d3d9.dll, který tam byl, vrátí zpátky).
   (Zkopírovat vše do složky hry jako dřív funguje taky.)

HRANÍ
- Spusť "ZombiesX Launcher.exe".
- Host: "Hostovat hru", vyber mapu a nastavení, počkej, až budou všichni připraveni, "Spustit hru".
- Ostatní: "Připojit se". Hry v síti (i přes VPN jako ZeroTier nebo Radmin) se objeví samy, jinak
  zadej IP hosta. Dej "Jsem připraven"; hra se ti spustí a připojí, jakmile host spustí svou.
  Kdo přijde později, připojí se do rozehrané hry.
- Custom mapy: hostova mapa musí být v mods\<mapa> (jako obvykle) nebo ve složce map z nastavení
  launcheru (ozubené kolečko). Kdo ji nemá nebo má jinou verzi, stáhne si ji v lobby od hosta.
- Nastavení launcheru (ozubené kolečko): hra, další složka s mapami a počítadla na obrazovce
  (kolik zombíků žije, kolik jich zbývá do konce kola), každý hráč sám pro sebe.
- Windows se může zeptat na povolení launcheru a hry ve firewallu: povol obojí (soukromé sítě).
'@ | Set-Content -Encoding utf8 (Join-Path $out "README.txt")

$zip = Join-Path $root "release\ZombiesX.zip"
Remove-Item $zip -ErrorAction SilentlyContinue
Compress-Archive -Path (Join-Path $out "*") -DestinationPath $zip
Get-ChildItem $out | Select-Object Name, Length
"zip: $zip"
