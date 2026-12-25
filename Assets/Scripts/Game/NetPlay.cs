using System;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using DAW.Core;
using DAW.Core.Net;
using UnityEngine;

namespace DAW.Game
{
    /// <summary>
    /// The Unity side of friend mode: exactly one of Host or Guest is set. Also holds the Android
    /// Wi-Fi multicast lock, without which many phones drop the room search packets.
    /// </summary>
    public sealed class NetPlay : IDisposable
    {
        public HostSession Host { get; private set; }
        public ClientSession Guest { get; private set; }
        public bool Online { get; private set; }

        AndroidJavaObject multicastLock;

        public Match Match => Host != null ? Host.Match : Guest.Match;
        public int LocalIndex => Host != null ? 0 : 1;
        public float Ping => Host != null ? Host.PingMs : Guest.PingMs;
        public bool Interrupted => Host != null ? Host.State == HostState.PeerLost : Guest.State == ClientState.Reconnecting;

        /// <summary>Null when the room cannot be opened (port busy or bad server address).</summary>
        public static NetPlay CreateHost(bool online, int character)
        {
            try
            {
                var net = new NetPlay { Online = online };
                string name = DeviceName();
                if (online)
                {
                    if (!TryResolve(Settings.Relay, out var server)) return null;
                    string code = HostSession.NewCode();
                    net.Host = new HostSession(new RelayTransport(new UdpTransport(), server, code, true), name, character, code);
                }
                else net.Host = new HostSession(new UdpTransport(Wire.Port), name, character);
                net.LockWifi();
                return net;
            }
            catch (SocketException) { return null; }
        }

        /// <summary>A guest that is searching the local network.</summary>
        public static NetPlay Search(int character)
        {
            try
            {
                var net = new NetPlay { Guest = new ClientSession(new UdpTransport(), DeviceName(), character) };
                net.LockWifi();
                return net;
            }
            catch (SocketException) { return null; }
        }

        /// <summary>A guest that joins by room code through the relay server.</summary>
        public static NetPlay JoinOnline(string code, int character)
        {
            if (!TryResolve(Settings.Relay, out var server)) return null;
            try
            {
                code = (code ?? "").Trim().ToUpperInvariant();
                var transport = new RelayTransport(new UdpTransport(), server, code, false);
                var net = new NetPlay { Online = true, Guest = new ClientSession(transport, DeviceName(), character) };
                net.Guest.Join(server, code);
                return net;
            }
            catch (SocketException) { return null; }
        }

        /// <summary>Accepts "1.2.3.4", "1.2.3.4:47778" or a host name.</summary>
        public static bool TryResolve(string text, out IPEndPoint endpoint, int defaultPort = Wire.RelayPort)
        {
            endpoint = null;
            text = (text ?? "").Trim();
            if (text.Length == 0) return false;
            int port = defaultPort;
            int colon = text.LastIndexOf(':');
            if (colon > 0)
            {
                if (!int.TryParse(text.Substring(colon + 1), out port) || port < 1 || port > 65535) return false;
                text = text.Substring(0, colon);
            }
            if (!IPAddress.TryParse(text, out var address))
            {
                try { address = Dns.GetHostAddresses(text).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork); }
                catch (SocketException) { return false; }
                catch (ArgumentException) { return false; }
            }
            if (address == null || address.AddressFamily != AddressFamily.InterNetwork) return false;
            endpoint = new IPEndPoint(address, port);
            return true;
        }

        public static string MyAddresses()
        {
            var list = UdpTransport.LocalAddresses().Select(a => a.address.ToString()).Distinct().Take(3).ToArray();
            return list.Length == 0 ? "-" : string.Join("   ", list);
        }

        static string DeviceName()
        {
            var name = SystemInfo.deviceModel;
            if (string.IsNullOrEmpty(name)) name = "Player";
            return name.Length > 16 ? name.Substring(0, 16) : name;
        }

        public void Update(float dt, InputState local)
        {
            Host?.Update(dt, local);
            Guest?.Update(dt, local);
        }

        public void RequestRematch()
        {
            Host?.RequestRematch();
            Guest?.RequestRematch();
        }

        void LockWifi()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
                using var context = activity.Call<AndroidJavaObject>("getApplicationContext");
                using var wifi = context.Call<AndroidJavaObject>("getSystemService", "wifi");
                multicastLock = wifi.Call<AndroidJavaObject>("createMulticastLock", "dragonar");
                multicastLock.Call("acquire");
            }
            catch (AndroidJavaException e) { Debug.LogWarning("Multicast lock: " + e.Message); }
#endif
        }

        public void Dispose()
        {
            Host?.Dispose();
            Guest?.Dispose();
            if (multicastLock != null)
            {
                try { multicastLock.Call("release"); }
                catch (AndroidJavaException) { }
                multicastLock.Dispose();
                multicastLock = null;
            }
        }
    }
}
