# WaW Zombies >4 players: research notes (2026-10-19)

## Game install facts (E:\Smazenky\Call of Duty - World at War)
- Version 1.7, CD release, Czech localisation.
- `CoDWaW.exe` / `CoDWaW_orig.exe` (identical, MD5 5924EF5A...): SP/co-op/Zombies exe. **Code is SecuROM-encrypted** (sections `stxt774`, `stxt371`), so it can't be disassembled statically.
- `CoDWaW LanFixed.exe` (MD5 19A32A20...): unencrypted SP exe. Its layout **matches the Steam 1.7 addresses** used by JezuzLizard's T4SP-Server-Plugin (e.g. `Com_Printf` 0x59A2C0, `Dvar_FindVar` 0x5EDE30). **This is the binary to reverse.**
- `CoDWaWmp.exe`: MP exe, not encrypted.

## Where Zombies runs
Zombies is part of the SP executable's co-op mode, not MP. The co-op party system lives in the SP exe (`party_maxplayers`, `pc_gamesetup_coop`, `msgcoop_*`).

## The 4-player cap is structural in the SP exe
`sv_maxclients` registration in LanFixed exe @ 0x6319A0:
```
push 0x887770        ; description
push 0x25            ; flags
push 4               ; max
push 1               ; min
mov  eax, 4          ; default
mov  edi, 0x84f6fc   ; "sv_maxclients"
call 0x5eeea0        ; Dvar_RegisterInt
mov  [0x23d5c30], eax
```
MP exe (`CoDWaWmp.exe` @ ~0x57AD26): same call with default 0x20 (32), min 1, **max 0x40 (64)**.

Raising the dvar clamp alone won't help. These static arrays are sized MAX_CLIENTS = 4. Offsets come from T4SP-Server-Plugin `src/game/structs.hpp`, commit bf1632f4:

| Struct | Field | Note |
|---|---|---|
| serverStatic_s | `client_s clients[4]` @0x171410 | each client_s ≈ 0x58D30 bytes |
| serverStatic_s | `snapshotEntities[4][5376]`, `snapshotClients[4][64]`, `snapshotActors[4][512]`, `snapshotAnimCmds[4][16384]` | per-client snapshot ring buffers |
| serverStatic_s | `nextSnapshot*[4]`, `playerScore[4]`, `playerDeaths[4]` | |
| serverStaticHeader_s | pointer arrays `[4]` | |
| client_s | `muteList[4]` | |
| snapshot_s (client) | `clientState_s parseClients[4]` | net receive side |
| cg_s (client) | `clientInfo_t clientInfo[4]`, `score_t scores[4]` | scoreboard/HUD |
| sentient_s | `meleeAttackerSpot[4]` | AI melee slots around players |
| actor_s | `ai_suppression_t Suppressant[4]` | |
| gentity_s | `flame_timed_damage[4]` | |

Entity numbers 0..3 are reserved for players in `g_entities`. Expect hard-coded `cmp reg, 4`, loop bounds, and net message bit-widths throughout the code. All of these would have to be found and patched.

## Script-side (GSC) 4-player assumptions
Source: SyndiShanX/COD-GSC-Source `WAW-GSC/maps/_zombiemode*.gsc`
- `player.entity_num = player GetEntityNumber()` drives character model, viewhands, and voice (`"plr_" + index + "_vox_..."`). Only 4 characters/voice sets exist.
- Spawn/revive points matched via `script_int == entity_num + 1` (maps place 4 of them).
- Zombie count already scales: `max += (players-1) * zombie_vars["zombie_ai_per_player"]`.
- Points, perks, and powerups are mostly per-player loops over `get_players()`, so they're fine for N players.

All of this is fixable in GSC (wrap with `% 4`, add extra spawn structs).

