# Builds release\ZombiesX\ (+ .zip): the files a player copies into their WaW folder.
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
1. Open your Call of Duty - World at War folder (where "CoDWaW LanFixed.exe" or "CoDWaW.exe" is).
2. If there is already a d3d9.dll, rename it to d3d9.dll.bak (it is probably T4M; ZombiesX
   already contains T4M).
3. Copy d3d9.dll, "ZombiesX Launcher.exe", "ZombiesX Launcher.exe.config" and the zombiesx
   folder into that folder.

PLAY
- Start the game as usual. The ZombiesX launcher opens instead (the first time it asks for the
  language).
- Host: "Host a game", pick the map and the settings, wait until everyone is ready, "Start game".
- Others: "Join a game". Games on your network (also over VPNs like ZeroTier or Radmin) show up
  by themselves; otherwise type the host's IP. Click "I'm ready"; your game starts and joins as
  soon as the host's game is running. Late players can join a running game at any time.
- Custom maps: the host's map has to be in mods\<map> (as usual). Players who don't have it, or
  have another version, download it from the host in the lobby.
- "Start the game normally" in the launcher opens the plain game (menu and lobby, max 4 players).
- Windows may ask to allow the launcher and the game in the firewall: allow both (private
  networks). Over the internet the host needs ports 28960 (UDP) and 28970-28972 (TCP/UDP), or
  use a VPN.

UNINSTALL
- Delete d3d9.dll, the two "ZombiesX Launcher" files and the zombiesx folder (rename
  d3d9.dll.bak back if you had one).

-----------------------------------------------------------------------------------------------

INSTALACE (každý hráč, host i ti, kdo se připojují)
1. Otevři složku Call of Duty - World at War (kde je "CoDWaW LanFixed.exe" nebo "CoDWaW.exe").
2. Pokud tam už je d3d9.dll, přejmenuj ho na d3d9.dll.bak (nejspíš T4M; ZombiesX ho už obsahuje).
3. Zkopíruj tam d3d9.dll, "ZombiesX Launcher.exe", "ZombiesX Launcher.exe.config" a složku zombiesx.

HRANÍ
- Spusť hru jako obvykle. Místo ní se otevře ZombiesX launcher (poprvé se zeptá na jazyk).
- Host: "Hostovat hru", vyber mapu a nastavení, počkej, až budou všichni připraveni, "Spustit hru".
- Ostatní: "Připojit se". Hry v síti (i přes VPN jako ZeroTier nebo Radmin) se objeví samy, jinak
  zadej IP hosta. Dej "Jsem připraven"; hra se ti spustí a připojí, jakmile host spustí svou.
  Kdo přijde později, připojí se do rozehrané hry.
- Custom mapy: hostova mapa musí být v mods\<mapa> (jako obvykle). Kdo ji nemá nebo má jinou
  verzi, stáhne si ji v lobby od hosta.
- Windows se může zeptat na povolení launcheru a hry ve firewallu: povol obojí (soukromé sítě).
'@ | Set-Content -Encoding utf8 (Join-Path $out "README.txt")

$zip = Join-Path $root "release\ZombiesX.zip"
Remove-Item $zip -ErrorAction SilentlyContinue
Compress-Archive -Path (Join-Path $out "*") -DestinationPath $zip
Get-ChildItem $out | Select-Object Name, Length
"zip: $zip"
