using System;
using System.Collections.Generic;
using System.IO;
using System.Net;

namespace DAW.Core.Net
{
    public enum ClientState { Searching, Joining, Lobby, Playing, Reconnecting, Failed, Closed }

    public class RoomInfo
    {
        public string Code, Host;
        public bool Open;
        public IPEndPoint Address;
        public float Seen;
    }

    /// <summary>The phone that joins a room. It sends its buttons and draws what the host reports.</summary>
    public sealed class ClientSession : IDisposable
    {
        public ClientState State { get; private set; } = ClientState.Searching;
        public string Error { get; private set; }
        public readonly List<RoomInfo> Rooms = new List<RoomInfo>();
        /// <summary>Smoothed copy of the host's fight, ready to draw. Null while in the lobby.</summary>
        public Match Match { get; private set; }
        public string HostName { get; private set; }
        public int Character { get; set; }
        public int HostCharacter { get; private set; }
        public bool Ready { get; set; }
        public bool HostWantsRematch { get; private set; }
        public bool WantsRematch { get; private set; }
        public float PingMs { get; private set; }
        public float ArenaRadius { get; private set; } = Rules.ArenaRadius;

        readonly IPacketTransport transport;
        readonly string name;
        readonly int discoveryPort;
        IPEndPoint host;
        string code;
        int token;
        uint sequence;
        float clock, silence, sendTimer, waited;
        float hostStamp, hostStampAt;
        int newestTick, matchNumber, endedMatch;
        // Positions of the last two snapshots, for smooth drawing between them.
        readonly Vec3[] from = new Vec3[2], to = new Vec3[2];
        readonly float[] fromYaw = new float[2], toYaw = new float[2];
        float blend = 1, interval = 1f / 30f, lastSnapshotAt;

        public ClientSession(IPacketTransport transport, string name, int character, int discoveryPort = Wire.Port)
        {
            this.transport = transport;
            this.name = name;
            this.discoveryPort = discoveryPort;
            Character = character;
        }

        public void Join(IPEndPoint address, string roomCode)
        {
            host = address;
            code = (roomCode ?? "").Trim().ToUpperInvariant();
            token = 0;
            Error = null;
            waited = 0;
            sendTimer = 0;
            State = ClientState.Joining;
        }

        public void RequestRematch()
        {
            if (Match != null && Match.Phase == MatchPhase.Over) WantsRematch = true;
        }

        public void Update(float dt, InputState local)
        {
            if (State == ClientState.Closed || State == ClientState.Failed) return;
            clock += dt;
            silence += dt;
            sendTimer -= dt;
            while (transport.TryReceive(out var data, out var sender)) Handle(data, sender);

            switch (State)
            {
                case ClientState.Searching:
                    if (sendTimer <= 0)
                    {
                        sendTimer = 1f;
                        var probe = Wire.Pack(Msg.Discover);
                        foreach (var address in UdpTransport.BroadcastAddresses())
                            transport.Send(probe, new IPEndPoint(address, discoveryPort));
                    }
                    Rooms.RemoveAll(room => clock - room.Seen > 4f);
                    break;

                case ClientState.Joining:
                    waited += dt;
                    if (waited > 6f) { Fail("timeout"); return; }
                    if (sendTimer <= 0) { sendTimer = 0.5f; SendJoin(); }
                    break;

                case ClientState.Lobby:
                case ClientState.Playing:
                    if (silence > HostSession.SilenceLimit)
                    {
                        State = ClientState.Reconnecting;
                        waited = 0;
                        return;
                    }
                    if (sendTimer <= 0) { sendTimer = State == ClientState.Playing ? 1f / 60f : 0.1f; SendInput(local); }
                    Smooth(dt);
                    break;

                case ClientState.Reconnecting:
                    waited += dt;
                    if (waited > HostSession.ReconnectLimit) { Fail("lost"); return; }
                    if (sendTimer <= 0) { sendTimer = 0.5f; SendJoin(); }
                    break;
            }
        }

        void Fail(string why)
        {
            Error = why;
            State = ClientState.Failed;
        }

        void SendJoin() => transport.Send(Wire.Pack(Msg.Join, w =>
        {
            w.Write(code);
            w.Write(name);
            w.Write((byte)Character);
            w.Write(token);
        }), host);

        void SendInput(InputState local) => transport.Send(Wire.Pack(Msg.Input, w =>
        {
            w.Write(token);
            w.Write(++sequence);
            w.Write(hostStamp);
            w.Write(hostStamp > 0 ? clock - hostStampAt : 0f);
            w.Write((byte)Character);
            w.Write(Ready);
            w.Write(WantsRematch);
            Wire.WriteInput(w, local);
        }), host);