## MP exe has a working actor/AI system
- WaW MP attack dogs: `maps/mp/_dogs.gsc` → `dog = level.dog_spawner spawnactor(); dog setgoalnode(...)`.
- MP has `maps/mp/animscripts/` (dog_* plus shared/utility/traverse), path nodes, `Actor_*`, and `addtestclient` (bots).
- The MP exe even references `nazi_zombie_*` map names and zombie overlays.
- Open question: does the MP actor code fully support the **human** species (zombie animscripts, melee, traversals, window boards)? SP animscripts for zombies would need porting to `maps/mp/animscripts`.

## MP port ruled out (2026-10-19)
- Zombie AI uses the generic SP human animscripts (`animscripts/*.gsc`). Together with the `_zombiemode*` scripts they call 335 engine builtins, and **97 are missing in the MP exe**. Among them is the whole anim-tree API (`setanim`, `clearanim`, `setflaggedanimknob*`, `animscripted`, `useanimtree`), with about 600 uses.
- MP actors (dogs) use `setanimstate("move_run")`. The dog states are hard-coded strings in `CoDWaWmp.exe`, so MP has no general anim system for AI.
- Custom maps (~99 in E:\Smazenky\smazpacky\ZombiePacks) are SP mods with compiled SP scripts in mod.ff.
- Side note: SP and MP share the XAssetType enum and fastfile version (IWffu100 / 0x183). GameWorldSp and GameWorldMp have identical layouts.
- **Decision: patch the SP engine (route 2).**

## SP engine: what we know (LanFixed exe)
- `svs` (serverStatic_s) base ≈ 0x23D5C80. `sv_maxclients` dvar ptr at 0x23D5C30.
- `svs.clients` static array at **0x2547090**, stride 0x58D30 (94 code sites use that stride).
- SV_ChangeMaxClients ≈ 0x6319A0 (registers sv_maxclients 1..4, then copies clients through a hunk temp buffer).
- svsHeader-like pointer table at 0x300DC40 (snapshotClients[4] ptrs), 0x300DC50 (snapshotActors[4] ptrs), filled at 0x639A01. These can be redirected.
- Direct code refs into 4-slot server arrays: clients 176, snapshot counters 37, deaths/score 27, animCmds 10, snapshotClients 5, snapshotActors 5 (scan: scratchpad rangescan.py).
- Still to map: g_entities/level.clients (game), cl/cg arrays (client), netcode bit widths, AI per-player arrays.

## Game-side and client-side globals (found 2026-10-19)
- `g_entities` 0x176C6F0 (1024 × 0x378). `level` (level_locals_s) 0x18F5D88.
- `g_clients[4]` 0x18ED068 (4 × 0x2348). It sits right before `level`. **Only G_InitGame (0x502020) references it directly**; everything else goes through `level.clients`.
- G_InitGame hard-codes `level.maxclients = 4` (0x18F6DC0) and `level.num_entities = 4` (0x18F5D94). It calls SV_LocateGameData(g_entities, 4, 0x378, clients, 0x2348, actors, 0x31B8, ...), which stores to 0x23D4AD8..0x23D4AFC.
- `cgArray` (cg_s) 0x34732B8. `level_bgs` 0x1855830. `cg_bgs` 0x3530420. In both bgs_s, `clientInfo[4]` is at +0x87A28 (stride 0x594). cg_s `scores[4]` is at +0xB8150. snapshot_s `parseClients[4]` is at +0x544CC.
- SV_DirectConnect 0x62E3A0 loops to `sv_maxclients` (dynamic). It contains "join in progress isn't allowed in COOP", which needs checking. A party slot lookup goes through FUN_0064f9e0(&0x4DA9A00).

## Server snapshot header and bots
- `svsHeader` at 0x300DC00 is rebuilt by FUN_00639910 (CoD4-style header for the snapshot worker threads).
  - Per-client pointer arrays: snapshotEntities 0x300DC30 (buffers 0x26AA58C/0x2819D8C/0x298958C/0x2AF8D8C, stride 0x16F800), snapshotClients 0x300DC40, snapshotActors 0x300DC50, animCmds 0x300DC88.
  - The header needs relocating or extending too.
