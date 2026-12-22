// ZombiesX: helpers shared by ZX_Reloc.cpp (players) and ZX_Actors.cpp (actors).
#pragma once

namespace zx
{
	extern int maxPlayers;
	extern int maxActors;                  // actor capacity (level.actors), 32 in the stock exe
	const int OLD_MAX = 4;
	const int OLD_ACTORS = 32;
	const int ACTOR_SLOTS = 256;           // per-actor tables (game and cgame), the network limit
	const DWORD ACTOR_SIZE = 0x31B8;
	const DWORD OLD_ACTORS_BASE = 0x46E7DF8;

	extern DWORD newBase[];                // relocated array base per RelocTarget
	extern DWORD anchorDelta[];            // T3: distance from the old to the new array

	void Log(const char* fmt, ...);
	bool Skipped(const char* name);
	DWORD Alloc(DWORD size);
	bool Expect(DWORD addr, const char* bytes, int len);
	void PatchImm8(DWORD addr, int value);
	void PatchImm32(DWORD addr, DWORD value);
	void WriteJmp(DWORD from, DWORD to);
	void WriteCall(DWORD from, DWORD to);
	DWORD NewCount(int t);
	const unsigned int* T3Instances(int t);

	// ZX_Actors.cpp
	int ReadActorCapacity();
	bool VerifyActorSites();
	DWORD AllocateActors();                // new level.actors, returns its base
	void AllocateActorSentientInfo(int t); // anchored per-sentient table of every actor
	void PatchActors();
	bool WidenCmp(DWORD addr, int value);  // `cmp r32, imm8; jcc` -> stub with a 32-bit compare
	void ClearAnchoredIn(DWORD lo, DWORD size);
	DWORD ActorRing();                     // server actor-state ring (all clients), 0 if not moved
	DWORD ActorRingSize();                 // entries per client
}
