using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace ZombiesX.Launcher
{
    // ZombiesX itself (d3d9.dll and the zombiesx folder) lives next to the launcher. The game only
    // loads d3d9.dll from its own folder, so they are copied there before the game starts and
    // removed again when the launcher closes. A d3d9.dll that was there before is kept as
    // d3d9.dll.zxbackup and put back. Links to maps in the extra maps folder go away too.
    // What was put where is in %APPDATA%\ZombiesX\installed.json, so after a crash the next start
    // finishes the cleanup. A launcher inside the game folder (the old layout, the test copy)
    // leaves everything as it is.
    public static class Install
    {
        public sealed class Record
        {
            public string GameDir { get; set; } = "";
            public List<string> Files { get; set; } = new List<string>();
            public List<string> Dirs { get; set; } = new List<string>();
            public List<string> Links { get; set; } = new List<string>();
            public string Backup { get; set; } = "";
        }

        static string RecordPath => Path.Combine(Config.Dir, "installed.json");

        public static string PayloadDir => AppDomain.CurrentDomain.BaseDirectory;

        public static bool HasPayload => File.Exists(Path.Combine(PayloadDir, "d3d9.dll"));

        static bool SameDir(string a, string b) =>
            a != null && b != null &&
            string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

        // the launcher sits in the game folder: nothing to copy
        public static bool InGameFolder => SameDir(PayloadDir, GameEnv.GameDir);

        static Record Load()
        {
            try
            {
                if (File.Exists(RecordPath))
                    return new JavaScriptSerializer().Deserialize<Record>(File.ReadAllText(RecordPath));
            }
            catch (Exception e)
            {
                Log.Write("install record: " + e.Message);
            }
            return null;
        }

        static void Save(Record r)
        {
            Directory.CreateDirectory(Config.Dir);
            File.WriteAllText(RecordPath, new JavaScriptSerializer().Serialize(r));
        }

        static bool SameFile(string a, string b)
        {
            var fa = new FileInfo(a);
            var fb = new FileInfo(b);
            if (!fa.Exists || !fb.Exists || fa.Length != fb.Length)
                return false;
            return File.ReadAllBytes(a).SequenceEqual(File.ReadAllBytes(b));
        }

        static void CopyFile(Record r, string src, string dst)
        {
            if (!SameFile(src, dst))
                File.Copy(src, dst, true);
            if (!r.Files.Contains(dst, StringComparer.OrdinalIgnoreCase))
                r.Files.Add(dst);
        }

        // Copies ZombiesX into the game folder (before every start; only what changed is copied).
        public static void Ensure()
        {
            if (InGameFolder || !HasPayload || GameEnv.GameDir == null)
                return;
            var r = Load();
            if (r != null && !SameDir(r.GameDir, GameEnv.GameDir))
            {
                Remove();                                   // another game folder was chosen
                r = Load();
            }
            if (r == null)
                r = new Record { GameDir = GameEnv.GameDir };

            string dll = Path.Combine(GameEnv.GameDir, "d3d9.dll");
            string backup = dll + ".zxbackup";
            if (File.Exists(dll) && !r.Files.Contains(dll, StringComparer.OrdinalIgnoreCase)
                && !SameFile(dll, Path.Combine(PayloadDir, "d3d9.dll")) && !File.Exists(backup))
            {
                File.Move(dll, backup);                     // someone else's d3d9.dll
                r.Backup = backup;
                Log.Write("kept the game's d3d9.dll as " + backup);
            }
            CopyFile(r, Path.Combine(PayloadDir, "d3d9.dll"), dll);

            string srcRoot = Path.Combine(PayloadDir, "zombiesx");
            string dstRoot = Path.Combine(GameEnv.GameDir, "zombiesx");
            if (Directory.Exists(srcRoot))
            {
                foreach (string dir in new[] { srcRoot }.Concat(Directory.GetDirectories(srcRoot, "*", SearchOption.AllDirectories)))
                {
                    string target = dstRoot + dir.Substring(srcRoot.Length);
                    if (!Directory.Exists(target))
                    {
                        Directory.CreateDirectory(target);
                        r.Dirs.Add(target);
                    }
                }
                foreach (string file in Directory.GetFiles(srcRoot, "*", SearchOption.AllDirectories))
                    CopyFile(r, file, dstRoot + file.Substring(srcRoot.Length));
            }
            Save(r);
        }

        // A map in the extra maps folder is linked into the game's mods folder (a directory
        // junction: no copy, no admin rights) so the game finds it.
        public static void LinkMod(string mod, string target)
        {
            string mods = Path.Combine(GameEnv.HomeDir, "mods");
            string link = Path.Combine(mods, mod);
            if (Directory.Exists(link))
                return;
            Directory.CreateDirectory(mods);
            var psi = new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + link + "\" \"" + target + "\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using (var p = Process.Start(psi))
                p.WaitForExit(10000);
            if (!Directory.Exists(link))
                throw new IOException(Loc.T("error.link", link));
            var r = Load() ?? new Record { GameDir = GameEnv.GameDir ?? "" };
            r.Links.Add(link);
            Save(r);
            Log.Write("linked " + link + " -> " + target);
        }

        // Removes what Ensure / LinkMod put in place. Files the game still holds stay listed for
        // the next try.
        public static void Remove()
        {
            var r = Load();
            if (r == null)
                return;
            var left = new Record { GameDir = r.GameDir, Backup = r.Backup };
            foreach (string f in r.Files)
            {
                try
                {
                    if (File.Exists(f))
                        File.Delete(f);
                }
                catch (Exception e)
                {
                    left.Files.Add(f);
                    Log.Write("remove " + f + ": " + e.Message);
                }
            }
            foreach (string d in r.Dirs.OrderByDescending(d => d.Length))
            {
                try
                {
                    if (Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any())
                        Directory.Delete(d);
                }
                catch (Exception e)
                {
                    left.Dirs.Add(d);
                    Log.Write("remove " + d + ": " + e.Message);
                }
            }
            foreach (string l in r.Links)
            {
                try
                {
                    // a junction: Delete without recursion removes the link, not the map
                    if (Directory.Exists(l))
                        Directory.Delete(l, false);
                }
                catch (Exception e)
                {
                    left.Links.Add(l);
                    Log.Write("remove link " + l + ": " + e.Message);
                }
            }
            if (!string.IsNullOrEmpty(r.Backup) && left.Files.Count == 0)
            {
                string dll = r.Backup.Substring(0, r.Backup.Length - ".zxbackup".Length);
                try
                {
                    if (File.Exists(r.Backup) && !File.Exists(dll))
                        File.Move(r.Backup, dll);
                    left.Backup = "";
                }
                catch (Exception e)
                {
                    Log.Write("restore " + dll + ": " + e.Message);
                }
            }
            try
            {
                if (left.Files.Count == 0 && left.Dirs.Count == 0 && left.Links.Count == 0 && string.IsNullOrEmpty(left.Backup))
                    File.Delete(RecordPath);
                else
                    Save(left);
            }
            catch (Exception e)
            {
                Log.Write("install record: " + e.Message);
            }
            Log.Write("ZombiesX removed from " + r.GameDir);
        }
    }
}