- Bots: FUN_00636070 loops over svs.clients and, for clients with `+0x24 == 0` (netadr type NA_BOT), calls FUN_00635df0 = SV_BotUserMove (random input; `sv_botsPressAttackBtn` dvar ptr 0x2FCDA74).
- No "addtestclient" command exists in WaW SP. Plan: add one in our DLL by building an NA_BOT netadr and calling SV_DirectConnect, as CoD4's SV_AddTestClient does. Bots fill slots for single-PC testing.
- `client_s + 0x11544` = gentity pointer (set in SV_DirectConnect).

## Test harness (working 2026-10-19)
- `tools/build.ps1` builds d3d9.dll and copies it into `testgame/`. `testgame/` holds a copy of the LanFixed exe (T4M LAA-patched it; backup is `CoDWaW.exe.bak`) plus junctions to the real install's main/zone/mods.
- `tools/run_test.ps1 [-Map] [-Extra] [-Linger]` launches windowed, waits for CS_ACTIVE, and prints log lines. The log is `E:\Smazenky\Call of Duty - World at War\main\console.log` (written through the junction).
- **Command-line devmap pitfall:** a map started before the profile signs in (sign-in happens when the main menu opens) gets reloaded after the AUTOSAVE_LEVELSTART save. The reconnect then fails with EXE_ERR_HOSTALREADYCONNECTED (host needs slot 0, SV_DirectConnect 0x62EB4F).
  - Fix: `+set zx_autostart "devmap X"`. The DLL runs it once controller 0 is signed in (flag at 0x229A0F0, set by 0x5FC130).
- **Bots:** `zx_addtestclient [n]` or `+set zx_autobots n` (added from the server frame via a hook on 0x636070 once the host is active).
  - Sequence: NA_BOT netadr + userinfo through sv_cmd_args (0x1F52938) → SV_DirectConnect → set `client+0x52BFC = 1` (test-client flag; otherwise SV_SendClientGameState drops it with EXE_NEEDSTATS) → SV_SendClientGameState (0x62F500) → SV_ClientEnterWorld (0x62FC30, eax=client, push usercmd) → ClientBegin (0x67C160, ecx=clientNum) notifies "begin".
  - Requires `party_joinInProgressAllowed 1` (set automatically).
- Game ClientConnect = 0x67BF40 (touches level_bgs.clientInfo at 0x18DD258, stride 0x594). Script callback handles at 0x190AC44.. (PlayerConnect at 0x190AC48).
- `developer_script 1` + `replay_debug 1` print the _callbackglobal trace. In the retail exe, _debug.gsc then throws harmless "debug hudelems" errors.

## Server-side relocation plan (16 players)
`re/scripts/gen_reloc.py` classifies operands; report in `re/out/reloc_report.txt`.
- **Relocate adjacent arrays as ordered groups**, so "end of A == start of B" stays consistent:
  - clients: svs.clients 0x2547090 ×0x58D30 → 176 elem refs, 3 loop ends, 1 field-loop end (0x63A3E3 `cmp edi,0x26ffa24` = end + 0x55494). The 6 abs refs to 0x26AA550 are the next field (numSnapshotEntities), not relocated.
  - snapshots: nextSnapshotEntities/Clients/Actors[4] 0x26AA55C/6C/7C, then snapshotEntities 0x26AA58C ×0x16F800, snapshotClients 0x2C6858C ×0x2500, snapshotActors 0x2C7198C ×0xF000. Contiguous up to 0x2CAD98C, which is the next field.
  - animcmds: nextSnapshotAnimCmds 0x2CECDE8 [4], snapshotAnimCmds 0x2CECDF8 ×0xB0000. End 0x2FACDF8 is a field.
  - deaths/score: 0x2FAD48C / 0x2FAD49C.
