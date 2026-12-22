// ZombiesX: raise the co-op/zombies player limit of CoDWaW.exe (1.7, LanFixed/Steam layout).
//
// Addresses and struct offsets come from our Ghidra analysis (see RESEARCH.md in the repo root).

#include "StdInc.h"
#include <safetyhook.hpp>

bool ZX_ApplyPlayerLimit();
int ZX_MaxPlayers();
int ZX_MaxActors();
void ZX_InstallHud();
void ZX_PatchScripts();
DWORD ZX_SvsClients();
DWORD ZX_ClientInfoBase(int instance);
void ZX_EnableDirectNet();

namespace zx
{
	// --- engine addresses -------------------------------------------------------------------
	const DWORD SV_DirectConnect_a = 0x62E3A0;      // void __cdecl (netadr_t from), userinfo = SV_Cmd_Argv(1)
	const DWORD SV_SendClientGameState_a = 0x62F500; // void __cdecl (client_t*)
	const DWORD SV_ClientEnterWorld_a = 0x62FC30;    // eax = client_t*, push usercmd_t*

	const DWORD svs_time_a = 0x2547084;
	const int CLIENT_SIZE = 0x58D30;

	// client_t field offsets
	const int CL_STATE = 0x0;          // 0 free, 1 zombie, 2 connected, 3 clientloading, 4 active
	const int CL_ADR_TYPE = 0x24;      // netchan.remoteAddress.type
	const int CL_ADR_PORT = 0x2C;      // netchan.remoteAddress.port
	const int CL_NAME = 0x4552 * 4;    // char name[]
	const int CL_GENTITY = 0x4551 * 4; // gentity_t*
	const int CL_TESTCLIENT = 0x52BFC; // bIsTestClient: SV_SendClientGameState fills in stats instead of waiting for them

	enum { NA_BOT = 0 };

	struct netadr_t
	{
		int type;
		unsigned char ip[4];
		unsigned short port;
		unsigned char netnum[4];
		unsigned char nodenum[6];
		unsigned int routerHandle;
	};
	static_assert(sizeof(netadr_t) == 0x18, "netadr_t size");

	// Server command argument stack (the server's equivalent of cmd_args).
	struct SvCmdArgs
	{
		int nesting;
		int localClientNum[8];
		int controllerIndex[8];
		int argc[8];
		const char** argv[8];
	};
	SvCmdArgs* sv_cmd_args = (SvCmdArgs*)0x1F52938;

	int MaxClients()
	{
		dvar_t* d = Dvars::Functions::Dvar_FindVar("sv_maxclients");
		return d ? d->current.integer : 4;
	}

	BYTE* ClientAt(int i)
	{
		return (BYTE*)(ZX_SvsClients() + i * CLIENT_SIZE);
	}

	void SV_DirectConnect(netadr_t from)
	{
		((void(__cdecl*)(netadr_t))SV_DirectConnect_a)(from);
	}

	void SV_SendClientGameState(BYTE* cl)
	{
		((void(__cdecl*)(BYTE*))SV_SendClientGameState_a)(cl);
	}

	void SV_ClientEnterWorld(BYTE* client, void* cmd)
	{
		DWORD fn = SV_ClientEnterWorld_a;
		__asm
		{
			push cmd
			mov eax, client
			call fn
			add esp, 4
		}
	}

