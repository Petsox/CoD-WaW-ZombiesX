// ZombiesX: raises the engine's actor limit (32 AI: zombies, dogs) to a capacity chosen at startup
// (d3d9.ini [ZombiesX] MaxActors / "zx_maxactors" on the command line; default 64, max 256).
//
// * level.actors (a pointer to a static array of 32) points to a new array with `maxActors` actors
// * loops over the actors (by count 0x20 or byte offset 0x63700) run to the capacity
// * per-actor tables are relocated by ZX_RelocTable.h (growth "actors": 256 slots, the network
//   limit, so a client can join hosts of any capacity); the sentient pool grows by the extra actors
// * network: actor index 5 -> 8 bits, entityState actorNum 5 -> 9 bits, the server's and the
//   client's actor-state rings grow (16 snapshots of the largest actor count)
//
// Notes in RESEARCH.md ("More than 32 actors").

#include "StdInc.h"
#include "ZX_RelocTable.h"
#include "ZX_Internal.h"
#include "IniReader.h"

namespace zx
{
	int maxActors = OLD_ACTORS;
	DWORD actorsBase;

	// server: actor states of the last snapshots, per client (stock: 512 = 16 x 32 per client)
	DWORD actorRing;
	int actorRingSize = 0x200;
	// client: parsed actor states (stock: cl.parseActors[512] inside clientActive)
	const int CLIENT_RING = 4096;  // >= 256 actors x 13 delta frames, a power of 2 (mask)
	DWORD clientRing;

	const DWORD SKIN_CACHE_BYTES = 0x1800000; // 786432 skinned vertices per frame (stock 0x600000)
	const DWORD CL = 0x3058528;    // clientActive (the one local client)
	const DWORD CG = 0x34732B8;

	int ReadActorCapacity()
	{
		int n = 64;

		CIniReader ini;
		n = ini.ReadInteger("ZombiesX", "MaxActors", n);

		const char* cmd = GetCommandLineA();
		if (const char* p = strstr(cmd, "zx_maxactors"))
		{
			p += strlen("zx_maxactors");
			while (*p == ' ' || *p == '"')
				p++;
			if (*p >= '0' && *p <= '9')
				n = atoi(p);
		}

		// every actor keeps 0x28 bytes per sentient (players + actors) in an anchored table that
		// has to fit in the actor's size (0x31B8 / 0x28 = 318 sentients)
		int limit = ACTOR_SLOTS;
		// sentients = 36 + (players - 4) + (actors - 32) = players + actors
		int sentientRoom = (int)(ACTOR_SIZE / 0x28) - maxPlayers;
		if (limit > sentientRoom)
			limit = sentientRoom;
		if (n > limit)
			n = limit;
		n &= ~15;                      // multiple of 16 (an actor loop is unrolled by 4)
		if (n < OLD_ACTORS)
			n = OLD_ACTORS;
		return n;
	}

	// ---------------------------------------------------------------------------------------------
	// executable stubs

	BYTE* stubMem;
	size_t stubUsed;

	BYTE* StubAlloc(size_t n)
	{
		if (!stubMem)
		{
			stubMem = (BYTE*)VirtualAlloc(nullptr, 0x1000, MEM_COMMIT | MEM_RESERVE, PAGE_EXECUTE_READWRITE);
			if (!stubMem)
			{
				Log("stub memory allocation failed\n");
				ExitProcess(1);
			}
		}
		if (stubUsed + n > 0x1000)
		{
			Log("stub memory full\n");
			ExitProcess(1);
		}
		BYTE* p = stubMem + stubUsed;
		stubUsed += (n + 15) & ~15;
		return p;
	}