- Pitfalls handled:
  - Collision-mask constants (0x280E833, 0x281C011, 0x2C0EC33...) fall inside the snapshot range. Big snapshot buffers are only referenced at exact slot bases.
  - 0x62E656 `cmp esi,0x2CECDFC` is the challenge-table loop bound → SKIP.
- svsHeader (0x300DC00) has embedded [4] arrays: +0x20 nextSnapshotEntities copy, +0x30/+0x40/+0x50 snapshot buffer pointers, +0x88 animCmds pointers. Move them out to 16-slot arrays.
  - Its init FUN_00639910 is unrolled for 4 → post-hook fills slots 4..15.
- **Unrolled 4-slot client checks** (must be replaced with loops):
  - FUN_00636390: count clients with state > 1.
  - FUN_006363c0: count clients with state == 4 && field+4 == 10.
  - FUN_00636470 (server frame, part of it), FUN_00518830 (script method), FUN_0052e5c0, FUN_0054f1e0.

## Status 2026-10-20: 16 players on the server/host side
Host + 15 bots on nazi_zombie_prototype for 180 s: no crash, 0 script errors.
- Capacity: `zx_maxplayers N` (cmdline) or d3d9.ini `[ZombiesX] MaxPlayers` (default 16, 4..64). In game, `sv_maxclients` / `party_maxplayers` can be set up to N.
- Relocation table: 480 sites (re/scripts/gen_reloc.py → t4m/t4m/ZX_RelocTable.h).
- Lessons:
  - **Biased bases:** the compiler folds `&arr[i - K]` into one constant that can land inside another struct. That broke moving `cg.bgs` (a sub-struct of cg_s) out on its own.
    - Fix: T3 "anchored extraction" leaves parents in place. Per-player arrays move to parent + D, pointer-relative disps get + D, and both bgs instances share one D.
  - Per-client C++ objects at 0x46E5DD0 (0x808 each; collision, used by Pmove). They're constructed in CRT init by 0x7E8A10 (count 3) and destroyed by 0x7EA4C0. Element 4 overlapped level.actors (0x46E7DF8) → crash.
  - Byte-offset loops (`cmp esi, 0x1650`, `cmp edi, 0xde0`) and end + field loop bounds need their own patches.
- Scripts: zombiesx/scripts/maps/{_callbackglobal,_zombiemode,_zombiemode_prototype,_zombiemode_asylum}.gsc (breadcrumbs, spawn points round-robin + side offset, late joiners).
- Debug tools: tools/debug_run.py (Win32 debugger, reports first access violation with stack), tools/sample_threads.py (stacks of a hung game), tools/bisect.ps1 + `zx_skip`.

## Status 2026-12-20
- Real remote players work (MainPC host + PC2 client + 14 bots, 2026-10-20): snapshot clientNum bits, delta age limit for the 64-entry clientState ring, EXE_TOOFEWPLAYERS. Done: mute list, score HUD/names/colors, character/voice sets (`entity_num % 4` substitutions), party name copy.
- "Crash on game exit" (screenshot 2026-10-20 18:10) no longer reproduces. Exit to menu was clean in the 22:56 two-PC session and in debugger runs with 1 and 15 bots (exit, reload map, re-enter).
- **pack(1) leak (fixed):** `xasset.h` lacked a `#pragma pack(pop)` after `struct XAsset`, so every file including T4.h compiled with pack(1). safetyhook.cpp (default packing) wrote past the end of hook objects declared there (MidHook 0x75 vs 0x78 bytes). That corrupted `AutoStart_Frame`'s `done` flag (autostart never ran with VS 17.14). Asserts in structs.hpp/clientscript (enabled for a test build) report no new size mismatch with the fix.
- Test launches with `zx_autostart` delete `%LOCALAPPDATA%\Activision\CoDWaW\__CoDWaW` (the "safe mode?" prompt after a killed run). The autostart flag is read at DLL init, because the game splits the command line buffer in place later.