	// Connects one test client the way CoD4's SV_AddTestClient does: fake NA_BOT address,
	// direct connect, then push it straight through gamestate -> active.
	bool AddTestClient()
	{
		static int botport = 1;

		// The host's own loopback connection always needs slot 0; a bot added earlier would take it.
		if (*(int*)(ClientAt(0) + CL_STATE) != 4)
		{
			Com_Printf(0, "zx: host is not in game yet, not adding a test client\n");
			return false;
		}

		// Bots are not party members, so the server only gives them a slot when joining in
		// progress is allowed.
		if (dvar_t* jip = Dvars::Functions::Dvar_FindVar("party_joinInProgressAllowed"))
			jip->current.enabled = true;

		int port = botport++;
		char userinfo[512];
		_snprintf_s(userinfo, _TRUNCATE,
			"\\name\\bot%d\\protocol\\62\\challenge\\0\\qport\\%d\\cl_punkbuster\\0\\rate\\25000\\snaps\\20",
			port, port);

		const char* argv[2] = { "connect", userinfo };
		int n = ++sv_cmd_args->nesting;
		sv_cmd_args->argc[n] = 2;
		sv_cmd_args->argv[n] = argv;

		netadr_t adr = {};
		adr.type = NA_BOT;
		adr.port = (unsigned short)port;
		SV_DirectConnect(adr);

		sv_cmd_args->argc[n] = 0;
		sv_cmd_args->nesting--;

		for (int i = 0; i < MaxClients(); i++)
		{
			BYTE* cl = ClientAt(i);
			if (*(int*)(cl + CL_STATE) == 2 && *(int*)(cl + CL_ADR_TYPE) == NA_BOT
				&& *(unsigned short*)(cl + CL_ADR_PORT) == port)
			{
				*(int*)(cl + CL_TESTCLIENT) = 1;
				SV_SendClientGameState(cl);
				BYTE ucmd[0x38] = {};
				*(int*)ucmd = *(int*)svs_time_a; // usercmd_t.serverTime
				SV_ClientEnterWorld(cl, ucmd);
				Com_Printf(0, "zx: test client 'bot%d' entered as client %d\n", port, i);
				return true;
			}
		}

		Com_Printf(0, "zx: test client 'bot%d' was rejected (sv_maxclients %d)\n", port, MaxClients());
		return false;
	}

	// Test clients are added one per server frame: the zombiemode scripts pick up new players with a
	// `level waittill("connecting", player)` loop, which misses players connecting in the same frame.
	int pendingBots;

	void AddTestClient_f()
	{
		pendingBots += Cmd_Argc() >= 2 ? atoi(Cmd_Argv(1)) : 1;
	}

	// zx_lookat <client>: moves the host's view in front of that client's entity, facing it (testing aid)
	void LookAt_f()
	{
		int n = Cmd_Argc() >= 2 ? atoi(Cmd_Argv(1)) : 1;
		const BYTE* ent = (const BYTE*)(0x176C6F0 + n * 0x378);
		const float* origin = (const float*)(ent + 0x160); // r.currentOrigin
		float x = origin[0] + 150.0f, y = origin[1], z = origin[2] + 10.0f;
		Com_Printf(0, "zx: client %d at %.0f %.0f %.0f\n", n, origin[0], origin[1], origin[2]);
		Cbuf_AddText(va("setviewpos %.0f %.0f %.0f 180\n", x, y, z), 0);
	}

	// The SP exe has no "connect" command: clients reach a co-op server only through the party
	// ("Go" message -> 0x6485F0, which sets clc.serverAddress and the connecting state).
	// zx_connect <ip[:port]> <map> calls that function directly with the host's address. The client
	// loads the map's fastfiles itself before it connects (the party sends the map name with "Go").
	const DWORD CL_ConnectToHost_a = 0x6485F0; // (localClientNum, hostInfo*, const char* map, netadr_t)

	void Connect_f()
	{
		if (Cmd_Argc() < 3)
		{
			Com_Printf(0, "usage: zx_connect <ip[:port]> <map>\n");
			return;
		}
		unsigned a, b, c, d, port = 28960;
		if (sscanf_s(Cmd_Argv(1), "%u.%u.%u.%u:%u", &a, &b, &c, &d, &port) < 4 || a > 255 || b > 255 || c > 255
			|| d > 255 || port == 0 || port > 65535)
		{
			Com_Printf(0, "zx_connect: bad address '%s'\n", Cmd_Argv(1));
			return;
		}
		netadr_t adr = {};
		adr.type = 4; // NA_IP
		adr.ip[0] = (unsigned char)a;
		adr.ip[1] = (unsigned char)b;
		adr.ip[2] = (unsigned char)c;
		adr.ip[3] = (unsigned char)d;
		adr.port = (unsigned short)(((port & 0xFF) << 8) | (port >> 8)); // network byte order

		// host info (XNADDR etc.) as the party would provide it; zeroed = "not this machine"
		static BYTE hostInfo[0x80];
		memset(hostInfo, 0, sizeof(hostInfo));
		memcpy(hostInfo + 8, adr.ip, 4);

		static char map[64];
		strncpy_s(map, Cmd_Argv(2), _TRUNCATE);
		Com_Printf(0, "zx: connecting to %u.%u.%u.%u:%u, map %s\n", a, b, c, d, port, map);
		ZX_EnableDirectNet();
		Cbuf_AddText("set systemlink 1\n", 0);
		((void(__cdecl*)(int, void*, const char*, netadr_t))CL_ConnectToHost_a)(0, hostInfo, map, adr);
	}

