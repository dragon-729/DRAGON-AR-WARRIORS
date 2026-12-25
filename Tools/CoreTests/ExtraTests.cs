using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using DAW.Core;
using DAW.Core.Net;

static partial class Program
{
    static bool Saw(Match m, DAW.Core.EventType t) => m.Events.Any(e => e.Type == t);

    static void Extras()
    {
        Console.WriteLine("Extras");
        var m = Ready(); var a = new InputState(); var b = new InputState();
        Run(m, a, b, .1f);
        Face(m, 5);
        m.Fighters[0].Energy = m.Fighters[1].Energy = 100;
        a.Trigger(Press.Beam); b.Trigger(Press.Beam);
        for (int i = 0; i < 90 && !m.Clashing; i++) m.Step(a, b);
        Check(m.Clashing && Saw(m, DAW.Core.EventType.Clash), "two beams meet and clash");
        float h1 = m.Fighters[1].Health;
        for (int i = 0; i < 200 && m.Clashing; i++) { if (i % 4 == 0) a.Trigger(Press.Punch); m.Step(a, b); }
        Check(!m.Clashing && m.Fighters[1].Health < h1 && m.Fighters[0].Health == 100, "the player who mashes wins the clash");

        m = Ready(); a = new InputState(); b = new InputState();
        Run(m, a, b, .1f); Face(m, 8);
        a.Trigger(Press.Blast); b.Trigger(Press.Blast);
        Run(m, a, b, .9f);
        Check(m.Projectiles.Count == 0 && m.Fighters[0].Health == 100 && m.Fighters[1].Health == 100, "opposing energy balls destroy each other");

        foreach (var (press, name) in new[] { (Press.ChargedBlast, "charged blast"), (Press.Wave, "energy wave"),
                     (Press.Shockwave, "shockwave"), (Press.Ultimate, "ultimate") })
        {
            m = Ready(); a = new InputState(); b = new InputState();
            Run(m, a, b, .1f); Face(m, 2f); m.Fighters[0].Energy = 100;
            a.Trigger(press); Run(m, a, b, 2.5f);
            Check(m.Fighters[1].Health < 100 && m.Fighters[0].Energy < 100, name + " damages and costs energy");
        }

        m = Ready(); a = new InputState(); b = new InputState();
        Run(m, a, b, .1f); Face(m, 2f); m.Fighters[0].Energy = 100;
        b.Held = Held.Shield; m.Fighters[1].Energy = 100; Run(m, a, b, .1f);
        a.Trigger(Press.Blast); Run(m, a, b, 1f);
        Check(m.Fighters[1].Health == 100 && m.Fighters[1].Energy < 95, "shield stops an energy ball");

        m = Ready(); a = new InputState(); b = new InputState();
        Run(m, a, b, .1f);
        a.Vertical = 1; Run(m, a, b, .1f); a.Vertical = 0; Run(m, a, b, 1.5f);
        Check(Saw(m, DAW.Core.EventType.TakeOff) && Saw(m, DAW.Core.EventType.Land), "jump raises take-off and landing events");

        m = Ready(); a = new InputState(); b = new InputState();
        m.ArenaRadius = 3; a.Move = new Vec3(1, 0, 0); Run(m, a, b, 3f);
        Check(m.Fighters[0].Position.Flat.Length <= 3.001f, "smaller arena keeps fighters inside");

        m = Ready(); a = new InputState(); b = new InputState();
        Run(m, a, b, .1f); Face(m, 1f);
        a.Trigger(Press.Dodge); Run(m, a, b, .25f);
        a.Trigger(Press.Punch); Run(m, a, b, .2f);
        Check(m.Fighters[0].Action == ActionState.Attack, "a punch pressed during a dodge is buffered");
    }

    /// <summary>Drops, delays and reorders packets like a bad Wi-Fi link.</summary>
    class BadLink : IPacketTransport
    {
        readonly IPacketTransport inner;
        readonly Random random;
        readonly List<(byte[], IPEndPoint, int)> held = new List<(byte[], IPEndPoint, int)>();
        public float Loss;
        public bool Dead;
        public BadLink(IPacketTransport inner, int seed) { this.inner = inner; random = new Random(seed); }
        public void Send(byte[] d, IPEndPoint to)
        {
            if (Dead || random.NextDouble() < Loss) return;
            if (Loss > 0 && random.NextDouble() < .1) { held.Add((d, to, 4)); return; }
            inner.Send(d, to);
        }
        public bool TryReceive(out byte[] d, out IPEndPoint from)
        {
            for (int i = held.Count - 1; i >= 0; i--)
            {
                var (bytes, to, n) = held[i];
                if (n <= 0) { inner.Send(bytes, to); held.RemoveAt(i); }
                else held[i] = (bytes, to, n - 1);
            }
            while (inner.TryReceive(out d, out from)) if (!Dead) return true;
            d = null; from = null;
            return false;
        }
        public void Dispose() => inner.Dispose();
    }

