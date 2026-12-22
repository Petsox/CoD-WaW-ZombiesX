// ZombiesX: GSC/CSC source patching.
//
// WaW compiles scripts from source text (rawfile assets) when a map loads. Scr_ReadFile_FastFile
// (0x68AE30) looks the rawfile up and hands rawfile->buffer to the compiler. Before that happens we
// merge in replacement functions from zombiesx\scripts\<script path> next to the exe:
//
//   zombiesx\scripts\maps\_callbackglobal.gsc   containing e.g.   Player_BreadCrumb_Reset(position, angles) { ... }
//
// Every function defined in the patch file replaces the same-named function of the loaded script
// (or is appended when the script has no such function). This applies to stock scripts and to the
// copies custom maps ship in their own fastfiles.
//
// The text "ZX_MAX_PLAYERS" in a patch file is replaced with the player capacity.

#include "StdInc.h"
#include <safetyhook.hpp>
#include <cctype>
#include <regex>

int ZX_MaxPlayers();

// PatchT4Script.cpp
void Scr_DeclareFunction(const char* name, scr_function_t func, bool developerOnly);
int __cdecl Scr_GetNumParam(scriptInstance_t inst);
const char* Scr_GetString(uint32_t index, scriptInstance_t instance);

namespace zx
{
	// GSC: zx_log( text ) prints to the console without developer_script (println needs it, and
	// developer_script 1 starts the stock debug scripts, which fail in this exe)
	void GScr_ZxLog(scr_entref_t)
	{
		if (Scr_GetNumParam(SCRIPTINSTANCE_SERVER) < 1)
			return;
		if (const char* text = Scr_GetString(0, SCRIPTINSTANCE_SERVER))
			Com_Printf(0, "%s\n", text);
	}

	// the exe's Scr_AddInt (eax = script instance)
	void AddIntServer(int value)
	{
		__asm
		{
			push value
			xor eax, eax
			mov ecx, 0x69A610
			call ecx
			add esp, 4
		}
	}

	// GSC: zx_vars_free() = free values in the server script VM. It has 65536 (16-bit ids, can't
	// grow); running out is a fatal "exceeded maximum number of script variables". A zombie takes
	// ~420-450, a player ~415. An entry is free when (flags at +8) & 0x60 == 0 (VM entries are 16
	// bytes, the values start at 0x3974700).
	int ScriptValuesFree()
	{
		const BYTE* values = (const BYTE*)0x3974700;
		int free = 0;
		for (int i = 1; i < 0x10000; i++)
			free += (*(const DWORD*)(values + i * 16 + 8) & 0x60) == 0;
		return free;
	}

	void GScr_ZxVarsFree(scr_entref_t)
	{
		AddIntServer(ScriptValuesFree());
	}

	struct RawFile
	{
		const char* name;
		int len;
		const char* buffer;
	};

	const int ASSET_TYPE_RAWFILE = 0x20;

	RawFile* DB_FindRawFile(const char* name)
	{
		return ((RawFile * (__cdecl*)(int, const char*, bool, int))0x48DA30)(ASSET_TYPE_RAWFILE, name, false, 0);
	}

	// ---------------------------------------------------------------------------------------------
	// tiny GSC scanner: finds top-level function definitions "name(params) { ... }"

	struct FuncSpan
	{
		std::string name;
		size_t start; // first character of the name
		size_t end;   // one past the closing brace
	};

	// Skips a string literal or comment starting at i; returns the new index (or i if none).
	size_t SkipNonCode(const std::string& s, size_t i)
	{
		if (s.compare(i, 2, "//") == 0)
		{
			size_t e = s.find('\n', i);
			return e == std::string::npos ? s.size() : e;
		}
		if (s.compare(i, 2, "/*") == 0)
		{
			size_t e = s.find("*/", i + 2);
			return e == std::string::npos ? s.size() : e + 2;
		}
		if (s.compare(i, 2, "/#") == 0) // developer block: treat as code, only the markers are special
			return i;
		if (s[i] == '"')
		{
			size_t j = i + 1;
			while (j < s.size() && s[j] != '"')
				j += s[j] == '\\' ? 2 : 1;
			return j + 1;
		}
		return i;
	}