## Status 2026-12-22: game settings (roadmap step 1)
- Host settings as `zx_*` dvars (list in README). The helpers are appended to `maps/_zombiemode_utility.gsc`. Substitutions call them as `maps\_zombiemode_utility::zx_...` and hook these stock points:
  - spawn health assignment, fire damage share, `set_zombie_var` of zombie_max_ai / zombie_ai_per_player / zombie_score_start
  - `get_enemy_count() > 31`, the spawn delay `wait`, `set_run_speed()`'s roll, `level.first_round = true` (start round + player health thread), `level.zombie_total = max`, `player_add_points`
- Checked on prototype and asylum, and against the generic `_zombiemode.gsc` from SyndiShanX/COD-GSC-Source (sumpf/factory and most custom maps).
- GSC `println` needs `developer_script 1`, which starts stock `_debug.gsc` loops that fail in this exe (no debug hudelems). Use the `zx_log( text )` builtin (ZX_Scripts.cpp) instead.
- T4M's `Scr_GetString` wrapper threw the result away (push/pop eax around the call). Fixed: eax = index, esi = instance, result in eax.

## Joining by IP without the party (2026-12-22)
- The SP exe has **no `connect` command** ("Unknown command"), so the old `ZombiesX Join.bat` never worked. Clients normally reach a co-op server only through the party: the host's "Go" message calls 0x6485F0 `(localClientNum, hostInfo*, const char* map, netadr_t)`. That function sets clc.serverAddress (0x300FFF8, 0x18 bytes) and state 4 (connecting), and loads the map's fastfiles itself (map = 3rd argument) before connecting.
- `zx_connect <ip[:port]> <map>` calls it directly. netadr: type 4 = NA_IP, port in network byte order.
- Packets: NET_SendPacket (0x6790E0) has a "via Demonware socket router" flag (2nd argument; CL_CheckForResend passes 1). The router only passes addresses that the party registered (XNADDR + key), otherwise "DROPPING n byte packet because we're still connecting to the remote address". `ZX_EnableDirectNet` patches the flag to 0 (plain UDP). Host and client both need it.
- Auth: SV_DirectConnect (0x62ED3D) skips the Demonware auth ticket if dvar `systemlink` is true or the address is loopback/bot. Otherwise "Not a lan address!" -> "Decryption of auth ticket failed" and the client gets an error. `default_systemlink.cfg` does not set `systemlink`; the LAN menu does.
- `zx_host <map>` = direct net + `exec default_systemlink.cfg; set systemlink 1; set party_joinInProgressAllowed 1; devmap <map>`. `zx_connect` enables direct net and `systemlink 1`.
- Two instances run on one PC: the second binds 28961. `tools\two_instance_test.ps1` gives the client its own `fs_homepath` (copy of `%LOCALAPPDATA%\Activision\CoDWaW\players`) so it writes its own console.log. Verified: host + client in game (client = num 1).
- Late joining needs nothing extra: the engine spawns the player at once and the scripts give the start points.

## Launcher (2026-12-22, roadmap steps 2/3)
- `launcher\ZombiesX.Launcher`: WPF on .NET Framework 4.8 (part of Windows 10 1903+ / 11), single exe, no dependencies. English/Czech (`Loc.cs`; `{local:L key}` in XAML).
- The DLL opens it when the game starts without `zx_launched` / `zx_autostart` / `zx_nolauncher` (and exits the game).
- Lobby protocol: JSON lines over TCP 28970. Discovery: UDP 28971 broadcast on every adapter's subnet broadcast + 255.255.255.255 + loopback. Map files: TCP 28972 ("GET <path>" -> int64 length + bytes, only files in the shared list, paths checked against the mod folder).
- The host's server is up when it answers `getstatus` on 28960 (`getinfo` gets no answer in this exe); then the lobby gets "start".
- Verified on one PC (tools\launcher_test.ps1): discovery, lobby state/settings on the client, ready -> host start -> client joins.
- Pitfall: the client must subscribe to lobby events before it starts reading (the first state came before the window listened).