	// `cmp r32, imm8` (83 F8+r ib) followed by a short or near jcc. imm8 compares are signed and
	// stop at 127, so the pair is replaced by a jump to `cmp r32, imm32; jcc target; jmp next`.
	bool WidenCmp(DWORD addr, int value)
	{
		BYTE* p = (BYTE*)addr;
		if (p[0] != 0x83 || (p[1] & 0xF8) != 0xF8)
		{
			Log("WidenCmp %08X: not cmp r32, imm8\n", addr);
			return false;
		}
		if (value <= 127)
		{
			p[2] = (BYTE)value;
			return true;
		}
		BYTE reg = p[1] & 7;
		// an instruction that leaves the flags alone may sit between: mov [esp + disp8], eax
		int keep = (p[3] == 0x89 && p[4] == 0x44 && p[5] == 0x24) ? 4 : 0;
		const BYTE* j = p + 3 + keep;
		BYTE cc;
		DWORD target, next;
		if ((j[0] & 0xF0) == 0x70)
		{
			cc = j[0] & 0x0F;
			next = (DWORD)j + 2;
			target = next + (signed char)j[1];
		}
		else if (j[0] == 0x0F && (j[1] & 0xF0) == 0x80)
		{
			cc = j[1] & 0x0F;
			next = (DWORD)j + 6;
			target = next + *(int*)(j + 2);
		}
		else
		{
			Log("WidenCmp %08X: no jcc after the cmp\n", addr);
			return false;
		}

		BYTE* s = StubAlloc(17 + keep);
		s[0] = 0x81;
		s[1] = 0xF8 | reg;                        // cmp r32, imm32
		*(int*)(s + 2) = value;
		memcpy(s + 6, p + 3, keep);
		BYTE* t = s + 6 + keep;
		t[0] = 0x0F;
		t[1] = 0x80 | cc;                         // jcc rel32
		*(DWORD*)(t + 2) = target - (DWORD)(t + 6);
		t[6] = 0xE9;                              // jmp next
		*(DWORD*)(t + 7) = next - (DWORD)(t + 11);

		WriteJmp(addr, (DWORD)s);
		memset(p + 5, 0x90, next - addr - 5);
		return true;
	}

	// ---------------------------------------------------------------------------------------------
	// level.actors

	// the actor's member object at +0xD94 has a constructor (the static array is constructed by
	// the CRT, 0x7E8A50)
	__declspec(naked) void ConstructActorMember(DWORD member)
	{
		__asm
		{
			mov eax, [esp + 4]
			mov ecx, 0x4D7970
			call ecx
			ret
		}
	}

	DWORD AllocateActors()
	{
		if (actorsBase)
			return actorsBase;
		actorsBase = Alloc(maxActors * ACTOR_SIZE);
		for (int i = 0; i < maxActors; i++)
			ConstructActorMember(actorsBase + i * ACTOR_SIZE + 0xD94);
		Log("actors: %d at %08X\n", maxActors, actorsBase);
		return actorsBase;
	}

	// actor.sentientInfo[sentients] (+0x1A88, 0x28 each) and the shorts at +0x3170 (2 each) are
	// moved to the same place in a block laid out like the actor array, so every actor's table is at
	// a fixed distance from the actor
	bool IsPerActorTable(int t)
	{
		return t == RT_actor_sentientInfo || t == RT_actor_sentientShorts;
	}

	void AllocateActorSentientInfo(int t)
	{
		const RelocTargetDef& def = relocTargets[t];
		DWORD bytes = def.stride * NewCount(t);
		if (bytes > ACTOR_SIZE)
		{
			Log("actor sentient table (%u bytes) does not fit\n", bytes);
			ExitProcess(1);
		}
		DWORD block = Alloc(maxActors * ACTOR_SIZE);
		DWORD first = AllocateActors() + def.arrayOff;
		anchorDelta[t] = block - first;
		newBase[t] = block;
		Log("anchored %-18s %d actors: %08X (%u slots)\n", def.name, maxActors, block, NewCount(t));
	}

	// cg is cleared with memset on cgame init / shutdown; the arrays moved out of it too
	void ClearAnchoredIn(DWORD lo, DWORD size)
	{
		for (int t = 0; t < RT_COUNT; t++)
		{
			const RelocTargetDef& def = relocTargets[t];
			if (def.type != T3_ANCHORED || IsPerActorTable(t) || !anchorDelta[t])
				continue;
			const unsigned int* inst = T3Instances(t);
			for (unsigned int k = 0; k < def.size; k++)
				if (inst[k] >= lo && inst[k] < lo + size)
					memset((void*)(inst[k] + anchorDelta[t]), 0, def.stride * NewCount(t));
		}
	}

