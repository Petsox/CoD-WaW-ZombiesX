using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ZombiesX.Launcher
{
    public sealed class MapEntry
    {
        public string Id { get; set; }     // devmap name
        public string Mod { get; set; }    // mods\<Mod>, null for stock maps
        public string Title { get; set; }
        public bool IsCustom => !string.IsNullOrEmpty(Mod);
        public string Subtitle => IsCustom ? Loc.T("map.custom", Mod) : Loc.T("map.stock");

        public override string ToString() => Title;
    }

    // The game folder, its maps and starting the game. The launcher can sit in the game folder or
    // anywhere else (the player picks the game's exe on the first start; Install copies ZombiesX).
    public static class GameEnv
    {
        public static string GameDir { get; private set; }
        static Config config;

        // the game's fs_homepath (mods, profiles); "--home <dir>" for testing
        public static string HomeDir { get; private set; } =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Activision", "CoDWaW");

        static readonly string[] ExeNames = { "CoDWaW LanFixed.exe", "CoDWaW.exe" };

        static readonly (string id, string title)[] StockMaps =
        {
            ("nazi_zombie_prototype", "Nacht der Untoten"),
            ("nazi_zombie_asylum", "Verrückt"),
            ("nazi_zombie_sumpf", "Shi No Numa"),
            ("nazi_zombie_factory", "Der Riese"),
        };

        // "--game <dir>" for testing the launcher outside the game folder
        public static void Init(string[] args, Config cfg)
        {
            config = cfg;
            string own = AppDomain.CurrentDomain.BaseDirectory;
            if (ExeNames.Any(n => File.Exists(Path.Combine(own, n))))
                GameDir = own;                              // the launcher sits in the game folder
            else if (!string.IsNullOrEmpty(cfg.GameExe) && File.Exists(cfg.GameExe))
                GameDir = Path.GetDirectoryName(Path.GetFullPath(cfg.GameExe));
            int i = Array.IndexOf(args, "--game");
            if (i >= 0 && i + 1 < args.Length && Directory.Exists(args[i + 1]))
                GameDir = Path.GetFullPath(args[i + 1]);
            i = Array.IndexOf(args, "--home");
            if (i >= 0 && i + 1 < args.Length)
                HomeDir = Path.GetFullPath(args[i + 1]);
        }

        // the exe the player picked (any name, e.g. the LanFixed one)
        public static void SetGameExe(string exe)
        {
            config.GameExe = Path.GetFullPath(exe);
            config.Save();
            GameDir = Path.GetDirectoryName(config.GameExe);
        }

        public static string ExePath
        {
            get
            {
                if (GameDir == null)
                    return null;
                if (!string.IsNullOrEmpty(config?.GameExe) && File.Exists(config.GameExe)
                    && string.Equals(Path.GetDirectoryName(Path.GetFullPath(config.GameExe)), GameDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    return config.GameExe;
                return ExeNames.Select(n => Path.Combine(GameDir, n)).FirstOrDefault(File.Exists);
            }
        }

        public static bool HasZombiesX => Install.HasPayload || (GameDir != null && File.Exists(Path.Combine(GameDir, "d3d9.dll")));

        // the optional extra maps folder (empty: the game's own mods folders only)
        public static string MapsDir => string.IsNullOrEmpty(config?.MapsDir) || !Directory.Exists(config.MapsDir) ? null : config.MapsDir;

        // Capacity of the installed ZombiesX build: d3d9.ini [ZombiesX] MaxPlayers (default 16)
        public static int Capacity
        {
            get
            {
                try
                {
                    string ini = Path.Combine(GameDir ?? "", "d3d9.ini");
                    if (File.Exists(ini))
                    {
                        var m = Regex.Match(File.ReadAllText(ini), @"(?im)^\s*MaxPlayers\s*=\s*(\d+)");
                        if (m.Success)
                            return Math.Max(4, Math.Min(64, int.Parse(m.Groups[1].Value)));
                    }
                }
                catch
                {
                }
                return 16;
            }
        }

        public static IEnumerable<string> ModsDirs()
        {
            yield return Path.Combine(HomeDir, "mods");
            if (GameDir != null)
                yield return Path.Combine(GameDir, "mods");
            if (MapsDir != null)
                yield return MapsDir;
        }

        // a real mod folder has its mod.ff (a folder with only a console.log is a "shadow", see below)
        static bool IsModDir(string dir) => File.Exists(Path.Combine(dir, "mod.ff"));

        public static string FindModDir(string mod)
        {
            if (string.IsNullOrEmpty(mod))
                return null;
            return ModsDirs().Select(d => Path.Combine(d, mod)).FirstOrDefault(IsModDir);
        }

        // When the game writes console.log with fs_game set, it creates <game folder>\mods\<mod> holding
        // just the log. That empty folder shadows the real mod in %LOCALAPPDATA%: UGX maps then fail
        // to load ("undefined is not an array" in flag_wait, level.hudelem_count...). Before starting a
        // custom map, such a folder (no .ff / .iwd in it) is removed.
        public static void RemoveShadowModDir(string mod)
        {
            if (string.IsNullOrEmpty(mod) || GameDir == null)
                return;
            string mods = Path.Combine(GameDir, "mods");
            string dir = Path.Combine(mods, mod);
            try
            {
                if (!Directory.Exists(dir) || IsModDir(dir))
                    return;
                bool hasContent = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
                    .Any(f => f.EndsWith(".ff", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".iwd", StringComparison.OrdinalIgnoreCase));
                if (hasContent)
                    return;
                Directory.Delete(dir, true);
                if (!Directory.EnumerateFileSystemEntries(mods).Any())
                    Directory.Delete(mods);
                Log.Write("removed shadow mod folder " + dir);
            }
            catch (Exception e)
            {
                Log.Write("shadow mod folder " + dir + ": " + e.Message);
            }
        }

        // where a downloaded mod goes: the extra maps folder if there is one, else where WaW itself
        // keeps mods
        public static string NewModDir(string mod) => Path.Combine(MapsDir ?? Path.Combine(HomeDir, "mods"), mod);

        public static void PrepareModForTest(string mod) => PrepareMod(mod);

        // The game only looks in its own mods folders: a map from the extra folder gets a link there.
        static void PrepareMod(string mod)
        {
            RemoveShadowModDir(mod);
            string dir = FindModDir(mod);
            if (dir == null || MapsDir == null)
                return;
            bool inGameFolders = new[] { Path.Combine(HomeDir, "mods", mod), GameDir == null ? null : Path.Combine(GameDir, "mods", mod) }
                .Any(d => d != null && IsModDir(d));
            if (!inGameFolders)
                Install.LinkMod(mod, dir);
        }

        public static List<MapEntry> FindMaps()
        {
            var maps = new List<MapEntry>();
            foreach (var (id, title) in StockMaps)
            {
                bool present = GameDir != null && Directory.Exists(Path.Combine(GameDir, "zone")) &&
                    Directory.EnumerateFiles(Path.Combine(GameDir, "zone"), id + ".ff", SearchOption.AllDirectories).Any();
                if (present)
                    maps.Add(new MapEntry { Id = id, Title = title });
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string dir in ModsDirs().Where(Directory.Exists))
            {
                foreach (string modDir in Directory.GetDirectories(dir))
                {
                    string mod = Path.GetFileName(modDir);
                    if (!seen.Add(mod))
                        continue;
                    foreach (var (id, title) in ReadArena(Path.Combine(modDir, "mod.arena")))
                        maps.Add(new MapEntry { Id = id, Mod = mod, Title = title });
                }
            }
            return maps;
        }

        // mod.arena: { map "x" longname "y" gametype "zom" } blocks; zombie maps only
        static IEnumerable<(string id, string title)> ReadArena(string path)
        {
            if (!File.Exists(path))
                yield break;
            string text;
            try
            {
                text = File.ReadAllText(path);
            }
            catch
            {
                yield break;
            }
            foreach (Match block in Regex.Matches(text, @"\{([^}]*)\}"))
            {
                string body = block.Groups[1].Value;
                string map = Field(body, "map"), longName = Field(body, "longname"), type = Field(body, "gametype");
                if (map == null || type == null || !type.Split(' ').Contains("zom"))
                    continue;
                string title = string.IsNullOrWhiteSpace(longName) || longName.StartsWith("MENU_") ? map : longName.Trim();
                yield return (map, title);
            }
        }

        static string Field(string body, string name)
        {
            var m = Regex.Match(body, name + @"\s+""([^""]*)""", RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value : null;
        }

        // ---- starting the game

        static string Quote(string s) => s.Replace("\"", "");

        public static string HostArgs(MapEntry map, IEnumerable<KeyValuePair<string, int>> settings)
        {
            if (map.IsCustom)
                PrepareMod(map.Mod);
            var sb = new StringBuilder("+set zx_launched 1 +set party_joinInProgressAllowed 1");
            sb.Append(HudArgs);
            if (map.IsCustom)
                sb.Append(" +set fs_game mods/").Append(Quote(map.Mod));
            foreach (var kv in settings)
            {
                sb.Append(" +set ").Append(kv.Key).Append(' ').Append(kv.Value);
                // the engine holds 64 actors by default (d3d9.ini MaxActors); more zombies need more
                if (kv.Key == "zx_zombies_alive" && kv.Value > 64)
                    sb.Append(" +set zx_maxactors ").Append((kv.Value + 15) / 16 * 16);
            }
            sb.Append(" +set zx_autostart \"zx_host ").Append(Quote(map.Id)).Append('"');
            return sb.ToString();
        }

        public static string ClientArgs(MapEntry map, string hostAddress)
        {
            if (map.IsCustom)
                PrepareMod(map.Mod);
            var sb = new StringBuilder("+set zx_launched 1");
            sb.Append(HudArgs);
            if (map.IsCustom)
                sb.Append(" +set fs_game mods/").Append(Quote(map.Mod));
            sb.Append(" +set zx_autostart \"zx_connect ").Append(Quote(hostAddress)).Append(' ').Append(Quote(map.Id)).Append('"');
            return sb.ToString();
        }

        // this player's on-screen counters (drawn by their own ZombiesX DLL, see ZX_Hud.cpp)
        static string HudArgs =>
            " +set zx_hud " + ((config != null && config.HudAlive ? 1 : 0) | (config != null && config.HudLeft ? 2 : 0)) +
            " +set zx_hud_lang " + (Loc.I.Lang == "cs" ? "cs" : "en");

        public static string PlainArgs => "+set zx_nolauncher 1";

        // the game without ZombiesX (from the launcher's own folder: removed first)
        public static Process StartPlain()
        {
            if (!Install.InGameFolder)
                Install.Remove();
            return Start(PlainArgs, false);
        }

        public static Process Start(string args, bool zombiesX = true)
        {
            string exe = ExePath ?? throw new InvalidOperationException(Loc.T("error.noexe"));
            if (zombiesX)
                Install.Ensure();
            Log.Write("start: \"" + exe + "\" " + args);
            var psi = new ProcessStartInfo(exe, args) { WorkingDirectory = GameDir, UseShellExecute = false };
            var p = Process.Start(psi);
            p.EnableRaisingEvents = true;
            return p;
        }
    }
}
