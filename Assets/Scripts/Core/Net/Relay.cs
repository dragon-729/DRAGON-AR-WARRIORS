using System;
using System.Collections.Generic;
using System.Net;
using System.Text;

namespace DAW.Core.Net
{
    /// <summary>Server side of online play: forwards packets between the two phones of one room.</summary>
    public sealed class Relay
    {
        class Room
        {
            public IPEndPoint Host, Guest;
            public double HostSeen = -1000, GuestSeen = -1000;
        }

        public const int MaxRooms = 500;
        public const double Expiry = 30;
        readonly Dictionary<string, Room> rooms = new Dictionary<string, Room>();
        readonly IPacketTransport transport;

        public Relay(IPacketTransport transport) { this.transport = transport; }

        public int RoomCount => rooms.Count;

        public void Update(double now)
        {
            while (transport.TryReceive(out var data, out var from)) Forward(data, from, now);
            var dead = new List<string>();
            foreach (var pair in rooms)
                if (now - Math.Max(pair.Value.HostSeen, pair.Value.GuestSeen) > Expiry) dead.Add(pair.Key);
            foreach (var key in dead) rooms.Remove(key);
        }

        void Forward(byte[] data, IPEndPoint from, double now)
        {
            if (data.Length < RelayTransport.HeaderSize + 5 || data.Length > RelayTransport.HeaderSize + Wire.MaxPacket) return;
            if (data[0] != 'D' || data[1] != 'R' || data[2] > 1) return;
            bool fromHost = data[2] == 0;
            string code = Encoding.ASCII.GetString(data, 3, 6);
            var packet = new byte[data.Length - RelayTransport.HeaderSize];
            Array.Copy(data, RelayTransport.HeaderSize, packet, 0, packet.Length);
            if (!Wire.TryOpen(packet, out _, out _)) return;

            if (!rooms.TryGetValue(code, out var room))
            {
                if (!fromHost || rooms.Count >= MaxRooms) return;   // only a host opens a room
                rooms[code] = room = new Room();
            }

            if (fromHost)
            {
                // A second phone cannot take over a live room.
                if (room.Host != null && !room.Host.Equals(from) && now - room.HostSeen < 5) return;
                room.Host = from; room.HostSeen = now;
                if (room.Guest != null) transport.Send(packet, room.Guest);
            }
            else
            {
                if (room.Guest != null && !room.Guest.Equals(from) && now - room.GuestSeen < 5) return;
                room.Guest = from; room.GuestSeen = now;
                if (room.Host != null) transport.Send(packet, room.Host);
            }
        }
    }
}
