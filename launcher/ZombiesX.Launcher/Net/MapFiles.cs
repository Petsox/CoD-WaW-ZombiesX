using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace ZombiesX.Launcher.Net
{
    public sealed class MapFile
    {
        public string Path { get; set; }  // relative to the mod folder, '/' separated
        public long Size { get; set; }
        public string Hash { get; set; }  // SHA-1, hex

        public Msg ToMsg() => new Msg { ["path"] = Path, ["size"] = Size, ["hash"] = Hash };
        public static MapFile From(Msg m) => new MapFile { Path = m.Str("path"), Size = m.Long("size"), Hash = m.Str("hash") };
    }

    // The files of a custom map's mod folder, and transferring them to players who don't have them.
    public static class MapFiles
    {
        static readonly string[] Skip = { ".log", ".bak", ".tmp" };

        static string CachePath => System.IO.Path.Combine(Config.Dir, "hashes.json");
        static Dictionary<string, string> cache;
        static readonly object CacheGate = new object();

        static string CacheKey(FileInfo f) => f.FullName.ToLowerInvariant() + "|" + f.Length + "|" + f.LastWriteTimeUtc.Ticks;

        static void LoadCache()
        {
            if (cache != null)
                return;
            try
            {
                cache = File.Exists(CachePath)
                    ? new JavaScriptSerializer().Deserialize<Dictionary<string, string>>(File.ReadAllText(CachePath))
                    : null;
            }
            catch
            {
                cache = null;
            }
            cache = cache ?? new Dictionary<string, string>();
        }

        static void SaveCache()
        {
            try
            {
                Directory.CreateDirectory(Config.Dir);
                File.WriteAllText(CachePath, new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(cache));
            }
            catch
            {
            }
        }

        // SHA-1 of a file; remembered by path, size and time so big maps are hashed once
        public static string HashFile(string path)
        {
            var f = new FileInfo(path);
            lock (CacheGate)
            {
                LoadCache();
                if (cache.TryGetValue(CacheKey(f), out string known))
                    return known;
            }
            string hash;
            using (var sha = SHA1.Create())
            using (var s = File.OpenRead(path))
                hash = BitConverter.ToString(sha.ComputeHash(s)).Replace("-", "").ToLowerInvariant();
            lock (CacheGate)
            {
                cache[CacheKey(f)] = hash;
                SaveCache();
            }
            return hash;
        }

        public static List<MapFile> Build(string modDir)
        {
            var list = new List<MapFile>();
            foreach (string file in Directory.EnumerateFiles(modDir, "*", SearchOption.AllDirectories))
            {
                if (Skip.Any(e => file.EndsWith(e, StringComparison.OrdinalIgnoreCase)))
                    continue;
                string rel = file.Substring(modDir.Length).TrimStart('\\', '/').Replace('\\', '/');
                list.Add(new MapFile { Path = rel, Size = new FileInfo(file).Length, Hash = HashFile(file) });
            }
            return list;
        }

        // files the player is missing or has in another version
        public static List<MapFile> Missing(IEnumerable<MapFile> manifest, string modDir)
        {
            var missing = new List<MapFile>();
            foreach (var f in manifest)
            {
                string local = modDir == null ? null : SafePath(modDir, f.Path);
                if (local == null || !File.Exists(local) || new FileInfo(local).Length != f.Size || HashFile(local) != f.Hash)
                    missing.Add(f);
            }
            return missing;
        }

        // a path from the network may only point inside the mod folder
        public static string SafePath(string root, string rel)
        {
            if (string.IsNullOrEmpty(rel) || rel.Contains("..") || rel.Contains(":") || rel.StartsWith("/") || rel.StartsWith("\\"))
                return null;
            string full = System.IO.Path.GetFullPath(System.IO.Path.Combine(root, rel.Replace('/', '\\')));
            string rootFull = System.IO.Path.GetFullPath(root).TrimEnd('\\') + "\\";
            return full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase) ? full : null;
        }

        public static string FormatSize(long bytes)
        {
            if (bytes >= 1L << 30)
                return (bytes / (double)(1L << 30)).ToString("0.0") + " GB";
            if (bytes >= 1L << 20)
                return (bytes / (double)(1L << 20)).ToString("0") + " MB";
            return (bytes / 1024.0).ToString("0") + " kB";
        }

        // ---- host: serves the files of the current mod ("GET <path>\n" -> int64 length + bytes)

        public sealed class Server : IDisposable
        {
            readonly TcpListener listener;
            volatile bool stopped;
            volatile string modDir;
            volatile HashSet<string> allowed = new HashSet<string>();

            public Server()
            {
                listener = new TcpListener(IPAddress.Any, Ports.Files);
                listener.Start();
                new Thread(AcceptLoop) { IsBackground = true, Name = "file server" }.Start();
            }

            public void Share(string dir, IEnumerable<MapFile> files)
            {
                modDir = dir;
                allowed = new HashSet<string>(files?.Select(f => f.Path) ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            }

            void AcceptLoop()
            {
                while (!stopped)
                {
                    try
                    {
                        var client = listener.AcceptTcpClient();
                        new Thread(() => Serve(client)) { IsBackground = true, Name = "file send" }.Start();
                    }
                    catch
                    {
                        if (stopped)
                            return;
                    }
                }
            }

            void Serve(TcpClient client)
            {
                using (client)
                {
                    try
                    {
                        var stream = client.GetStream();
                        string line = ReadLine(stream);
                        string rel = line != null && line.StartsWith("GET ") ? line.Substring(4) : null;
                        string dir = modDir;
                        string path = rel != null && dir != null && allowed.Contains(rel) ? SafePath(dir, rel) : null;
                        var w = new BinaryWriter(stream);
                        if (path == null || !File.Exists(path))
                        {
                            w.Write(-1L);
                            return;
                        }
                        Log.Write("sending " + rel + " to " + client.Client.RemoteEndPoint);
                        using (var f = File.OpenRead(path))
                        {
                            w.Write(f.Length);
                            f.CopyTo(stream, 1 << 16);
                        }
                    }
                    catch (Exception e)
                    {
                        Log.Write("file send: " + e.Message);
                    }
                }
            }

            public void Dispose()
            {
                stopped = true;
                listener.Stop();
            }
        }

        static string ReadLine(Stream s)
        {
            var sb = new StringBuilder();
            int b;
            while ((b = s.ReadByte()) != -1 && b != '\n')
            {
                sb.Append((char)b);
                if (sb.Length > 1024)
                    return null;
            }
            return sb.ToString();
        }

        // ---- client: downloads the missing files into the mod folder
        public static void Download(string host, string modDir, List<MapFile> files, Action<long, long, string> progress, CancellationToken cancel)
        {
            long total = files.Sum(f => f.Size), done = 0;
            Directory.CreateDirectory(modDir);
            foreach (var f in files)
            {
                cancel.ThrowIfCancellationRequested();
                string target = SafePath(modDir, f.Path) ?? throw new IOException(Loc.T("file.badpath", f.Path));
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target));
                string temp = target + ".zxdownload";
                using (var tcp = new TcpClient())
                {
                    tcp.Connect(host, Ports.Files);
                    var stream = tcp.GetStream();
                    byte[] req = Encoding.UTF8.GetBytes("GET " + f.Path + "\n");
                    stream.Write(req, 0, req.Length);
                    long length = new BinaryReader(stream).ReadInt64();
                    if (length < 0)
                        throw new IOException(Loc.T("file.notshared", f.Path));
                    var buffer = new byte[1 << 16];
                    using (var outFile = File.Create(temp))
                    {
                        long left = length;
                        while (left > 0)
                        {
                            cancel.ThrowIfCancellationRequested();
                            int n = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, left));
                            if (n <= 0)
                                throw new IOException(Loc.T("file.lost"));
                            outFile.Write(buffer, 0, n);
                            left -= n;
                            done += n;
                            progress(done, total, f.Path);
                        }
                    }
                }
                if (File.Exists(target))
                    File.Delete(target);
                File.Move(temp, target);
                if (HashFile(target) != f.Hash)
                    throw new IOException(Loc.T("file.corrupt", f.Path));
            }
        }
    }
}