	std::vector<FuncSpan> FindFunctions(const std::string& s)
	{
		std::vector<FuncSpan> out;
		int depth = 0;
		size_t i = 0;
		while (i < s.size())
		{
			size_t j = SkipNonCode(s, i);
			if (j != i)
			{
				i = j;
				continue;
			}
			char c = s[i];
			if (c == '{')
				depth++;
			else if (c == '}')
				depth--;
			else if (depth == 0 && (isalpha((unsigned char)c) || c == '_') && (i == 0 || !(isalnum((unsigned char)s[i - 1]) || s[i - 1] == '_')))
			{
				// identifier at top level: a function definition is  ident ( ... ) {
				size_t k = i;
				while (k < s.size() && (isalnum((unsigned char)s[k]) || s[k] == '_'))
					k++;
				std::string ident = s.substr(i, k - i);
				size_t p = k;
				while (p < s.size() && isspace((unsigned char)s[p]))
					p++;
				if (p < s.size() && s[p] == '(' && ident != "include" && ident != "using_animtree")
				{
					int paren = 0;
					size_t q = p;
					for (; q < s.size(); q++)
					{
						if (s[q] == '(')
							paren++;
						else if (s[q] == ')' && --paren == 0)
							break;
					}
					size_t b = q + 1;
					while (b < s.size())
					{
						size_t nb = SkipNonCode(s, b);
						if (nb != b)
						{
							b = nb;
							continue;
						}
						if (!isspace((unsigned char)s[b]))
							break;
						b++;
					}
					if (b < s.size() && s[b] == '{')
					{
						// matching close brace
						int d = 0;
						size_t e = b;
						while (e < s.size())
						{
							size_t ne = SkipNonCode(s, e);
							if (ne != e)
							{
								e = ne;
								continue;
							}
							if (s[e] == '{')
								d++;
							else if (s[e] == '}' && --d == 0)
								break;
							e++;
						}
						out.push_back({ ident, i, e + 1 });
						i = e + 1;
						continue;
					}
				}
				i = k;
				continue;
			}
			i++;
		}
		return out;
	}

	std::string Lower(std::string s)
	{
		for (char& c : s)
			c = (char)tolower((unsigned char)c);
		return s;
	}

	// Merges the functions of `patch` into `source`.
	std::string MergeFunctions(const std::string& source, const std::string& patch, const char* file, int& replaced, int& added)
	{
		std::vector<FuncSpan> orig = FindFunctions(source);
		std::vector<FuncSpan> repl = FindFunctions(patch);

		std::string out = source;
		// replace from the back so earlier offsets stay valid
		std::vector<std::pair<FuncSpan, std::string>> edits;
		for (const FuncSpan& r : repl)
		{
			std::string body = patch.substr(r.start, r.end - r.start);
			auto it = std::find_if(orig.begin(), orig.end(), [&](const FuncSpan& o) { return Lower(o.name) == Lower(r.name); });
			if (it != orig.end())
			{
				edits.push_back({ *it, body });
				replaced++;
			}
			else
			{
				out += "\n" + body + "\n";
				added++;
			}
		}
		std::sort(edits.begin(), edits.end(), [](auto& a, auto& b) { return a.first.start > b.first.start; });
		for (auto& e : edits)
			out.replace(e.first.start, e.first.end - e.first.start, e.second);
		return out;
	}

	// ---------------------------------------------------------------------------------------------

	std::string patchDir;
	std::map<std::string, std::string> patchedSource; // script name -> patched text (kept alive)
	std::vector<std::pair<std::regex, std::string>> substitutions;

	bool ReadFileText(const std::string& path, std::string& out)
	{
		std::ifstream f(path, std::ios::binary);
		if (!f)
			return false;
		out.assign(std::istreambuf_iterator<char>(f), std::istreambuf_iterator<char>());
		return true;
	}

	// When zombiesx\dump\ exists, every script the game loads is written there (original text).
	void DumpScript(const char* filename, const std::string& text)
	{
		std::string dir = patchDir + "..\\dump\\";
		if (GetFileAttributesA(dir.c_str()) == INVALID_FILE_ATTRIBUTES)
			return;
		std::string path = dir + filename;
		for (char& c : path)
			if (c == '/')
				c = '\\';
		for (size_t p = dir.size(); (p = path.find('\\', p)) != std::string::npos; p++)
			CreateDirectoryA(path.substr(0, p).c_str(), nullptr);
		std::ofstream(path, std::ios::binary) << text;
	}

