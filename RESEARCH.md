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

## AI per-player arrays: checked (2026-12-22)
- **actor.Suppressant[4]:** slot found by suppressor, else the oldest (FUN_004e0fd0).
- **sentient.meleeAttackerSpot[4]:** hardware watchpoints on the host's sentient (+0x40..+0x4C) while zombies hit the host saw only the clear at init and savegame load. Zombie mode doesn't use it (zombies melee from script).
- **gentity.flame_timed_damage[4]:** each entry stores its attacker, so it's a list of up to 4 burning attackers per target, not indexed by client.
- None of them overflows with more players; at most a 5th simultaneous flamethrower on one target adds no afterburn.

## More than 32 actors: inventory (2026-12-22, roadmap step 4)
`re\scripts\actor_inventory.py` -> `re\out\actor_inventory.txt` (36 functions).
- `level.actors` (level_locals + 0x1C = 0x18F5DA4) is a **pointer**. G_InitGame sets it to the static array 0x46E7DF8 (32 × 0x31B8 = 0x63700, ends 0x474B4F8), so a bigger allocation can be swapped in at 0x5024E7.
- Loops over actors: `cmp reg, 0x20` (Actor_Alloc 0x4B4CC2, 0x4B5882, 0x4B58BF/F2, 0x4BD511, 0x51202D/0x5122A1, 0x51368E, 0x513870, ...) and byte-offset ends `cmp reg, 0x63700` (0x4B4E1F, 0x4B52E2, 0x4B92A2, 0x54ECEA, 0x5660BD, SV snapshot builder 0x63916A).
- G_InitGame/0x513C5B register (array, size) pairs with the server at 0x23D4AD8.. (gentities 0x378, gclients 0x2348, actors 0x31B8 at 0x23D4AF0/AF4), as in SV_LocateGameData. The server's snapshot builder FUN_00638bb0 walks the actors from there.
- `mov [0x18F6DD8], 0x20` at 0x51387B: probably a max-actors field; check it.
- Actors have C++ members: CRT init/exit (Unwind@007e8550, FUN_007ea220) construct/destroy the 32 static actors with `mov edi, 0x1f` loops, like the per-client collision objects. A new array has to be constructed the same way.
- Sentients: pool = 4 players + 32 AI (0x24 checks, already grown by extra players); grows by extra actors too. Same for actor.sentientInfo (anchored, one entry per sentient).
- Per-actor static arrays, found by actor index computations `(actor - level.actors) / 0x31B8`:
  - 0x190B5C4 int[32] (anim info, FUN_004b5310)
  - 0x18DE8A8 [32 × 0x458], cleared on spawn at 0x4B5xxx; ends at the sentient pool 0x18E73C0
  - 0x1732100 [32 × 8], cleared by FUN_004b52c0
  - Savegame load checks the actor number `<= 0x20` (around 0x4D....; see `/ 0x31b8 + 1` in the corpus)
- Network (actorState_s = 0x78 bytes, 29 delta fields, field table 0x8368C0):
  - Server ring per client: svs.snapshotActors[client] (relocated group "snapshots", stride 0xF000 = 512 states). The index is `nextSnapshotActors[client] % svs.numSnapshotActors` (0x26AA558, set to 0x200 at 0x631A00 and 0x631C0E); the slot base is `client << 9` (0x6390EC `shl edi, 9`). The snapshot builder FUN_00638bb0 walks the actors to offset 0x63700 (0x63916A).
  - Actor index on the wire is **5 bits**:
    - server MSG_WriteDeltaActor FUN_0067ad10 (generic delta FUN_0067a7e0(..., 0x1d, 5, fields) and the full index FUN_00674d00(idx, 5))
    - client CL_ParseActors FUN_0064baa0 (FUN_00674f50(5); its log text says 7)
  - Client ring: cl.parseActors[512] at clientActive + 0x242540 (cl base 0x3058528?), index cl + 0x25120, mask 0x1FF (8× in FUN_0064baa0). CL_GetSnapshot reads it through parseActorsPtr/maxActorStates ([0x32A9A68] / [0x32A9A6C]).
  - CL_GetSnapshot clamps numActors to 0x20 (0x63A6AA / 0x63A6AF) and copies them into the cgame snapshot's actors[32] at snapshot + 0x5471C, right after parseClients[4] (+0x544CC); it's the last member (snapshot size 0x55620, two instances like parseClients).