    static void Pump(HostSession h, ClientSession c, InputState hi, InputState ci, float seconds, Action extra = null)
    {
        for (int i = 0; i < seconds * 60; i++)
        {
            h.Update(Rules.Tick, hi);
            c.Update(Rules.Tick, ci);
            extra?.Invoke();
            Thread.Sleep(1);   // real sockets need a moment to deliver
        }
    }

    static void Network()
    {
        Console.WriteLine("Network (real UDP sockets on this computer)");
        var hostSocket = new UdpTransport(0);
        var clientSocket = new UdpTransport(0);
        var hostLink = new BadLink(hostSocket, 1);
        var clientLink = new BadLink(clientSocket, 2);
        var host = new HostSession(hostLink, "Asha", 0);
        var client = new ClientSession(clientLink, "Ravi", 1, hostSocket.LocalPort);
        var hi = new InputState(); var ci = new InputState();

        Pump(host, client, hi, ci, 1.5f);
        Check(client.Rooms.Count >= 1 && client.Rooms[0].Code == host.RoomCode, "room is found automatically by broadcast");

        var address = new IPEndPoint(IPAddress.Loopback, hostSocket.LocalPort);
        var wrong = new ClientSession(new UdpTransport(0), "X", 0);
        wrong.Join(address, "ZZZZZ");
        for (int i = 0; i < 40; i++) { host.Update(Rules.Tick, hi); wrong.Update(Rules.Tick, ci); Thread.Sleep(2); }
        Check(wrong.State == ClientState.Failed && wrong.Error == "code", "wrong room code is refused");
        wrong.Dispose();

        client.Join(address, host.RoomCode.ToLowerInvariant());
        Pump(host, client, hi, ci, .5f);
        Check(client.State == ClientState.Lobby && host.State == HostState.Lobby && host.GuestName == "Ravi", "guest joins the lobby");

        var third = new ClientSession(new UdpTransport(0), "Y", 0);
        third.Join(address, host.RoomCode);
        for (int i = 0; i < 40; i++) { host.Update(Rules.Tick, hi); third.Update(Rules.Tick, ci); Thread.Sleep(2); }
        Check(third.Error == "full", "a third phone is refused");
        third.Dispose();

        Check(!host.StartMatch(), "host cannot start before the guest is ready");
        client.Ready = true;
        Pump(host, client, hi, ci, .4f);
        Check(host.StartMatch(), "host starts when the guest is ready");

        hostLink.Loss = clientLink.Loss = .2f;
        Pump(host, client, hi, ci, 3.6f);
        Check(client.State == ClientState.Playing && client.Match.Phase == MatchPhase.Fighting, "both phones are fighting with 20% packet loss");

        var start = host.Match.Fighters[1].Position;
        ci.Trigger(Press.ToggleFlight); ci.Vertical = 1; ci.Move = new Vec3(1, 0, 0);
        Pump(host, client, hi, ci, .8f);
        ci.Vertical = 0; ci.Move = Vec3.Zero;
        Pump(host, client, hi, ci, .8f);
        var moved = host.Match.Fighters[1].Position - start;
        Check(moved.x > .5f && moved.y > .5f, "guest's flight is simulated on the host " + moved);
        Check(Vec3.Distance(client.Match.Fighters[1].Position, host.Match.Fighters[1].Position) < .25f, "guest screen shows the same position");

        hostLink.Loss = clientLink.Loss = 0;
        Face(host.Match, 1f);
        host.Match.Fighters[1].Position.y = 0; host.Match.Fighters[1].Flying = false;
        for (int i = 0; i < 3; i++) { ci.Trigger(Press.Punch); Pump(host, client, hi, ci, .45f); }
        Check(host.Match.Fighters[0].Health < 100 && Math.Abs(client.Match.Fighters[0].Health - host.Match.Fighters[0].Health) < .01f,
            $"guest's punches take the same HP on both phones ({host.Match.Fighters[0].Health:0})");
        Check(client.Match.Events.Count(e => e.Type == DAW.Core.EventType.Hit) == host.Match.Events.Count(e => e.Type == DAW.Core.EventType.Hit), "each hit event arrives exactly once");
        Check(host.PingMs >= 0 && host.PingMs < 200, $"ping is measured ({host.PingMs:0} ms)");

        clientLink.Dead = true;
        Pump(host, client, hi, ci, 3.6f);
        float time = host.Match.TimeLeft;
        Pump(host, client, hi, ci, .5f);
        Check(host.State == HostState.PeerLost && host.Match.TimeLeft == time && client.State == ClientState.Reconnecting, "a lost connection pauses the fight");
        clientLink.Dead = false;
        Pump(host, client, hi, ci, 1.5f);
        Check(host.State == HostState.Playing && client.State == ClientState.Playing, "the guest reconnects and the fight continues");

        host.Match.Fighters[0].Health = .5f; Face(host.Match, 1f);
        for (int i = 0; i < 4 && host.Match.Phase != MatchPhase.Over; i++) { ci.Trigger(Press.Punch); Pump(host, client, hi, ci, 1f); }
        Pump(host, client, hi, ci, .4f);
        Check(host.Match.Winner == 1 && client.Match.Winner == 1 && client.Match.Phase == MatchPhase.Over, "both phones agree on the winner");

        host.RequestRematch(); client.RequestRematch();
        Pump(host, client, hi, ci, .6f);
        Check(host.Match.Phase == MatchPhase.Countdown && client.Match.Phase == MatchPhase.Countdown && client.Match.Fighters[0].Health == 100, "rematch starts on both phones");
        ci.Trigger(Press.ToggleFlight);
        Pump(host, client, hi, ci, 3.5f);
        ci.Trigger(Press.Kick); Pump(host, client, hi, ci, .4f);
        Check(client.Match.Events.Any(e => e.Type == DAW.Core.EventType.Swing), "events keep arriving after a rematch");

        host.LeaveMatch();
        Pump(host, client, hi, ci, .8f);
        Check(host.State == HostState.Lobby && client.State == ClientState.Lobby && client.Match == null, "host returning to the lobby takes the guest too");
        client.Ready = true;
        Pump(host, client, hi, ci, .5f);
        Check(host.CanStart && host.StartMatch(), "a new match can start from the lobby");
        Pump(host, client, hi, ci, .5f);
        Check(client.State == ClientState.Playing && client.Match != null, "the guest enters the new match");

        client.Dispose();
        for (int i = 0; i < 20; i++) { host.Update(Rules.Tick, hi); Thread.Sleep(2); }
        Check(host.State == HostState.Waiting && host.Match == null, "leaving cleans up the room");
        host.Dispose();

        // Hostile input must not crash anything.
        var victim = new HostSession(new UdpTransport(0), "h", 0);
        var sender = new UdpTransport(0);
        var relaySocket = new UdpTransport(0);
        var random = new Random(5);
        var relay = new Relay(relaySocket);
        bool survived = true;
        try
        {
            for (int i = 0; i < 300; i++)
            {
                var junk = Wire.Pack((Msg)(i % 11), w => { var bytes = new byte[random.Next(0, 80)]; random.NextBytes(bytes); w.Write(bytes); });
                sender.Send(junk, new IPEndPoint(IPAddress.Loopback, ((UdpTransport)relaySocket).LocalPort));
                var direct = new ClientSession(sender, "j", 0);
                sender.Send(junk, new IPEndPoint(IPAddress.Loopback, 9));
                if (i % 20 == 0) { relay.Update(i); victim.Update(.016f, new InputState()); }
            }
        }
        catch (Exception e) { survived = false; Console.WriteLine(e); }
        Check(survived, "random packets are ignored");
        victim.Dispose(); sender.Dispose(); relaySocket.Dispose();

        // Online play through the relay.
        var server = new UdpTransport(0);
        var r = new Relay(server);
        var at = new IPEndPoint(IPAddress.Loopback, server.LocalPort);
        var code = HostSession.NewCode() .Substring(0, 5);
        var online = new HostSession(new RelayTransport(new UdpTransport(0), at, code, true), "Host", 1, code);
        var guest = new ClientSession(new RelayTransport(new UdpTransport(0), at, code, false), "Guest", 0);
        double now = 0;
        Action serve = () => r.Update(now += Rules.Tick);
        Pump(online, guest, hi, ci, .5f, serve);
        guest.Join(at, code);
        Pump(online, guest, hi, ci, .6f, serve);
        guest.Ready = true;
        Pump(online, guest, hi, ci, .4f, serve);
        bool started = online.StartMatch();
        Pump(online, guest, hi, ci, 3.6f, serve);
        Check(started && guest.State == ClientState.Playing && guest.Match.Phase == MatchPhase.Fighting, "online match works through the relay server");
        online.Dispose(); guest.Dispose(); server.Dispose();
    }
}
