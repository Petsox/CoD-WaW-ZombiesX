// ZombiesX: on-screen counters (zombies alive, zombies left this round), each player's own choice.
//
// The host's script (maps/_zombiemode_utility.gsc, zx_hud_counters) keeps the two numbers in
// invisible global hud elems marked by their sort value; hud elems reach every player in the
// snapshot. This client-side part draws them with a label in the player's language when the
// player turned them on in the launcher: "+set zx_hud <bits>" (1 alive, 2 left), "+set zx_hud_lang cs".

#include "StdInc.h"
#include <safetyhook.hpp>

namespace zx
{
	const float SORT_ALIVE = 7731.0f;
	const float SORT_LEFT = 7732.0f;

	const DWORD CG_SNAP = 0x34732DC;      // cg.snap
	const DWORD SNAP_HUDELEMS = 0xBE0;     // snapshot_t.ps (+0xC) .hudelems[31] (+0xBD4)
	const int HUDELEM_SIZE = 0xAC;
	const DWORD SCR_PLACE = 0x957360;      // the cgame's screen placement

	SafetyHookInline DrawUpperRight_hook;  // 0x4395D0: FPS / debug info, every frame in the 2D pass
	void* hudFont;

	void* FindFont(const char* name)
	{
		return ((void* (__cdecl*)(const char*))0x6E8D80)(name);
	}

	// 0x648490 (cgame text): scrPlace, text, maxChars, font, x, y, xScale, yScale, color, style;
	// eax / ecx = horizontal / vertical alignment (1 = left / top)
	void DrawText(const char* text, void* font, float x, float y, float scale, const float* color, int style)
	{
		__asm
		{
			push style
			push color
			push scale
			push scale
			push y
			push x
			push font
			push 0x7FFFFFFF
			push text
			push SCR_PLACE
			mov eax, 1
			mov ecx, 1
			mov edx, 0x648490
			call edx
			add esp, 0x28
		}
	}

	int DvarInt(const char* name, int def)
	{
		dvar_t* d = Dvars::Functions::Dvar_FindVar(name);
		if (!d)
			return def;
		if (d->type == DVAR_TYPE_STRING)
			return d->current.string ? atoi(d->current.string) : def;
		return d->current.integer;
	}

	bool Czech()
	{
		dvar_t* d = Dvars::Functions::Dvar_FindVar("zx_hud_lang");
		return d && d->type == DVAR_TYPE_STRING && d->current.string && !_stricmp(d->current.string, "cs");
	}

	void DrawCounters()
	{
		int flags = DvarInt("zx_hud", 0);
		if (!(flags & 3))
			return;
		BYTE* snap = *(BYTE**)CG_SNAP;
		if (!snap)
			return;

		int alive = -1, left = -1;
		for (int i = 0; i < 31; i++)
		{
			BYTE* e = snap + SNAP_HUDELEMS + i * HUDELEM_SIZE;
			if (*(int*)e == 0)
				continue;                                   // HE_TYPE_FREE
			float sort = *(float*)(e + 0x8C);
			int value = (int)*(float*)(e + 0x84);
			if (sort == SORT_ALIVE)
				alive = value;
			else if (sort == SORT_LEFT)
				left = value;
		}
		if (alive < 0 && left < 0)
			return;                                          // not a zombie map / older host

		if (!hudFont)
			hudFont = FindFont("fonts/normalfont");
		if (!hudFont)
			return;

		static const float color[4] = { 1.0f, 1.0f, 1.0f, 0.9f };
		const float scale = 0.45f, x = 12.0f, lineHeight = 18.0f;
		float y = 28.0f;
		bool cs = Czech();
		char text[96];
		// labels in the game's code page (cp1252): í \xED, ž \x9E, ý \xFD, á \xE1
		if ((flags & 1) && alive >= 0)
		{
			_snprintf_s(text, _TRUNCATE, cs ? "Zomb\xED" "ci na\x9E" "ivu: %d" : "Zombies alive: %d", alive);
			DrawText(text, hudFont, x, y, scale, color, 3);
			y += lineHeight;
		}
		if ((flags & 2) && left >= 0)
		{
			_snprintf_s(text, _TRUNCATE, cs ? "Zb\xFD" "v\xE1" " v kole: %d" : "Left this round: %d", left);
			DrawText(text, hudFont, x, y, scale, color, 3);
		}
	}

	void __cdecl DrawUpperRight()
	{
		DrawUpperRight_hook.unsafe_ccall();
		DrawCounters();
	}
}

void ZX_InstallHud()
{
	const BYTE expect[] = { 0x83, 0xEC, 0x08, 0xA1 };        // sub esp, 8; mov eax, [..] (FUN_004395D0)
	if (memcmp((void*)0x4395D0, expect, sizeof(expect)) != 0)
		return;
	zx::DrawUpperRight_hook = safetyhook::create_inline(0x4395D0, zx::DrawUpperRight);
}