- **bgs.actorInfo[32]** (0x458 each) follows bgs.clientInfo[4] (rel_off 0x87A28 + 0x1650 = 0x89078) in both bgs instances: game 0x18DE8A8, cgame 0x35B9498. Both are indexed by actor index; cgame by actorState.actorIndex from the snapshot. Relocate like bgs_clientInfo (T3 anchored, 2 instances). The cgame snapshot actor list is read at snapshot + 0x5471C/0x54720/0x54724 with count at snapshot + 0x20C0 (FUN_00673030/00673380).
- **entityState lerp.u.actor.index.actorNum** (es + 0x54) is a network field with **5 bits** (netField entry 0x833830: name, offset 0x54, bits 5). It's set to the actor index on spawn and to 0x20 ("none") on free (0x4B4E4C `mov [ecx+0x54], 0x20`). Widen the bits and the sentinel. corpseNum (entry 0x833B40) shares the offset for corpses (separate pool).
- 0x190B5C4 int[32]: indexed `[reg*4 + 0x190B5C4]` in many AI functions; neighbours at +0xA0 / +0xA4 (0x190B644 / 0x190B648, written together with it in FUN_00501990) still to be identified (maybe arrays of their own).
- 0x1732100 [32 × 8] (pairs: value 0x3FF = none, 0): indexed `[reg*8 + 0x1732100/4]` (FUN_004c6950...), cleared by FUN_004b52c0 (pointer loop to 0x1732204). Followed by other data at 0x1732200 (float array, FUN_004ca450/004cad10). Pointer compares `cmp reg, 0x1732108 / 0x173210A` in FUN_004c1520 / 004c1680 need a look.
- The cgame snapshot clamp `cmp ecx, 0x20` and the loop bounds are `cmp reg, imm8` (sign-extended, max 127). For up to 256 actors they get a jump to a generated stub with a 32-bit compare.
- Plan (done, see below): capacity `zx_maxactors` (d3d9.ini MaxActors, default 64, max 256).

## More than 32 actors: implemented (2026-12-22)
`t4m/t4m/ZX_Actors.cpp`, tables from `gen_reloc.py` (growth "actors" = 256 slots, "sentients" = 36 + extra players + extra actors).
- Capacity: d3d9.ini `[ZombiesX] MaxActors` / `zx_maxactors` on the command line. Default 64; max 256 and at most 318 - players (the anchored per-sentient tables have to fit in an actor). Rounded down to a multiple of 16. The DLL registers `zx_actorcap` for the scripts.
- Server:
  - level.actors points to a new array (members constructed like the CRT does, 0x4D7970 at +0xD94)
  - loops: `cmp reg, 0x63700` ×6, `cmp reg, 0x20` ×5 (widened past 127 by `WidenCmp` stubs)
  - SpawnActor's unrolled count (8 × 4) and SetAILimit's 0..32 check
  - Actor_Free sentinel 0x20 -> 256
  - anim tree pointers (0x190B5C4) and the pair table (0x1732100) relocated, their loops patched
- Per-sentient tables (players + actors):
  - actor+0x1A88 (0x28 each) and actor+0x3170 (shorts): both anchored per actor in a block laid out like the actor array
  - **the u16 entity-handle list heads at 0x1734200 [36]**: right before the handle pool, so a sentient past 36 corrupted the pool (crash when freeing actors on restart). Relocated, its G_InitGame memset redirected.
  - SpawnActor's per-sentient loop (0x4E06C3), the savegame sentient loops (`cmp; mov [esp+x], eax; jl`, also widened)
- **FUN_004E1B60 nearby-sentient list**: 36 entries at [edi+0x3C], count +0xCC, no bounds check. More than 36 nearby actors overwrote the count and then far up the stack (crash at ~57 zombies). Entries past 36 are now dropped. This could also hit 16 players + 25 AI before.
- Network:
  - actor index 5 -> 8 bits (0x67ADC1/0x67ADF0 server, 0x64BB77 client); entityState actorNum netfield 5 -> 9 bits (0x833830)
  - server ring 16 × pow2(capacity) per client (numSnapshotActors, `shl edi, n`, svsHeader pointers, the loopback count 0x637CFD)
  - client ring 4096 (masks 0x1FF -> 0xFFF, cl+0x242540 -> new buffer, 0x64C6F4/FE)
