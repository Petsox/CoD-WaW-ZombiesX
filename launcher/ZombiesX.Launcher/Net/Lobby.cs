using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace ZombiesX.Launcher.Net
{
    public sealed class PlayerInfo
    {
        public int Id;
        public string Name;
        public bool IsHost;
        public bool Ready;
        public bool MapOk = true;
        public bool InGame;
        public string Address;

        public Msg ToMsg() => new Msg
        {
            ["id"] = Id, ["name"] = Name, ["host"] = IsHost, ["ready"] = Ready, ["mapOk"] = MapOk, ["inGame"] = InGame,
        };

        public static PlayerInfo From(Msg m) => new PlayerInfo
        {
            Id = m.Int("id"), Name = m.Str("name"), IsHost = m.Bool("host"), Ready = m.Bool("ready"),
            MapOk = m.Bool("mapOk"), InGame = m.Bool("inGame"),
        };
    }

    // What every lobby member sees: map, settings, players, game state.
    public sealed class LobbyState
    {
        public string HostName = "";
        public string MapId = "";
        public string MapMod = "";
        public string MapTitle = "";
        public List<MapFile> MapFiles = new List<MapFile>();
        public bool MapFilesReady;
        public Dictionary<string, int> Settings = new Dictionary<string, int>();
        public List<PlayerInfo> Players = new List<PlayerInfo>();
        public int MaxPlayers = 16;
        public bool InGame;

        public Msg ToMsg()
        {
            var settings = new Msg();
            foreach (var kv in Settings)
                settings[kv.Key] = kv.Value;
            return new Msg("state")
            {
                ["hostName"] = HostName,
                ["map"] = new Msg { ["id"] = MapId, ["mod"] = MapMod, ["title"] = MapTitle },
                ["files"] = MapFiles.Select(f => f.ToMsg()).ToList(),
                ["filesReady"] = MapFilesReady,
                ["settings"] = settings,
                ["players"] = Players.Select(p => p.ToMsg()).ToList(),
                ["max"] = MaxPlayers,
                ["inGame"] = InGame,
            };
        }

        public static LobbyState From(Msg m)
        {
            var map = m.Obj("map");
            var s = new LobbyState
            {
                HostName = m.Str("hostName"),
                MapId = map.Str("id"),
                MapMod = map.Str("mod"),
                MapTitle = map.Str("title"),
                MapFiles = m.List("files").Select(MapFile.From).ToList(),
                MapFilesReady = m.Bool("filesReady"),
                Players = m.List("players").Select(PlayerInfo.From).ToList(),
                MaxPlayers = m.Int("max", 16),
                InGame = m.Bool("inGame"),
            };
            foreach (var kv in m.Obj("settings"))
                s.Settings[kv.Key] = Convert.ToInt32(kv.Value);
            return s;
        }
    }

    // ---- host side

    public sealed class LobbyHost : IDisposable
    {
        readonly TcpListener listener;
        readonly Discovery.Responder responder;
        public readonly MapFiles.Server Files;
        readonly List<Connection> connections = new List<Connection>();
        readonly object gate = new object();
        readonly string instanceId = Guid.NewGuid().ToString("N");
        int nextId = 1;
        volatile bool stopped;

        public readonly LobbyState State = new LobbyState();

        // raised on background threads
        public event Action StateChanged;
        public event Action<string, string> Chat;    // from, text

        public LobbyHost(string hostName, int maxPlayers)
        {
            State.HostName = hostName;
            State.MaxPlayers = maxPlayers;
            State.Players.Add(new PlayerInfo { Id = 0, Name = hostName, IsHost = true, Ready = true });

            listener = new TcpListener(IPAddress.Any, Ports.Lobby);
            listener.Start();
            Files = new MapFiles.Server();
            responder = new Discovery.Responder(Describe);
            new Thread(AcceptLoop) { IsBackground = true, Name = "lobby accept" }.Start();
        }

        Msg Describe()
        {
            lock (gate)
                return new Msg("zxhost")
                {
                    ["id"] = instanceId,
                    ["host"] = State.HostName,
                    ["map"] = State.MapTitle,
                    ["players"] = State.Players.Count,
                    ["max"] = State.MaxPlayers,
                    ["inGame"] = State.InGame,
                    ["version"] = Protocol.Version,
                };
        }

        void AcceptLoop()
        {
            while (!stopped)
            {
                try
                {
                    var c = new Connection(listener.AcceptTcpClient());
                    c.Received += OnReceived;
                    c.Closed += OnClosed;
                    c.Start();
                }
                catch
                {
                    if (stopped)
                        return;
                }
            }
        }

        void OnReceived(Connection c, Msg m)
        {
            switch (m.Type)
            {
                case "hello":
                    {
                        string reason = null;
                        PlayerInfo p = null;
                        lock (gate)
                        {
                            if (m.Int("version") != Protocol.Version)
                                reason = Loc.T("reject.version");
                            else if (State.Players.Count >= State.MaxPlayers)
                                reason = Loc.T("reject.full");
                            else
                            {
                                p = new PlayerInfo
                                {
                                    Id = nextId++,
                                    Name = Clean(m.Str("name"), Loc.T("player.default")),
                                    Address = c.RemoteAddress,
                                    MapOk = string.IsNullOrEmpty(State.MapMod),
                                };
                                c.Tag = p;
                                State.Players.Add(p);
                                connections.Add(c);
                            }
                        }
                        if (reason != null)
                        {
                            c.Send(new Msg("reject") { ["reason"] = reason });
                            c.Dispose();
                            return;
                        }
                        c.Send(new Msg("welcome") { ["id"] = p.Id });
                        Publish();
                        SendChat(null, Loc.T("chat.joined", p.Name));
                        break;
                    }
                case "chat":
                    if (c.Tag is PlayerInfo from)
                    {
                        string text = Clean(m.Str("text"), null, 300);
                        if (text != null)
                            SendChat(from.Name, text);
                    }
                    break;
                case "ready":
                case "mapOk":
                case "inGame":
                    if (c.Tag is PlayerInfo pl)
                    {
                        lock (gate)
                        {
                            if (m.Type == "ready")
                                pl.Ready = m.Bool("value");
                            else if (m.Type == "mapOk")
                                pl.MapOk = m.Bool("value");
                            else
                                pl.InGame = m.Bool("value");
                        }
                        Publish();
                    }
                    break;
            }
        }

        void OnClosed(Connection c)
        {
            PlayerInfo p = c.Tag as PlayerInfo;
            lock (gate)
            {
                connections.Remove(c);
                if (p != null)
                    State.Players.Remove(p);
            }
            if (p != null && !stopped)
            {
                Publish();
                SendChat(null, Loc.T("chat.left", p.Name));
            }
        }

        static string Clean(string s, string def, int max = 32)
        {
            s = (s ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
            if (s.Length > max)
                s = s.Substring(0, max);
            return s.Length == 0 ? def : s;
        }

        // sends the state to everyone and tells the window
        public void Publish()
        {
            Msg state;
            List<Connection> targets;
            lock (gate)
            {
                state = State.ToMsg();
                targets = connections.ToList();
            }
            foreach (var c in targets)
                c.Send(state);
            StateChanged?.Invoke();
        }

        public List<PlayerInfo> PlayersSnapshot(out int max, out bool filesReady)
        {
            lock (gate)
            {
                max = State.MaxPlayers;
                filesReady = State.MapFilesReady;
                return State.Players.Select(p => new PlayerInfo
                {
                    Id = p.Id, Name = p.Name, IsHost = p.IsHost, Ready = p.Ready, MapOk = p.MapOk, InGame = p.InGame, Address = p.Address,
                }).ToList();
            }
        }

        public void Update(Action<LobbyState> change)
        {
            lock (gate)
                change(State);
            Publish();
        }

        public void SendChat(string from, string text)
        {
            List<Connection> targets;
            lock (gate)
                targets = connections.ToList();
            var msg = new Msg("chat") { ["from"] = from, ["text"] = text };
            foreach (var c in targets)
                c.Send(msg);
            Chat?.Invoke(from, text);
        }

        public void Broadcast(Msg msg)
        {
            List<Connection> targets;
            lock (gate)
                targets = connections.ToList();
            foreach (var c in targets)
                c.Send(msg);
        }

        public void Kick(int playerId)
        {
            Connection target;
            lock (gate)
                target = connections.FirstOrDefault(c => (c.Tag as PlayerInfo)?.Id == playerId);
            if (target == null)
                return;
            target.Send(new Msg("reject") { ["reason"] = Loc.T("reject.kicked") });
            target.Dispose();
        }

        public void Dispose()
        {
            stopped = true;
            Broadcast(new Msg("closed"));
            listener.Stop();
            responder.Dispose();
            Files.Dispose();
            List<Connection> all;
            lock (gate)
                all = connections.ToList();
            foreach (var c in all)
                c.Dispose();
        }
    }

    // ---- client side

    public sealed class LobbyClient : IDisposable
    {
        readonly Connection conn;
        public string HostAddress { get; }
        public int MyId { get; private set; } = -1;

        public event Action<LobbyState> StateReceived;
        public event Action<string, string> Chat;
        public event Action Started;
        public event Action<string> Ended;   // reason

        bool ended;

        readonly string name;

        // connects; call Start() once the events are subscribed
        public LobbyClient(string host, string name)
        {
            HostAddress = host;
            this.name = name;
            conn = Connection.Connect(host, Ports.Lobby);
            conn.Received += OnReceived;
            conn.Closed += _ => End(Loc.T("client.lost"));
        }

        public void Start()
        {
            conn.Start();
            conn.Send(new Msg("hello") { ["name"] = name, ["version"] = Protocol.Version });
        }

        void OnReceived(Connection c, Msg m)
        {
            switch (m.Type)
            {
                case "welcome":
                    MyId = m.Int("id");
                    break;
                case "state":
                    StateReceived?.Invoke(LobbyState.From(m));
                    break;
                case "chat":
                    Chat?.Invoke(m.Str("from", null), m.Str("text"));
                    break;
                case "start":
                    Started?.Invoke();
                    break;
                case "reject":
                    End(m.Str("reason"));
                    break;
                case "closed":
                    End(Loc.T("client.closed"));
                    break;
            }
        }

        void End(string reason)
        {
            if (ended)
                return;
            ended = true;
            Ended?.Invoke(reason);
            conn.Dispose();
        }

        public void Send(Msg m) => conn.Send(m);

        public void Dispose()
        {
            ended = true;
            conn.Dispose();
        }
    }

    // asks the game server for its status ("getinfo" gets no answer in this exe) until it answers (it's up once the host's map has loaded)
    public static class ServerProbe
    {
        public static bool IsUp(string host = "127.0.0.1", int port = Ports.Game, int timeoutMs = 700)
        {
            try
            {
                using (var udp = new UdpClient())
                {
                    udp.Client.ReceiveTimeout = timeoutMs;
                    var packet = new byte[] { 0xFF, 0xFF, 0xFF, 0xFF }.Concat(Encoding.ASCII.GetBytes("getstatus")).ToArray();
                    var ep = new IPEndPoint(IPAddress.Parse(host), port);
                    udp.Send(packet, packet.Length, ep);
                    var from = new IPEndPoint(IPAddress.Any, 0);
                    byte[] answer = udp.Receive(ref from);
                    return answer.Length > 4 && Encoding.ASCII.GetString(answer, 4, answer.Length - 4).StartsWith("statusResponse");
                }
            }
            catch
            {
                return false;
            }
        }
    }
}