	// G_InitGame: memset(sentient handle list heads, 0, 36 * 2)
	void* __cdecl SentientHeadsMemset(void* dst, int value, size_t size)
	{
		memset((void*)newBase[RT_g_sentientHandleHeads], value,
			relocTargets[RT_g_sentientHandleHeads].stride * NewCount(RT_g_sentientHandleHeads));
		return dst;
	}

	void* __cdecl CgMemset(void* dst, int value, size_t size)
	{
		memset(dst, value, size);
		ClearAnchoredIn((DWORD)dst, size);
		return dst;
	}

	DWORD ActorRing()
	{
		return actorRing;
	}

	DWORD ActorRingSize()
	{
		return actorRingSize;
	}

	// ---------------------------------------------------------------------------------------------

	const DWORD actorLoopEnds[] = { 0x4B4E1F, 0x4B52E2, 0x4B92A2, 0x54ECEA, 0x5660BD, 0x63916A }; // cmp reg, 0x63700
	const DWORD actorCountCmps[] = { 0x4B4CC2, 0x4B5882, 0x4B58BF, 0x4B58F2, 0x4BD511 };     // cmp reg, 0x20
	const DWORD clientRingMasks[] = { 0x64BAF9, 0x64BBD3, 0x64BC2F, 0x64BC66, 0x64BD02, 0x64BD35, 0x64BDB0, 0x64BE05 };
	const DWORD clientRingDisps[] = { 0x64BB05, 0x64BB0C, 0x64BBE6, 0x64BC3B, 0x64BC42, 0x64BC74, 0x64BD0E,
									  0x64BD15, 0x64BD4B, 0x64BDC3, 0x64BE11, 0x64BE1C };
	const DWORD netfieldActorNum = 0x833830;  // { name, offset 0x54, bits 5 } lerp.u.actor.index.actorNum

	bool VerifyActorSites()
	{
		bool ok = true;
		ok &= Expect(0x5024E7, "\xC7\x05\xA4\x5D\x8F\x01\xF8\x7D\x6E\x04", 10);
		for (DWORD a : actorLoopEnds)
			ok &= *(DWORD*)(a + (*(BYTE*)a == 0x3D ? 1 : 2)) == 0x63700 || Expect(a, "\xFF", 1);
		for (DWORD a : actorCountCmps)
			ok &= *(BYTE*)a == 0x83 && *(BYTE*)(a + 2) == 0x20 || Expect(a, "\xFF", 1);
		ok &= Expect(0x4B4E4C, "\xC7\x41\x54\x20\x00\x00\x00", 7);
		ok &= Expect(0x4E0453, "\x8D\x51\x08", 3);
		ok &= Expect(0x52F010, "\x83\xFE\x20\x7E\x1D", 5);
		ok &= Expect(0x4E1ECD, "\x8B\x13\x8B\x9F\xCC\x00\x00\x00\x8B\x12\x89\x54\x9F\x3C\x83\x87\xCC\x00\x00\x00\x01", 21);
		ok &= Expect(0x5019C2, "\x81\xFE\x80\x00\x00\x00", 6);
		ok &= Expect(0x501AC9, "\x81\xFE\x80\x00\x00\x00", 6);
		ok &= Expect(0x631A00, "\xC7\x05\x58\xA5\x6A\x02\x00\x02\x00\x00", 10);
		ok &= Expect(0x631C0E, "\xC7\x05\x58\xA5\x6A\x02\x00\x02\x00\x00", 10);
		ok &= Expect(0x6390EC, "\xC1\xE7\x09", 3);
		ok &= Expect(0x639105, "\x8D\x04\xC5", 3);
		ok &= Expect(0x637CFD, "\xC7\x04\x10\x00\x02\x00\x00", 7);
		ok &= Expect(0x67ADC1, "\x6A\x05", 2);
		ok &= Expect(0x67ADF0, "\x6A\x05", 2);
		ok &= Expect(0x64BB77, "\x6A\x05", 2);
		ok &= Expect(0x64C6F4, "\xC7\x05\x68\x9A\x2A\x03\x68\xAA\x29\x03", 10);
		ok &= Expect(0x64C6FE, "\xC7\x05\x6C\x9A\x2A\x03\x00\x02\x00\x00", 10);
		ok &= Expect(0x63A6AA, "\x83\xF9\x20\x7E\x05\xB9\x20\x00\x00\x00", 10);
		ok &= Expect(0x66459B, "\xE8\xA0\xB9\x14\x00", 5);
		ok &= Expect(0x6F52A7, "\x68\x00\x00\x60\x00", 5);
		ok &= Expect(0x71E40B, "\x81\xFA\x00\x00\x60\x00", 6);
		ok &= Expect(0x70EC77, "\xBD\x00\x00\x60\x00", 5);
		ok &= Expect(0x71DD7C, "\x81\xFF\x00\x00\x48\x00", 6);
		ok &= Expect(0x71DD95, "\x81\xFF\x00\x00\x60\x00", 6);
		ok &= Expect(0x50206B, "\x6A\x48\x53\x68\x00\x42\x73\x01\xE8", 9);
		ok &= Expect(0x6653FA, "\xE8\x41\xAB\x14\x00", 5);
		for (DWORD a : clientRingMasks)
			ok &= Expect(a, "\x25\xFF\x01\x00\x00", 5);
		for (DWORD a : clientRingDisps)
			ok &= *(DWORD*)(a + 3) == 0x242540 || Expect(a, "\xFF", 1);
		ok &= *(DWORD*)(netfieldActorNum + 4) == 0x54 && *(int*)(netfieldActorNum + 8) == 5 || Expect(netfieldActorNum, "\xFF", 1);
		return ok;
	}

