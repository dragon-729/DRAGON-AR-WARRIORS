using System;
using System.IO;
using System.Net;

namespace DAW.Core.Net
{
    public enum HostState { Waiting, Lobby, Playing, PeerLost, Closed }

    /// <summary>
    /// The phone that creates the room. It alone runs the fight, so HP, damage and the result
    /// cannot differ between the two phones. The guest only sends button presses.
    /// </summary>
    public sealed class HostSession : IDisposable
    {
        public const float SilenceLimit = 3f, ReconnectLimit = 20f;

        public HostState State { get; private set; } = HostState.Waiting;
        public Match Match { get; private set; }
        public readonly InputState GuestInput = new InputState();
        public string RoomCode { get; }
        public string GuestName { get; private set; }
        public int Character { get; set; }
        public int GuestCharacter { get; private set; }
        public bool GuestReady { get; private set; }
        public bool GuestWantsRematch { get; private set; }
        public bool HostWantsRematch { get; private set; }
        public float PingMs { get; private set; }
        public float ArenaRadius { get; set; } = Rules.ArenaRadius;
        /// <summary>Seconds left for the guest to come back before the fight is forfeited.</summary>
        public float ReconnectLeft { get; private set; }

        readonly IPacketTransport transport;
        readonly string name;
        readonly Random random = new Random();
        IPEndPoint guest;
        int token;
        float silence, accumulator, sendTimer, clock;
        int ticks;
        uint lastInputSequence;
        int matchNumber;
        readonly bool relayed;

        public HostSession(IPacketTransport transport, string name, int character, string roomCode = null)
        {
            this.transport = transport;
            this.name = name;
            relayed = transport is RelayTransport;
            Character = character;
            RoomCode = roomCode ?? NewCode();
        }

        public static string NewCode()
        {
            const string letters = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";   // no I, O, 0, 1
            var random = new Random(Guid.NewGuid().GetHashCode());
            var c = new char[5];
            for (int i = 0; i < c.Length; i++) c[i] = letters[random.Next(letters.Length)];
            return new string(c);
        }

        public bool CanStart => State == HostState.Lobby && GuestReady;

        public bool StartMatch()
        {
            if (!CanStart) return false;
            Match = new Match(Character, GuestCharacter) { ArenaRadius = ArenaRadius };
            State = HostState.Playing;
            matchNumber++;
            GuestWantsRematch = HostWantsRematch = false;
            accumulator = 0;
            return true;
        }

        public void RequestRematch()
        {
            if (Match != null && Match.Phase == MatchPhase.Over) HostWantsRematch = true;
        }

        /// <summary>Back to the lobby after a match.</summary>
        public void LeaveMatch()
        {
            Match = null;
            GuestReady = false;
            if (State == HostState.Playing || State == HostState.PeerLost) State = guest != null ? HostState.Lobby : HostState.Waiting;
        }

        public void Update(float dt, InputState local)
        {
            if (State == HostState.Closed) return;
            clock += dt;
            silence += dt;
            while (transport.TryReceive(out var data, out var from)) Handle(data, from);

            if (guest != null && silence > SilenceLimit)
            {
                if (State == HostState.Playing && Match.Phase != MatchPhase.Over)
                {
                    State = HostState.PeerLost;
                    ReconnectLeft = ReconnectLimit;
                }
                else if (State != HostState.PeerLost) DropGuest();
            }

            if (State == HostState.PeerLost)
            {
                ReconnectLeft -= dt;
                if (ReconnectLeft <= 0) DropGuest();
                return;   // the fight is paused while the guest is away
            }

            if (State == HostState.Playing)
            {
                // Fixed ticks; never try to catch up more than a quarter of a second.
                accumulator = Math.Min(accumulator + dt, 0.25f);
                while (accumulator >= Rules.Tick)
                {
                    accumulator -= Rules.Tick;
                    Match.Step(local, GuestInput);
                    if (++ticks % 2 == 0) SendSnapshot();
                }
                if (Match.Phase == MatchPhase.Over && HostWantsRematch && GuestWantsRematch)
                {
                    State = HostState.Lobby;
                    GuestReady = true;
                    StartMatch();
                }
            }

            sendTimer -= dt;
            if (sendTimer <= 0)
            {
                sendTimer = 0.25f;
                if (guest != null) SendLobby();
                // Online rooms exist on the relay only while the host keeps talking to it.
                else if (relayed) transport.Send(Wire.Pack(Msg.Announce), null);
            }
        }