        void Handle(byte[] data, IPEndPoint sender)
        {
            if (!Wire.TryOpen(data, out var type, out var r)) return;
            try
            {
                if (type == Msg.Announce)
                {
                    var roomCode = r.ReadName();
                    var hostName = r.ReadName();
                    bool open = r.ReadBoolean();
                    var room = Rooms.Find(x => x.Code == roomCode);
                    if (room == null && Rooms.Count < 8) Rooms.Add(room = new RoomInfo { Code = roomCode });
                    if (room == null) return;
                    room.Host = hostName; room.Open = open; room.Address = sender; room.Seen = clock;
                    return;
                }
                if (host == null || !sender.Equals(host)) return;

                switch (type)
                {
                    case Msg.Welcome:
                        token = r.ReadInt32();
                        HostName = r.ReadName();
                        silence = 0;
                        if (State == ClientState.Joining || State == ClientState.Reconnecting)
                            State = Match != null ? ClientState.Playing : ClientState.Lobby;
                        break;

                    case Msg.Reject:
                        if (State == ClientState.Joining || State == ClientState.Reconnecting) Fail(r.ReadName());
                        break;

                    case Msg.Lobby:
                    {
                        silence = 0;
                        hostStamp = r.ReadFinite();
                        hostStampAt = clock;
                        var state = (HostState)r.ReadByte();
                        HostCharacter = r.ReadByte() % Characters.All.Length;
                        r.ReadByte();
                        r.ReadBoolean();
                        HostWantsRematch = r.ReadBoolean();
                        ArenaRadius = r.ReadFinite();
                        PingMs = r.ReadFinite();
                        int current = r.ReadInt32();
                        // An old, delayed lobby packet must not throw us out of a newer match.
                        if (state == HostState.Lobby && State == ClientState.Playing && current >= matchNumber)
                        {
                            endedMatch = current;
                            State = ClientState.Lobby;
                            Match = null;
                            Ready = false;
                        }
                        break;
                    }

                    case Msg.Snapshot:
                    {
                        if (State == ClientState.Joining) return;
                        silence = 0;
                        int number = r.ReadInt32();
                        int tick = r.ReadInt32();
                        if (number <= endedMatch) return;                                             // that match is over
                        if (Match != null && (number < matchNumber || tick <= newestTick)) return;   // late packet
                        newestTick = tick;
                        bool first = Match == null || number != matchNumber;
                        if (first)
                        {
                            matchNumber = number;
                            Match = new Match(HostCharacter, Character);
                            WantsRematch = false;
                            Ready = false;
                        }
                        var before = new[] { Match.Fighters[0].Position, Match.Fighters[1].Position };
                        var beforeYaw = new[] { Match.Fighters[0].Yaw, Match.Fighters[1].Yaw };
                        Match.ReadSnapshot(r);
                        for (int i = 0; i < 2; i++)
                        {
                            to[i] = Match.Fighters[i].Position;
                            toYaw[i] = Match.Fighters[i].Yaw;
                            from[i] = first ? to[i] : before[i];
                            fromYaw[i] = first ? toYaw[i] : beforeYaw[i];
                            Match.Fighters[i].Position = from[i];
                            Match.Fighters[i].Yaw = fromYaw[i];
                        }
                        interval = MathD.Clamp(clock - lastSnapshotAt, 1f / 60f, 0.1f);
                        lastSnapshotAt = clock;
                        blend = 0;
                        State = ClientState.Playing;
                        break;
                    }

                    case Msg.Bye:
                        if (r.ReadInt32() == token) Fail("closed");
                        break;
                }
            }
            catch (IOException) { }
            catch (InvalidDataException) { }
        }

        void Smooth(float dt)
        {
            if (Match == null) return;
            blend = Math.Min(1f, blend + dt / interval);
            for (int i = 0; i < 2; i++)
            {
                Match.Fighters[i].Position = Vec3.Lerp(from[i], to[i], blend);
                Match.Fighters[i].Yaw = fromYaw[i] + MathD.DeltaAngle(fromYaw[i], toYaw[i]) * blend;
            }
        }

        public void Dispose()
        {
            if (State == ClientState.Closed) return;
            if (host != null && token != 0) transport.Send(Wire.Pack(Msg.Bye, w => w.Write(token)), host);
            State = ClientState.Closed;
            transport.Dispose();
        }
    }
}