	// CL_GetSnapshot: the actors copied into the cgame snapshot are clamped to 32
	const DWORD getSnapshotClampDone = 0x63A6B4;
	__declspec(naked) void GetSnapshotClamp_stub()
	{
		__asm
		{
			cmp ecx, ACTOR_SLOTS
			jle done
			mov ecx, ACTOR_SLOTS
		done:
			jmp getSnapshotClampDone
		}
	}

	// FUN_004E1B60 (actor movement) collects the entity numbers of nearby sentients into a list of
	// 36 (players + AI in the stock game: [edi + 0x3C], count at +0xCC) without a bounds check. A
	// 37th entry overwrote the count and the next ones went far up the stack (crash with more than
	// ~36 actors close together). Entries past 36 are dropped.
	const DWORD nearbyListCont = 0x4E1EE2;
	__declspec(naked) void NearbyListAppend_stub()
	{
		__asm
		{
			mov edx, [ebx]
			mov ebx, [edi + 0xCC]
			mov edx, [edx]
			cmp ebx, 36
			jae full
			mov [edi + ebx * 4 + 0x3C], edx
			add dword ptr [edi + 0xCC], 1
		full:
			jmp nearbyListCont
		}
	}

	int Log2(int v)
	{
		int n = 0;
		while ((1 << n) < v)
			n++;
		return n;
	}