        void DropGuest()
        {
            guest = null;
            GuestName = null;
            GuestReady = false;
            Match = null;
            State = HostState.Waiting;
        }

        void Handle(byte[] data, IPEndPoint from)
        {
            if (!Wire.TryOpen(data, out var type, out var r)) return;
            try
            {
                switch (type)
                {
                    case Msg.Discover:
                        transport.Send(Wire.Pack(Msg.Announce, w =>
                        {
                            w.Write(RoomCode);
                            w.Write(name);
                            w.Write(guest == null);
                        }), from);
                        break;

                    case Msg.Join:
                    {
                        string code = r.ReadName();
                        string guestName = r.ReadName();
                        int character = r.ReadByte();
                        int theirToken = r.ReadInt32();
                        bool returning = guest != null && theirToken == token;
                        if (!returning)
                        {
                            if (!string.Equals(code, RoomCode, StringComparison.OrdinalIgnoreCase)) { Reject(from, "code"); return; }
                            if (guest != null && !guest.Equals(from)) { Reject(from, "full"); return; }
                            if (guest == null)
                            {
                                token = random.Next(1, int.MaxValue);
                                lastInputSequence = 0;
                                GuestInput.CopyFrom(new InputState());
                                State = HostState.Lobby;
                                GuestReady = false;
                            }
                        }
                        guest = from;
                        silence = 0;
                        GuestName = guestName;
                        if (State != HostState.Playing && State != HostState.PeerLost) GuestCharacter = character % Characters.All.Length;
                        if (State == HostState.PeerLost) State = HostState.Playing;
                        transport.Send(Wire.Pack(Msg.Welcome, w => { w.Write(token); w.Write(name); }), from);
                        SendLobby();
                        break;
                    }

                    case Msg.Input:
                    {
                        if (guest == null || r.ReadInt32() != token) return;
                        uint sequence = r.ReadUInt32();
                        float echo = r.ReadFinite();
                        float held = r.ReadFinite();
                        int character = r.ReadByte();
                        bool ready = r.ReadBoolean();
                        bool rematch = r.ReadBoolean();
                        guest = from;       // the address may change when a phone switches network
                        silence = 0;
                        if (State == HostState.PeerLost) State = HostState.Playing;
                        if (sequence <= lastInputSequence) return;   // late packet
                        lastInputSequence = sequence;
                        Wire.ReadInput(r, GuestInput);
                        if (State == HostState.Lobby)
                        {
                            GuestReady = ready;
                            GuestCharacter = character % Characters.All.Length;
                        }
                        GuestWantsRematch = rematch && Match != null && Match.Phase == MatchPhase.Over;
                        if (echo > 0) PingMs = Math.Max(0, (clock - echo - held) * 1000f);
                        break;
                    }

                    case Msg.Bye:
                        if (guest != null && r.ReadInt32() == token) DropGuest();
                        break;
                }
            }
            catch (IOException) { }   // damaged or hostile packet: ignore it
            catch (InvalidDataException) { }
        }

        void Reject(IPEndPoint to, string why) => transport.Send(Wire.Pack(Msg.Reject, w => w.Write(why)), to);

        void SendLobby()
        {
            transport.Send(Wire.Pack(Msg.Lobby, w =>
            {
                w.Write(clock);
                w.Write((byte)State);
                w.Write((byte)Character);
                w.Write((byte)GuestCharacter);
                w.Write(GuestReady);
                w.Write(HostWantsRematch);
                w.Write(ArenaRadius);
                w.Write(PingMs);
                w.Write(matchNumber);
            }), guest);
        }

        void SendSnapshot()
        {
            if (guest == null) return;
            transport.Send(Wire.Pack(Msg.Snapshot, w =>
            {
                w.Write(matchNumber);
                w.Write(ticks);
                Match.WriteSnapshot(w);
            }), guest);
        }

        public void Dispose()
        {
            if (State == HostState.Closed) return;
            if (guest != null) transport.Send(Wire.Pack(Msg.Bye, w => w.Write(token)), guest);
            State = HostState.Closed;
            transport.Dispose();
        }
    }
}