	// Applies the substitutions and merges zombiesx\scripts\<filename>; false if nothing changed.
	bool PatchText(const char* filename, std::string& text)
	{
		std::string path = patchDir + filename;
		for (char& c : path)
			if (c == '/')
				c = '\\';
		DumpScript(filename, text);
		int substituted = 0;
		for (auto& sub : substitutions)
		{
			auto begin = std::sregex_iterator(text.begin(), text.end(), sub.first);
			int n = (int)std::distance(begin, std::sregex_iterator());
			if (n)
			{
				text = std::regex_replace(text, sub.first, sub.second);
				substituted += n;
			}
		}

		int replaced = 0, added = 0;
		std::string patch;
		if (ReadFileText(path, patch))
		{
			size_t pos;
			std::string cap = std::to_string(ZX_MaxPlayers());
			while ((pos = patch.find("ZX_MAX_PLAYERS")) != std::string::npos)
				patch.replace(pos, strlen("ZX_MAX_PLAYERS"), cap);
			text = MergeFunctions(text, patch, filename, replaced, added);
		}
		else if (!substituted)
			return false;

		Com_Printf(0, "zx: patched script %s (%d replaced, %d added, %d substituted)\n", filename, replaced, added,
			substituted);
		return true;
	}

	// scripts from fastfiles (stock maps, and custom maps' own fastfile copies)
	void PatchScript(const char* filename)
	{
		RawFile* rf = DB_FindRawFile(filename);
		if (!rf || !rf->buffer)
			return;

		auto cached = patchedSource.find(filename);
		if (cached != patchedSource.end() && rf->buffer == cached->second.c_str())
			return; // already patched

		std::string text = rf->buffer;
		if (!PatchText(filename, text))
			return;
		std::string& keep = patchedSource[filename];
		keep = text;
		rf->buffer = keep.c_str();
		rf->len = (int)keep.size();
	}

	// Scripts from the file system: with fs_game (custom maps) Scr_ReadFile (0x68AFA0) prefers a
	// loose file or one from the mod's .iwd and reads it with Scr_ReadFile_LoadObj (0x68AED0).
	// The compiler uses the returned text, so the patched copy is returned instead.
	SafetyHookInline Scr_ReadFile_LoadObj_hook;
	std::map<std::string, std::string> patchedLoose;

	char* __cdecl Scr_ReadFile_LoadObj(int inst, int unused, char* filename, const char* codepos, int archive)
	{
		char* buf = Scr_ReadFile_LoadObj_hook.unsafe_ccall<char*>(inst, unused, filename, codepos, archive);
		if (!buf || !filename)
			return buf;
		std::string text = buf;
		if (!PatchText(filename, text))
			return buf;
		std::string& keep = patchedLoose[filename];
		keep = text;
		return &keep[0];
	}

	// zombiesx\scripts\substitutions.txt: "<regex> => <replacement>" per line (ECMAScript syntax,
	// $1 etc. in the replacement), applied to every script that is loaded. # starts a comment line.
	void LoadSubstitutions()
	{
		std::ifstream f(patchDir + "substitutions.txt");
		std::string line;
		while (std::getline(f, line))
		{
			if (!line.empty() && line.back() == '\r')
				line.pop_back();
			size_t sep = line.find(" => ");
			if (line.empty() || line[0] == '#' || sep == std::string::npos)
				continue;
			try
			{
				substitutions.emplace_back(std::regex(line.substr(0, sep)), line.substr(sep + 4));
			}
			catch (const std::regex_error&)
			{
				Com_Printf(0, "zx: bad substitution regex: %s\n", line.c_str());
			}
		}
	}

	SafetyHookInline Scr_ReadFile_FastFile_hook;

	char* __cdecl Scr_ReadFile_FastFile(int inst, int unused, char* filename, const char* codepos, int archive)
	{
		PatchScript(filename);
		return Scr_ReadFile_FastFile_hook.unsafe_ccall<char*>(inst, unused, filename, codepos, archive);
	}
}

void ZX_PatchScripts()
{
	char exe[MAX_PATH];
	GetModuleFileNameA(nullptr, exe, MAX_PATH);
	std::string dir = exe;
	dir = dir.substr(0, dir.find_last_of("\\/") + 1);
	zx::patchDir = dir + "zombiesx\\scripts\\";
	zx::LoadSubstitutions();
	Scr_DeclareFunction("zx_log", zx::GScr_ZxLog, false);
	Scr_DeclareFunction("zx_vars_free", zx::GScr_ZxVarsFree, false);
	zx::Scr_ReadFile_FastFile_hook = safetyhook::create_inline(0x68AE30, zx::Scr_ReadFile_FastFile);
	zx::Scr_ReadFile_LoadObj_hook = safetyhook::create_inline(0x68AED0, zx::Scr_ReadFile_LoadObj);
}