	void PatchActors()
	{
		// server: level.actors
		PatchImm32(0x5024E7 + 6, AllocateActors());
		for (DWORD a : actorLoopEnds)
			PatchImm32(a + (*(BYTE*)a == 0x3D ? 1 : 2), maxActors * ACTOR_SIZE);
		for (DWORD a : actorCountCmps)
			WidenCmp(a, maxActors);
		// SpawnActor counts the actors against SetAILimit in a loop unrolled by 4: 8 rounds
		PatchImm8(0x4E0453 + 2, maxActors / 4);
		// nearby sentient list of 36 entries
		WriteJmp(0x4E1ECD, (DWORD)NearbyListAppend_stub);
		memset((void*)(0x4E1ECD + 5), 0xCC, 0x4E1EE2 - 0x4E1ECD - 5);
		// SetAILimit( n ) accepts 0..32
		WidenCmp(0x52F010, maxActors);
		// Actor_Free: entityState actorNum = 32 ("none") -> past every actor
		PatchImm32(0x4B4E4C + 3, ACTOR_SLOTS);
		// per-actor anim trees, allocated in G_InitGame / freed on shutdown (loops to 32 * 4)
		PatchImm32(0x5019C2 + 2, ACTOR_SLOTS * 4);
		PatchImm32(0x501AC9 + 2, ACTOR_SLOTS * 4);

		// network: actor index in the snapshot 5 -> 8 bits (server writes, client reads), and the
		// entity's actorNum field 5 -> 9 bits (256 = none). Fixed widths, so host and clients agree
		// whatever their capacity.
		PatchImm8(0x67ADC1 + 1, 8);
		PatchImm8(0x67ADF0 + 1, 8);
		PatchImm8(0x64BB77 + 1, 8);
		*(int*)(netfieldActorNum + 8) = 9;

		// server ring: 16 snapshots of `maxActors`, a power of 2 per client (slot = client << n)
		int perClient = 16 << Log2(maxActors);
		if (perClient < 0x200)
			perClient = 0x200;
		actorRingSize = perClient;
		actorRing = Alloc(maxPlayers * perClient * 0x78);
		PatchImm32(0x631A00 + 6, perClient);      // svs.numSnapshotActors
		PatchImm32(0x631C0E + 6, perClient);
		PatchImm8(0x6390EC + 2, Log2(perClient));  // shl edi, 9
		PatchImm32(0x639105 + 3, actorRing);       // lea eax, [eax*8 + svs.snapshotActors]
		PatchImm32(0x637CFD + 3, perClient);       // ring size sent to the local client
		// the svsHeader pointers of clients 0..3 (the hook in ZX_Reloc.cpp sets the others)
		const DWORD hdrSites[] = { 0x639A0B, 0x639A29, 0x639A47, 0x639A65 };
		for (int i = 0; i < 4; i++)
			PatchImm32(hdrSites[i] + 6, actorRing + i * perClient * 0x78);
		Log("actor ring: %d per client at %08X\n", perClient, actorRing);

		// client ring
		clientRing = Alloc(CLIENT_RING * 0x78);
		for (DWORD a : clientRingMasks)
			PatchImm32(a + 1, CLIENT_RING - 1);
		for (DWORD a : clientRingDisps)
			PatchImm32(a + 3, clientRing - CL);
		PatchImm32(0x64C6F4 + 6, clientRing);
		PatchImm32(0x64C6FE + 6, CLIENT_RING);

		// CL_GetSnapshot: clamp to the slots of the cgame snapshot (relocated, 256)
		WriteJmp(0x63A6AA, (DWORD)GetSnapshotClamp_stub);
		memset((void*)(0x63A6AA + 5), 0x90, 5);

		WriteCall(0x502073, (DWORD)SentientHeadsMemset);

		// renderer: skinned vertices of animated models go to a per-frame cache of 6 MB (196608
		// vertices, reserved by 0x6F52A0, committed as it fills). ~100 zombies in view overflowed it
		// ("R_MAX_SKINNED_CACHE_VERTICES exceeded - not drawing surface": broken / missing models).
		PatchImm32(0x6F52A7 + 1, SKIN_CACHE_BYTES);
		PatchImm32(0x71E40B + 2, SKIN_CACHE_BYTES);
		// ... and the skinned vertices are copied into a dynamic D3D vertex buffer per frame of the
		// same size (created at 0x70EC72, allocated from in FUN_0071DD20: warning at 75 %, nothing
		// drawn past it)
		PatchImm32(0x70EC77 + 1, SKIN_CACHE_BYTES);
		PatchImm32(0x71DD7C + 2, SKIN_CACHE_BYTES / 4 * 3);
		PatchImm32(0x71DD95 + 2, SKIN_CACHE_BYTES);

		// cg memset on cgame init / shutdown
		WriteCall(0x66459B, (DWORD)CgMemset);
		WriteCall(0x6653FA, (DWORD)CgMemset);

		Log("ZombiesX actor patch applied: %d actors\n", maxActors);
	}
}

int ZX_MaxActors()
{
	return zx::maxActors;
}