	// zx_host <map>: starts a co-op server that zx_connect clients can join: plain UDP, and
	// systemlink 1 (SV_DirectConnect then skips the Demonware auth ticket of non-LAN addresses,
	// "Not a lan address!" -> "Decryption of auth ticket failed").
	void Host_f()
	{
		if (Cmd_Argc() < 2)
		{
			Com_Printf(0, "usage: zx_host <map>\n");
			return;
		}
		ZX_EnableDirectNet();
		Cbuf_AddText(va("exec default_systemlink.cfg; set systemlink 1; set party_joinInProgressAllowed 1; devmap %s\n",
			Cmd_Argv(1)), 0);
	}

	void Status_f()
	{
		const char* names[] = { "sv_maxclients", "sv_privateClients", "party_maxplayers",
			"party_joinInProgressAllowed", "systemlink", "onlinegame", "zombiemode" };
		for (const char* name : names)
		{
			dvar_t* d = Dvars::Functions::Dvar_FindVar(name);
			if (!d)
				Com_Printf(0, "zx:   %s <missing>\n", name);
			else if (d->type == DVAR_TYPE_BOOL)
				Com_Printf(0, "zx:   %s %d\n", name, d->current.enabled ? 1 : 0);
			else
				Com_Printf(0, "zx:   %s %d (dvar at %p)\n", name, d->current.integer, (void*)d);
		}
		for (int i = 0; i < MaxClients(); i++)
		{
			BYTE* cl = ClientAt(i);
			Com_Printf(0, "zx:   client %d state %d type %d name '%s'\n", i,
				*(int*)(cl + CL_STATE), *(int*)(cl + CL_ADR_TYPE), (const char*)(cl + CL_NAME));
			for (int k = 0; k < 2; k++)
			{
				const BYTE* ci = (const BYTE*)(ZX_ClientInfoBase(k) + i * 0x594);
				Com_Printf(0, "zx:     %s clientInfo: valid %d name '%.32s' model '%.40s' attach0 '%.40s'\n",
					k ? "cg" : "game", *(int*)ci, (const char*)(ci + 0xC), (const char*)(ci + 0x58),
					(const char*)(ci + 0x98));
			}
			const BYTE* ent = (const BYTE*)(0x176C6F0 + i * 0x378);
			const float* o = (const float*)(ent + 0x160);
			Com_Printf(0, "zx:     entity origin %.0f %.0f %.0f\n", o[0], o[1], o[2]);
		}
	}
}

namespace zx
{
	// controller 0's "signed in locally" flag, set by the sign-in handler at 0x5FC130
	int* controller0_signedIn = (int*)0x229A0F0;

	// "zx_autostart" on the command line; read at DLL init, because the game later splits the
	// command line buffer in place
	bool autoStartRequested;

	// Runs the "zx_autostart" dvar (set on the command line) once, after the profile has signed
	// in. A command-line devmap that runs before sign-in makes the level-start autosave reload the
	// map, and the reconnect then fails with EXE_ERR_HOSTALREADYCONNECTED.
	// The profile can sign in before the command line's "+set"s have run, so the dvar is looked
	// for every frame until it shows up (or ~20 s after sign-in).
	void AutoStart_Frame()
	{
		static bool done = false;
		static int settleFrames = 0;
		if (done || !autoStartRequested || *controller0_signedIn != 1)
			return;

		if (++settleFrames < 30)
			return;

		dvar_t* d = Dvars::Functions::Dvar_FindVar("zx_autostart");
		if (!d || d->type != DVAR_TYPE_STRING || !d->current.string || !*d->current.string)
		{
			if (settleFrames > 2000)
				done = true;
			return;
		}

		done = true;
		Com_Printf(0, "zx: autostart: %s\n", d->current.string);
		// skip the "click to begin the mission" screen after the level has loaded
		Cbuf_AddText("set ui_autoContinue 1\n", 0);
		Cbuf_AddText(va("%s\n", d->current.string), 0);
	}