## Custom maps (2026-12-22)
- **Shadow mod folder:** with `fs_game` set and `logfile` on, the game writes console.log into `<game folder>\mods\<mod>\`. If the real mod is in `%LOCALAPPDATA%\Activision\CoDWaW\mods\<mod>`, that log-only folder breaks mod loading. UGX maps then fail at load:
  - Battlestar Galactica: `level.flag` undefined in `flag_wait`
  - Yote's Lair: `level.hudelem_count++` on undefined
  - minecraft: "getent used with more than one entity"
  - Also happens with stock WaW and the old T4M. After removing the folder all three run. The launcher removes such a folder (no .ff/.iwd inside) before starting a custom map (`GameEnv.RemoveShadowModDir`), and only counts folders with mod.ff as mod folders. Map downloads go to %LOCALAPPDATA%.
- Testing custom maps: run without logfile and check the server with `getstatus` (`tools\map_test.ps1`). Test window settings get archived into the shared profile (`players\profiles\<name>\config.cfg`), so the test scripts put the profile back afterwards.
- Scripts inside a mod (.iwd / loose files) are read by Scr_ReadFile_LoadObj (0x68AED0), not Scr_ReadFile_FastFile. Scr_ReadFile (0x68AFA0) prefers the file system when fs_game or developer is set. Both are patched now. Before, our substitutions called `maps\_zombiemode_utility::zx_*` in scripts whose utility file came from the mod and wasn't patched ("unknown function" in the_small_one).
- The UGX mod menu starts maps with `systemlink 0; onlinegame 0; arcademode 0; set ui_gametype zom; set ui_mapname <map>; set zombiemode 1; map <map>`; its game-mode screen (GunGame, Arcade...) is shown inside the map after loading.

## Remaining work
1. Lobby: done by the launcher. Its host starts `zx_host <map>` and its clients `zx_connect <ip> <map>`; the in-game party stays at 4. Still to try on two real PCs (firewall prompts, VPN discovery).
2. AI per-player arrays:
   - actor.Suppressant[4] is safe: FUN_004e0fd0 finds a slot by suppressor, else takes the oldest.
   - sentient.meleeAttackerSpot[4] and gentity.flame_timed_damage[4] still need checking. The T4M offset 0x1D8 for flame_timed_damage looks wrong (FUN_00533f70 initializes other fields there).
3. Per-client bitmasks / other net field widths (anything that packs client numbers in < 4 bits).
4. Zombie count: stock round_spawning already adds `zombie_ai_per_player` (6) × multiplier per extra player (16 players, round 10: ~294 zombies vs 78 for 4), but at most 32 are alive (`get_enemy_count() > 31`, actor pool). Decide on scaling vs raising the actor limit.
5. Other stock maps (asylum, sumpf, factory) and custom maps.

## Build status
- T4M-Enhanced builds with VS2022 BT (Release|Win32) → `t4m/t4m/Release/d3d9.dll`. Fixes: Release config, `<setjmp.h>`, LTCG off.
- The user's installed `d3d9-.dll` (disabled) = T4M from the map packs (MD5 61FC1E90...).

## Patch design (draft)
1. **Delivery:** fork T4M-Enhanced (d3d9.dll proxy, already used by many custom maps) and add an `8players` component. All LAN players need it, because client-side arrays change too.
2. **Static arrays not inside larger structs** (svs.clients, svs snapshot tables, g_clients): allocate 8-slot arrays in the DLL, then rewrite every instruction operand that points into the old array (`new_base + offset`).
   - Loop-end bounds (`old_base + 4*stride`) become `new_base + 8*stride`.
   - Patch list = union of Ghidra references and a raw capstone operand scan (Ghidra misses some `sub reg, imm` forms).
3. **[4] arrays embedded inside larger structs** (bgs clientInfo, cg scores, snapshot parseClients, client_s muteList, AI per-player arrays): these can't grow in place.
   - Static instances: redirect operands to external arrays.
   - Pointer-based accesses (`cg.snap->parseClients[i]`): hook the functions.
4. **Hard-coded 4s:** G_InitGame's maxclients/num_entities, the `sv_maxclients` registration max, entity-number `< 4` checks, net bit widths. Candidates: ~104 functions that touch client data and contain a 4-like constant (heuristic list in decomp corpus).
5. **GSC side:** characters/voices via `entity_num % 4`; extra spawn points. Custom-map compiled scripts need a per-map check.

## Workspace
- Tools (current PC, 2026-12-20): Ghidra 12.2 at C:\Program Files\ghidra_12.2_PUBLIC, JDK 25 (C:\Program Files\Java\jdk-25), Cheat Engine 7.5. Ghidra scripts run on **Python 3.13** (`py -3.13`, PyGhidra 3.2.0 + JPype 1.5.2 from Ghidra's pypkg); JPype doesn't work on Python 3.14. The project owner in `WaW.rep/project.prp` must match the Windows user.
- Game paths: the test game is `testgame\` (full copy); console.log goes to `testgame\main\console.log`, the profile and the `__CoDWaW` crash marker to `%LOCALAPPDATA%\Activision\CoDWaW`.
- Earlier PC: Ghidra 12.1.4 and VS Build Tools on F:, game install on E:\Smazenky.
- `re/bin/CoDWaW_sp.exe` = copy of LanFixed exe. `re/bin/CoDWaW_mp.exe` = copy of MP exe.
- `re/ghidra_proj/WaW/WaW.gpr` = Ghidra project (12.8k functions, 1.08M instructions). `re/scripts/symbols_sp.tsv` = 574 known SP symbols (T4SP plugin, T4M, t4-rtx).
- `re/scripts/`: `gh.py` (PyGhidra helper), `apply_symbols.py`, `autoname_from_strings.py` (67 names), `decomp.py`, `dump_all.py`, `inventory.py`.
- `re/out/decomp/sp_all.c` = full decompilation (18.5 MB). `re/out/inventory.md` = per-region reference list (871 refs).
- Build toolchain: VS 2022 Build Tools (MSVC 14.44) in C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools, Windows SDK 10.0.22621. tools\build.ps1 finds MSBuild with vswhere; the linker writes `Release\d3d9.map` (to look up DLL globals).

## Candidate routes (original assessment)
1. **Port Zombies to the MP exe (most realistic).** 64-client netcode already works, LAN works, AI actors exist. Work: port `_zombiemode*` GSC to MP gametype; port zombie animscripts; make maps compile as MP (needs map sources; custom maps with source are easiest); character/HUD fixes.
2. **Patch the SP engine to MAX_CLIENTS = 8 (hardest).** Relocate every 4-sized array above (server, client, cgame, AI), patch all loop bounds/compares/bit widths, then GSC fixes. Done as a d3d9.dll proxy (like T4M) or by hand-patching LanFixed exe. It's months of RE, with high crash risk (snapshot/netcode).
3. **Existing projects to check:** "The Rising" (ModDB; claims up to 64 players, details conflicting); Plutonium T4 (8-player claims come from BO2 threads, unverified for T4, and online-account-based).

## Resources
- JezuzLizard/T4SP-Server-Plugin: SP exe structs/symbols/decomp (use commit bf1632f4 or branch `thar-be-vm`; `main` is stripped).
- JezuzLizard/t4sp_bot_warfare: bots in T4SP zombies.
- JBShady/T4M-Enhanced: d3d9.dll proxy hooking framework for the SP exe, with `include/cod/structs.hpp`.
- xoxor4d/t4-rtx: another SP-exe hooking codebase (level_locals @ 0x18F5D88).
- SyndiShanX/COD-GSC-Source (WAW-GSC): full stock GSC, SP+ZM+MP.
- JBShady/COD5-Remastered: modded stock zombie scripts.
- ineedbots/t4_bot_warfare: MP bots (testclient handling).
