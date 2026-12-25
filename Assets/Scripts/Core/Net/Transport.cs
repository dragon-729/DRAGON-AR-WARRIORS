using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace DAW.Core.Net
{
    public interface IPacketTransport : IDisposable
    {
        void Send(byte[] data, IPEndPoint to);
        bool TryReceive(out byte[] data, out IPEndPoint from);
    }

    /// <summary>Non-blocking UDP, polled once per frame. Works on hotspot and Wi-Fi without internet.</summary>
    public sealed class UdpTransport : IPacketTransport
    {
        readonly Socket socket;
        readonly byte[] buffer = new byte[2048];

        public UdpTransport(int port = 0)
        {
            socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { Blocking = false };
            socket.EnableBroadcast = true;
            // Windows reports unreachable peers as receive errors unless this is switched off.
            try { if (Environment.OSVersion.Platform == PlatformID.Win32NT) socket.IOControl(-1744830452, new byte[4], null); }
            catch (SocketException) { }
            socket.Bind(new IPEndPoint(IPAddress.Any, port));
        }

        public int LocalPort => ((IPEndPoint)socket.LocalEndPoint).Port;

        public void Send(byte[] data, IPEndPoint to)
        {
            try { socket.SendTo(data, to); }
            catch (SocketException) { }          // network down or full buffer: UDP may lose packets anyway
            catch (ObjectDisposedException) { }
        }

        public bool TryReceive(out byte[] data, out IPEndPoint from)
        {
            data = null; from = null;
            try
            {
                if (socket.Available <= 0) return false;
                EndPoint sender = new IPEndPoint(IPAddress.Any, 0);
                int n = socket.ReceiveFrom(buffer, ref sender);
                data = new byte[n];
                Array.Copy(buffer, data, n);
                from = (IPEndPoint)sender;
                return true;
            }
            catch (SocketException) { return false; }
            catch (ObjectDisposedException) { return false; }
        }

        public void Dispose() => socket.Close();

        /// <summary>Addresses to broadcast a room search to (a phone hotspot needs the subnet one).</summary>
        public static List<IPAddress> BroadcastAddresses()
        {
            var list = new List<IPAddress> { IPAddress.Broadcast };
            foreach (var (address, mask) in LocalAddresses())
            {
                var a = address.GetAddressBytes();
                var m = mask.GetAddressBytes();
                for (int i = 0; i < 4; i++) a[i] = (byte)(a[i] | ~m[i]);
                var broadcast = new IPAddress(a);
                if (!list.Contains(broadcast)) list.Add(broadcast);
            }
            return list;
        }

        /// <summary>This device's IPv4 addresses, shown so a friend can type one in.</summary>
        public static List<(IPAddress address, IPAddress mask)> LocalAddresses()
        {
            var list = new List<(IPAddress, IPAddress)>();
            try
            {
                foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (var u in nic.GetIPProperties().UnicastAddresses)
                    {
                        if (u.Address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(u.Address)) continue;
                        IPAddress mask = null;
                        try { mask = u.IPv4Mask; } catch (NotImplementedException) { }
                        if (mask == null || mask.Equals(IPAddress.Any)) mask = new IPAddress(new byte[] { 255, 255, 255, 0 });
                        list.Add((u.Address, mask));
                    }
                }
            }
            catch (Exception) { }   // some Android versions do not allow listing interfaces
            if (list.Count == 0)
                try
                {
                    foreach (var a in Dns.GetHostAddresses(Dns.GetHostName()))
                        if (a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a))
                            list.Add((a, new IPAddress(new byte[] { 255, 255, 255, 0 })));
                }
                catch (Exception) { }
            return list;
        }
    }

    /// <summary>
    /// Online play: both phones talk to a small relay server (Tools/RelayServer) that pairs them by room code.
    /// Frame = "DR", role (0 host, 1 guest), 6 characters of room code, then the normal packet.
    /// </summary>
    public sealed class RelayTransport : IPacketTransport
    {
        public const int HeaderSize = 9;
        readonly IPacketTransport inner;
        readonly IPEndPoint server;
        readonly byte[] header;

        public RelayTransport(IPacketTransport inner, IPEndPoint server, string room, bool host)
        {
            this.inner = inner;
            this.server = server;
            header = Header(room, host);
        }

        public static byte[] Header(string room, bool host)
        {
            var h = new byte[HeaderSize];
            h[0] = (byte)'D'; h[1] = (byte)'R'; h[2] = (byte)(host ? 0 : 1);
            var code = Encoding.ASCII.GetBytes((room ?? "").ToUpperInvariant().PadRight(6).Substring(0, 6));
            Array.Copy(code, 0, h, 3, 6);
            return h;
        }

        public void Send(byte[] data, IPEndPoint ignored)
        {
            var framed = new byte[HeaderSize + data.Length];
            Array.Copy(header, framed, HeaderSize);
            Array.Copy(data, 0, framed, HeaderSize, data.Length);
            inner.Send(framed, server);
        }

        public bool TryReceive(out byte[] data, out IPEndPoint from)
        {
            data = null; from = server;
            while (inner.TryReceive(out var raw, out var sender))
            {
                if (!sender.Equals(server) || raw.Length < 5) continue;
                data = raw;
                return true;
            }
            return false;
        }

        public void Dispose() => inner.Dispose();
    }
}