	// Test launches (zx_autostart on the command line) remove the "__CoDWaW" marker the game
	// leaves when it wasn't shut down cleanly (e.g. killed by a test script), so it doesn't stop
	// at the "safe mode?" question.
	void RemoveSafeModeMarker()
	{
		if (!autoStartRequested)
			return;
		char path[MAX_PATH];
		DWORD n = GetEnvironmentVariableA("LOCALAPPDATA", path, sizeof(path));
		if (!n || n >= sizeof(path))
			return;
		strcat_s(path, "\\Activision\\CoDWaW\\__CoDWaW");
		DeleteFileA(path);
	}
}

namespace zx
{
	// Adds "zx_autobots" test clients once the host has been active for a moment (testing aid).
	bool runAfterBots;

	void PendingBots_Frame()
	{
		if (pendingBots <= 0)
			return;
		if (AddTestClient())
			pendingBots--;
		else
			pendingBots = 0;

		// "zx_afterbots": console commands to run once the bots are in (testing aid)
		if (pendingBots == 0 && runAfterBots)
		{
			runAfterBots = false;
			dvar_t* after = Dvars::Functions::Dvar_FindVar("zx_afterbots");
			if (after && after->type == DVAR_TYPE_STRING && after->current.string && *after->current.string)
				Cbuf_AddText(va("%s\n", after->current.string), 0);
		}
	}

	void AutoBots_Frame()
	{
		static int activeFrames = 0;
		static bool done = false;
		PendingBots_Frame();
		if (done)
			return;

		if (*(int*)(ClientAt(0) + CL_STATE) != 4)
		{
			activeFrames = 0;
			return;
		}
		if (++activeFrames < 120)
			return;

		done = true;
		dvar_t* d = Dvars::Functions::Dvar_FindVar("zx_autobots");
		if (!d || !d->current.string)
			return;
		pendingBots += d->type == DVAR_TYPE_STRING ? atoi(d->current.string) : d->current.integer;
		runAfterBots = true;
	}
}

namespace zx
{
	// FUN_00636070 runs the test-client think loop once per server frame. Bots must be added from
	// inside the server frame so their script callbacks (connect -> "begin" -> spawn) run normally.
	SafetyHookInline SV_BotFrame_hook;

	void __cdecl SV_BotFrame()
	{
		AutoBots_Frame();
		SV_BotFrame_hook.unsafe_ccall();
	}
}

namespace zx
{
	// Diagnostic + guard for bullet fire (0x4E6810, esi = weapon parms, [esp+4] = shooting entity):
	// weaponParms.weapDef (+0x3C) must be bg_weaponDefs[ent->s.weapon]. A corrupted value has been
	// seen with > 4 players; log who fired and repair it so the shot doesn't crash.
	SafetyHookMid BulletFire_check;
	int badWeapDefReports;

	int badEntReports;

	bool IsEntity(DWORD p)
	{
		const DWORD base = 0x176C6F0, size = 0x378, count = 1024;
		return p >= base && p < base + size * count && (p - base) % size == 0;
	}

	void CheckBulletFire(SafetyHookContext& ctx)
	{
		BYTE* wp = (BYTE*)ctx.esi;
		DWORD ret = *(DWORD*)ctx.esp;
		DWORD p1 = *(DWORD*)(ctx.esp + 4), p3 = *(DWORD*)(ctx.esp + 12), p4 = *(DWORD*)(ctx.esp + 16);
		if ((p3 && !IsEntity(p3)) || !IsEntity(p1))
		{
			if (badEntReports++ < 20)
				Com_Printf(0, "zx: bullet fire from %08X with bad entity args p1=%08X p3=%08X p4=%08X esi=%08X\n",
					ret, p1, p3, p4, ctx.esi);
		}
		BYTE* ent = (BYTE*)p1;
		if (!wp || !IsEntity(p1))
			return;
		int weapon = *(int*)(ent + 0xE0);
		DWORD expected = (weapon >= 0 && weapon < 0x180) ? ((DWORD*)0x8F6770)[weapon] : 0;
		DWORD actual = *(DWORD*)(wp + 0x3C);
		if (!expected || actual == expected)
			return;
		if (badWeapDefReports++ < 20)
		{
			DWORD* w = (DWORD*)wp;
			Com_Printf(0, "zx: bad weapDef %08X (want %08X) ent %d client %d weapon %d wp: %08X %08X %08X %08X %08X %08X %08X %08X %08X %08X %08X %08X %08X %08X %08X %08X\n",
				actual, expected, *(int*)ent, *(BYTE**)(ent + 0x180) ? *(int*)(*(BYTE**)(ent + 0x180) + 0xF8) : -1, weapon,
				w[0], w[1], w[2], w[3], w[4], w[5], w[6], w[7], w[8], w[9], w[10], w[11], w[12], w[13], w[14], w[15]);
		}
		*(DWORD*)(wp + 0x3C) = expected;
	}
}

