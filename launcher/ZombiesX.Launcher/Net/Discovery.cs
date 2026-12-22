using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace ZombiesX.Launcher.Net
{
    public sealed class FoundGame
    {
        public string Address { get; set; }
        public string HostName { get; set; }
        public string MapTitle { get; set; }
        public int Players { get; set; }
        public int MaxPlayers { get; set; }
        public bool InGame { get; set; }
        public int Version { get; set; }
        public string Adapter { get; set; }

        public string PlayersText => Players + " / " + MaxPlayers;
        public string StateText => Loc.T(Version != Protocol.Version ? "found.otherversion" : InGame ? "found.ingame" : "found.lobby");
    }

    // LAN discovery: the client broadcasts "ZXDISCOVER" on every IPv4 adapter (Ethernet, Wi-Fi and
    // VPNs like ZeroTier or Radmin), hosts answer with a JSON description of their lobby.
    public static class Discovery
    {
        const string Query = "ZXDISCOVER";

        public sealed class Adapter
        {
            public string Name;
            public IPAddress Address;
            public IPAddress Broadcast;
        }

        public static List<Adapter> Adapters()
        {
            var list = new List<Adapter>();
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                    continue;
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork || ua.IPv4Mask == null)
                        continue;
                    byte[] ip = ua.Address.GetAddressBytes(), mask = ua.IPv4Mask.GetAddressBytes();
                    if (ip[0] == 169 && ip[1] == 254)
                        continue; // no DHCP lease
                    var bc = new byte[4];
                    for (int i = 0; i < 4; i++)
                        bc[i] = (byte)(ip[i] | ~mask[i]);
                    list.Add(new Adapter { Name = ni.Name, Address = ua.Address, Broadcast = new IPAddress(bc) });
                }
            }
            return list;
        }

        // asks every adapter's network; returns the hosts that answered within the timeout
        public static List<FoundGame> Search(int timeoutMs = 1200)
        {
            var found = new Dictionary<string, FoundGame>();
            var sockets = new List<(UdpClient udp, Adapter adapter)>();
            byte[] query = Encoding.ASCII.GetBytes(Query + " " + Protocol.Version);
            foreach (var a in Adapters())
            {
                try
                {
                    var udp = new UdpClient(new IPEndPoint(a.Address, 0)) { EnableBroadcast = true };
                    udp.Send(query, query.Length, new IPEndPoint(a.Broadcast, Ports.Discovery));
                    udp.Send(query, query.Length, new IPEndPoint(IPAddress.Broadcast, Ports.Discovery));
                    sockets.Add((udp, a));
                }
                catch (Exception e)
                {
                    Log.Write("discovery on " + a.Name + ": " + e.Message);
                }
            }
            // a host on this PC
            try
            {
                var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
                udp.Send(query, query.Length, new IPEndPoint(IPAddress.Loopback, Ports.Discovery));
                sockets.Add((udp, new Adapter { Name = Loc.T("browser.thispc"), Address = IPAddress.Loopback }));
            }
            catch
            {
            }

            var end = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (DateTime.UtcNow < end)
            {
                bool any = false;
                foreach (var (udp, adapter) in sockets)
                {
                    while (udp.Available > 0)
                    {
                        any = true;
                        var from = new IPEndPoint(IPAddress.Any, 0);
                        byte[] data;
                        try
                        {
                            data = udp.Receive(ref from);
                        }
                        catch
                        {
                            break;
                        }
                        var msg = Msg.Parse(Encoding.UTF8.GetString(data));
                        if (msg == null || msg.Type != "zxhost")
                            continue;
                        string addr = from.Address.ToString();
                        if (from.Address.Equals(IPAddress.Loopback))
                            addr = "127.0.0.1";
                        // the same host seen on several adapters: keep the first answer
                        string key = msg.Str("id", addr);
                        if (found.ContainsKey(key))
                            continue;
                        found[key] = new FoundGame
                        {
                            Address = addr,
                            HostName = msg.Str("host"),
                            MapTitle = msg.Str("map"),
                            Players = msg.Int("players"),
                            MaxPlayers = msg.Int("max"),
                            InGame = msg.Bool("inGame"),
                            Version = msg.Int("version"),
                            Adapter = adapter.Name,
                        };
                    }
                }
                if (!any)
                    Thread.Sleep(30);
            }
            foreach (var (udp, _) in sockets)
                udp.Close();
            return found.Values.OrderBy(g => g.HostName).ToList();
        }

        // host side: answers discovery queries until stopped
        public sealed class Responder : IDisposable
        {
            readonly UdpClient udp;
            readonly Func<Msg> describe;
            volatile bool stopped;

            public Responder(Func<Msg> describe)
            {
                this.describe = describe;
                udp = new UdpClient();
                udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                udp.Client.Bind(new IPEndPoint(IPAddress.Any, Ports.Discovery));
                new Thread(Loop) { IsBackground = true, Name = "discovery" }.Start();
            }

            void Loop()
            {
                while (!stopped)
                {
                    try
                    {
                        var from = new IPEndPoint(IPAddress.Any, 0);
                        byte[] data = udp.Receive(ref from);
                        if (!Encoding.ASCII.GetString(data).StartsWith(Query))
                            continue;
                        byte[] answer = Encoding.UTF8.GetBytes(describe().ToJson());
                        udp.Send(answer, answer.Length, from);
                    }
                    catch (Exception)
                    {
                        if (stopped)
                            return;
                        Thread.Sleep(50);
                    }
                }
            }

            public void Dispose()
            {
                stopped = true;
                udp.Close();
            }
        }
    }
}
