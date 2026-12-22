using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace ZombiesX.Launcher.Net
{
    public static class Ports
    {
        public const int Lobby = 28970;      // TCP: lobby messages (JSON lines)
        public const int Discovery = 28971;  // UDP: LAN broadcast "who hosts a game?"
        public const int Files = 28972;      // TCP: map files for players who don't have them
        public const int Game = 28960;       // the game server itself
    }

    public static class Protocol
    {
        // bump when launchers of different versions can't play together
        public const int Version = 1;
    }

    public sealed class Msg : Dictionary<string, object>
    {
        public Msg() : base(StringComparer.Ordinal)
        {
        }

        public Msg(string type) : this()
        {
            this["t"] = type;
        }

        public string Type => Str("t");

        public string Str(string key, string def = "") =>
            TryGetValue(key, out object v) && v != null ? Convert.ToString(v) : def;

        public int Int(string key, int def = 0)
        {
            if (!TryGetValue(key, out object v) || v == null)
                return def;
            try
            {
                return Convert.ToInt32(v);
            }
            catch
            {
                return def;
            }
        }

        public long Long(string key, long def = 0)
        {
            if (!TryGetValue(key, out object v) || v == null)
                return def;
            try
            {
                return Convert.ToInt64(v);
            }
            catch
            {
                return def;
            }
        }

        public bool Bool(string key) => TryGetValue(key, out object v) && v is bool b && b;

        public IEnumerable<Msg> List(string key)
        {
            if (!TryGetValue(key, out object v) || !(v is IEnumerable e) || v is string)
                yield break;
            foreach (object o in e)
                if (o is IDictionary<string, object> d)
                    yield return From(d);
        }

        public Msg Obj(string key) =>
            TryGetValue(key, out object v) && v is IDictionary<string, object> d ? From(d) : new Msg();

        public static Msg From(IDictionary<string, object> d)
        {
            var m = new Msg();
            foreach (var kv in d)
                m[kv.Key] = kv.Value;
            return m;
        }

        static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        public string ToJson() => Json.Serialize(this);

        public static Msg Parse(string json)
        {
            try
            {
                return Json.DeserializeObject(json) is IDictionary<string, object> d ? From(d) : null;
            }
            catch
            {
                return null;
            }
        }
    }

    // A TCP connection exchanging one JSON object per line. Events come from a background thread.
    public sealed class Connection : IDisposable
    {
        readonly TcpClient tcp;
        readonly StreamReader reader;
        readonly StreamWriter writer;
        readonly object sendGate = new object();
        int closed;

        public event Action<Connection, Msg> Received;
        public event Action<Connection> Closed;

        public object Tag { get; set; }
        public string RemoteAddress { get; }

        public Connection(TcpClient tcp)
        {
            this.tcp = tcp;
            tcp.NoDelay = true;
            var stream = tcp.GetStream();
            reader = new StreamReader(stream, new UTF8Encoding(false));
            writer = new StreamWriter(stream, new UTF8Encoding(false)) { NewLine = "\n" };
            RemoteAddress = ((IPEndPoint)tcp.Client.RemoteEndPoint).Address.ToString();
        }

        public static Connection Connect(string host, int port, int timeoutMs = 4000)
        {
            var tcp = new TcpClient();
            var ar = tcp.BeginConnect(host, port, null, null);
            if (!ar.AsyncWaitHandle.WaitOne(timeoutMs) || !tcp.Connected)
            {
                tcp.Close();
                throw new IOException(Loc.T("net.noanswer", host));
            }
            tcp.EndConnect(ar);
            return new Connection(tcp);
        }

        public void Start()
        {
            new Thread(ReadLoop) { IsBackground = true, Name = "lobby read" }.Start();
        }

        void ReadLoop()
        {
            try
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    var msg = Msg.Parse(line);
                    if (msg != null)
                        Received?.Invoke(this, msg);
                }
            }
            catch (Exception)
            {
                // connection lost
            }
            finally
            {
                Dispose();
            }
        }

        public void Send(Msg msg)
        {
            try
            {
                lock (sendGate)
                {
                    writer.WriteLine(msg.ToJson());
                    writer.Flush();
                }
            }
            catch (Exception)
            {
                Dispose();
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref closed, 1) != 0)
                return;
            try
            {
                tcp.Close();
            }
            catch
            {
            }
            Closed?.Invoke(this);
        }
    }
}