- cgame:
  - snapshot actors[256] anchored (incl. `add ecx, 0x54724` at 0x673903, without which zombies were invisible)
  - bgs.actorInfo[256] in both bgs instances
  - CL_GetSnapshot clamp 256
  - cg memsets (0x66459B / 0x6653FA) also clear every anchored cg array
- Generator fix: `steps_by` didn't match strides below 10 (capstone prints them in decimal), so the pair table's loop end 0x4B5308 wasn't relocated.
- G_LoadGame (restart = level-start save) rebuilt the free entity list from entity 4: client slots 4..N-1 went to zombies, crash in the client end-frame loop (player patch bug). Starts at the capacity now (0x513583 stub).
- **Scripts**:
  - zombiemode calls `SetAILimit( 24 )`, so the stock game has at most 25 alive (the `> 31` check never mattered). Substituted with `zx_ai_limit( 24 )`: unset `zx_zombies_alive` keeps 24, otherwise the setting, at most capacity - 1.
  - Practical limit: **the script VM runs out of variables at ~90-115 zombies on Verrückt** ("exceeded maximum number of script variables"; variable ids are 16-bit, so the pool can't grow). The launcher slider stops at 64 (default 24).
- Tested (Verrückt, prototype; `zx_debug_zombies 1/2` logs the alive count every second, 2 also forces spawns):
  - 64 alive stable, visible, with map_restart ×2
  - 128 capacity: 98 alive until the script variables ran out; restarts OK
  - 256 capacity: 115 actors before the script limit
  - host + network client with 64 alive: no timeouts, no delta errors
- **Script variables, measured** (`tools/scr_vars.py <pid>` counts used VM entries: 16 bytes each at 0x3914710, 0x6000 objects then 0x10000 values at 0x3974700, free when flags +8 & 0x60 == 0):
  - base: Prototype ~7 900 values, Verrückt ~14 000
  - a zombie took ~493 values and ~142 objects; ~415 values per extra player
  - Thread dump on overflow (Scr_DumpScriptThreads, "count / var usage" per code position): every AI ran friendly fire tracking (4 threads), drop_gear, arcade-mode damage stats, the accuracy loop and the grenade watcher. Substituted away in zombiemode (`IsDefined( level.zombie_vars )`) -> ~424 per zombie.
  - What remains is mostly animscripts (notetracks, self.a.* fields, squad/battlechatter). Battlechatter/squad are wired through each other and the animscripts; left alone.
  - Limits now: Verrückt ~120 zombies (1 player) / ~107 (16 players), Prototype ~131 / ~117.
  - **Guard**: GSC builtin `zx_vars_free()` (DLL scan of the values). `zx_zombies_alive_max()` holds the alive count while fewer than `zx_vars_reserve` (6000) are free, so the fatal "exceeded maximum number of script variables" can't happen from spawning. Tested with limit 256: stops at ~106, free values dip to ~4 500.
- **Renderer**: ~100 zombies in view overflowed the skinned vertex cache ("R_MAX_SKINNED_CACHE_VERTICES((1024 * 192)) exceeded - not drawing surface": smeared / missing models). Two buffers of 0x600000 per frame:
  - the CPU cache (reserved at 0x6F52A7, limit 0x71E40B)
  - the dynamic D3D vertex buffer it's copied to (created at 0x70EC77; FUN_0071DD20 warns at 75 % 0x71DD7C, limit 0x71DD95)
  - Both 0x1800000 now. `r_skinCache 0` only moves the problem to TEMP_SKIN_BUF_SIZE.
- Launcher: zombies alive up to 128; above 64 it passes `zx_maxactors` (rounded up to 16).
- Known, also with the last commit's DLL: a client that joined by IP fails when the host restarts (game over / map_restart sends the save): `G_LoadGame: entitynum out of range` on the client.

## Remaining work
1. Lobby: done by the launcher. Its host starts `zx_host <map>` and its clients `zx_connect <ip> <map>`; the in-game party stays at 4. Still to try on two real PCs (firewall prompts, VPN discovery).
2. AI per-player arrays: done, all safe (see above).
3. Per-client bitmasks / other net field widths (anything that packs client numbers in < 4 bits).
4. Actor limit: done (see above). Open: a joined client's G_LoadGame on a host restart; per-actor data on custom maps with their own scripts; a look at the script variable use per zombie.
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