void ZX_InstallDiagnostics()
{
	zx::BulletFire_check = safetyhook::create_mid(0x4E6810, zx::CheckBulletFire);
}

void ZX_Frame()
{
	zx::AutoStart_Frame();
}

void ZX_RegisterCommands()
{
	Cmd_AddCommand("zx_addtestclient", zx::AddTestClient_f);
	Cmd_AddCommand("zx_status", zx::Status_f);
	Cmd_AddCommand("zx_lookat", zx::LookAt_f);
	Cmd_AddCommand("zx_connect", zx::Connect_f);
	Cmd_AddCommand("zx_host", zx::Host_f);
	// the engine's actor capacity, for the scripts (zx_zombies_alive is limited to it)
	Dvar_RegisterInt(ZX_MaxActors(), "zx_actorcap", 32, 256, 0, "ZombiesX actor capacity");
	Com_Printf(0, "zx: ZombiesX loaded (build " __DATE__ " " __TIME__ ", capacity %d players, %d actors)\n",
		ZX_MaxPlayers(), ZX_MaxActors());
}

// "zx_direct" on the command line (host and clients started by the launcher): packets go out as
// plain UDP instead of through the Demonware socket router. The router only passes addresses
// that the party registered (XNADDR + session key); zx_connect has no party, so its packets were
// dropped ("still connecting to the remote address"). NET_SendPacket (0x6790E0) takes the
// router flag as its 2nd argument: "mov ebx, [esp+0xc]" -> "xor ebx, ebx".
// Also enabled by zx_host / zx_connect.
void ZX_EnableDirectNet()
{
	BYTE* p = (BYTE*)0x6790E1;
	if (p[0] == 0x31)
		return; // already on
	if (p[0] != 0x8B || p[1] != 0x5C || p[2] != 0x24 || p[3] != 0x0C)
		return;
	p[0] = 0x31; // xor ebx, ebx
	p[1] = 0xDB;
	p[2] = 0x90;
	p[3] = 0x90;
}

static void PatchDirectNet()
{
	if (strstr(GetCommandLineA(), "zx_direct"))
		ZX_EnableDirectNet();
}

// Started without the launcher (double-click on the exe): open "ZombiesX Launcher.exe" from the
// game folder instead, if it's there. The launcher starts the game again with zx_launched; test
// launches (zx_autostart) and "start normally" (zx_nolauncher) skip this.
static void OpenLauncher()
{
	const char* cmd = GetCommandLineA();
	if (strstr(cmd, "zx_launched") || strstr(cmd, "zx_autostart") || strstr(cmd, "zx_nolauncher"))
		return;
	char path[MAX_PATH];
	DWORD n = GetModuleFileNameA(nullptr, path, MAX_PATH);
	if (!n || n >= MAX_PATH)
		return;
	char* slash = strrchr(path, '\\');
	if (!slash)
		return;
	slash[1] = 0;
	std::string dir = path;
	std::string launcher = dir + "ZombiesX Launcher.exe";
	if (GetFileAttributesA(launcher.c_str()) == INVALID_FILE_ATTRIBUTES)
		return;
	std::string line = "\"" + launcher + "\"";
	STARTUPINFOA si = { sizeof(si) };
	PROCESS_INFORMATION pi = {};
	if (!CreateProcessA(launcher.c_str(), &line[0], nullptr, nullptr, FALSE, 0, nullptr, dir.c_str(), &si, &pi))
		return;
	CloseHandle(pi.hThread);
	CloseHandle(pi.hProcess);
	ExitProcess(0);
}

void PatchZX()
{
	OpenLauncher();
	PatchDirectNet();
	zx::autoStartRequested = strstr(GetCommandLineA(), "zx_autostart") != nullptr;
	zx::RemoveSafeModeMarker();
	ZX_ApplyPlayerLimit();
	ZX_PatchScripts();
	ZX_InstallDiagnostics();
	ZX_InstallHud();
	zx::SV_BotFrame_hook = safetyhook::create_inline(0x636070, zx::SV_BotFrame);
}
