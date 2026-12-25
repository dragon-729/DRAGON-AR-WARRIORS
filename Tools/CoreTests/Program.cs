using System;
using DAW.Core;

static partial class Program
{
    static int failed, passed;

    static void Check(bool ok, string what)
    {
        if (ok) passed++; else failed++;
        Console.WriteLine((ok ? "  ok    " : "  FAIL  ") + what);
    }

    static Match Ready()
    {
        var m = new Match(0, 1);
        var a = new InputState();
        var b = new InputState();
        while (m.Phase == MatchPhase.Countdown) m.Step(a, b);
        return m;
    }

    static void Run(Match m, InputState a, InputState b, float seconds)
    {
        for (int i = 0; i < seconds * Rules.TickRate; i++) m.Step(a, b);
    }

    static void Face(Match m, float distance)
    {
        m.Fighters[0].Position = new Vec3(0, 0, 0);
        m.Fighters[1].Position = new Vec3(0, 0, distance);
        m.Fighters[0].Yaw = 0;
        m.Fighters[1].Yaw = 180;
    }

    static int Main()
    {
        InputState a, b;
        Match m;

        Console.WriteLine("Flight");
        foreach (var (name, move, vertical) in new (string, Vec3, float)[]
        {
            ("forward", new Vec3(0, 0, 1), 0), ("backward", new Vec3(0, 0, -1), 0), ("left", new Vec3(-1, 0, 0), 0),
            ("right", new Vec3(1, 0, 0), 0), ("up", Vec3.Zero, 1), ("diagonal up-right", new Vec3(1, 0, 1), 1),
        })
        {
            m = Ready(); a = new InputState(); b = new InputState();
            a.Trigger(Press.ToggleFlight); Run(m, a, b, .5f);
            var start = m.Fighters[0].Position;
            a.Move = move.ClampLength(1); a.Vertical = vertical; Run(m, a, b, .5f);
            var d = m.Fighters[0].Position - start;
            bool ok = (move.x == 0 || d.x * move.x > .3f) && (move.z == 0 || d.z * move.z > .3f) && (vertical == 0 || d.y * vertical > .3f);
            Check(ok, "flies " + name + " " + d);
        }

        m = Ready(); a = new InputState(); b = new InputState();
        a.Trigger(Press.ToggleFlight); a.Vertical = 1; Run(m, a, b, .6f);
        a.Vertical = 0; Run(m, a, b, .5f);
        float h = m.Fighters[0].Position.y;
        Run(m, a, b, 2f);
        Check(h > .8f && Math.Abs(m.Fighters[0].Position.y - h) < .01f, "hovers without falling");
        a.Vertical = -1; Run(m, a, b, 3f);
        Check(m.Fighters[0].Grounded, "descends to the floor");
        a.Vertical = 1; Run(m, a, b, 5f);
        Check(m.Fighters[0].Position.y <= Rules.ArenaCeiling + .001f, "stops at the arena ceiling");
        a.Vertical = 0; a.Trigger(Press.ToggleFlight); Run(m, a, b, 3f);
        Check(!m.Fighters[0].Flying && m.Fighters[0].Grounded, "falls and lands when flight is switched off");

        m = Ready(); a = new InputState(); b = new InputState();
        a.Move = new Vec3(1, 0, 0); m.Step(a, b);
        Check(m.Fighters[0].Velocity.Length < Rules.WalkSpeed * .5f, "accelerates gradually");

        m = Ready(); a = new InputState(); b = new InputState();
        a.TapTo(new Vec3(3, 2, -2)); Run(m, a, b, 3f);
        Check(Vec3.Distance(m.Fighters[0].Position, new Vec3(3, 2, -2)) < .2f && !m.Fighters[0].HasDestination, "tap-to-move arrives and stops");
        a.TapTo(new Vec3(-3, 2, -2)); Run(m, a, b, .2f); a.Trigger(Press.CancelTap); m.Step(a, b);
        Check(!m.Fighters[0].HasDestination, "tap destination can be cancelled");
        a.TapTo(new Vec3(100, 100, 0)); Run(m, a, b, 6f);
        Check(m.Fighters[0].Position.Flat.Length <= Rules.ArenaRadius + .001f, "stays inside the arena");

        float Distance(bool boost)
        {
            var mm = Ready(); var ia = new InputState(); var ib = new InputState();
            ia.Move = new Vec3(1, 0, 0); if (boost) { mm.Step(ia, ib); ia.Trigger(Press.Boost); }
            Run(mm, ia, ib, 1f);
            return mm.Fighters[0].Position.x;
        }
        Check(Distance(true) > Distance(false) * 1.5f, "boost is faster");

        Console.WriteLine("Combat");
        m = Ready(); a = new InputState(); b = new InputState(); Face(m, 1f);
        a.Trigger(Press.Punch); Run(m, a, b, .6f);
        Check(m.Fighters[1].Health < 100 && m.Fighters[1].Health > 90, "punch removes a little HP: " + m.Fighters[1].Health);

        m = Ready(); a = new InputState(); b = new InputState(); Face(m, 1f);
        a.Trigger(Press.Kick); Run(m, a, b, .7f);
        Check(m.Fighters[1].Health < 100, "kick removes HP");

        m = Ready(); a = new InputState(); b = new InputState(); Face(m, 4f);
        a.Trigger(Press.Punch); Run(m, a, b, .6f);
        Check(m.Fighters[1].Health == 100, "punch misses from far away");

        m = Ready(); a = new InputState(); b = new InputState(); Face(m, 1f);
        b.Held = Held.Block; Run(m, a, b, .5f);
        a.Trigger(Press.Punch); Run(m, a, b, .6f);
        Check(m.Fighters[1].Health > 98.5f, "block reduces damage: " + m.Fighters[1].Health);

        m = Ready(); a = new InputState(); b = new InputState(); Face(m, 1f);
        a.Trigger(Press.Punch); Run(m, a, b, .02f); b.Trigger(Press.Dodge); Run(m, a, b, .6f);
        Check(m.Fighters[1].Health == 100, "dodge avoids the hit");

        m = Ready(); a = new InputState(); b = new InputState(); Face(m, 1f);
        int combo = 0;
        for (int i = 0; i < 3; i++) { a.Trigger(Press.Punch); Run(m, a, b, .24f); combo = Math.Max(combo, m.Fighters[0].Combo); }
        Run(m, a, b, .5f);
        Check(combo >= 2, "buffered presses chain into a combo: " + combo);

        m = Ready(); a = new InputState(); b = new InputState(); Face(m, 1f);
        m.Fighters[0].Flying = m.Fighters[1].Flying = true;
        m.Fighters[0].Position.y = m.Fighters[1].Position.y = 2f;
        a.Trigger(Press.Kick); Run(m, a, b, .7f);
        Check(m.Fighters[1].Health < 100, "kick connects in mid-air");

        m = Ready(); a = new InputState(); b = new InputState(); Face(m, 4f);
        a.Trigger(Press.Beam); Run(m, a, b, 1.8f);
        Check(m.Fighters[1].Health == 100, "beam needs enough energy");
        a.Held = Held.Charge; Run(m, a, b, 2f); a.Held = Held.None;
        Check(m.Fighters[0].Energy > 80, "holding charge fills energy");
        a.Trigger(Press.Beam); Run(m, a, b, 1.8f);
        float taken = 100 - m.Fighters[1].Health;
        Check(taken > 15 && taken <= 22f / Characters.Get(1).DefenseFactor + .01f, "beam deals its damage once: " + taken);

        m = Ready(); a = new InputState(); b = new InputState(); Face(m, 1f);
        m.Fighters[1].Health = 2;
        a.Trigger(Press.Punch); Run(m, a, b, 1f);
        Check(m.Phase == MatchPhase.Over && m.Winner == 0 && m.Fighters[1].Action == ActionState.Defeat, "knock out ends the match");

        Console.WriteLine("Bot");
        foreach (Difficulty d in Enum.GetValues(typeof(Difficulty)))
        {
            float dealt = 0; bool flew = false, inside = true;
            for (int seed = 1; seed <= 5; seed++)
            {
                m = Ready(); a = new InputState();
                var bot = new BotAI(1, d, seed);
                for (int i = 0; i < 40 * 60 && m.Phase == MatchPhase.Fighting; i++)
                {
                    m.Step(a, bot.Think(m, Rules.Tick));
                    flew |= m.Fighters[1].Flying;
                    inside &= m.Fighters[1].Position.Flat.Length <= Rules.ArenaRadius + .001f && m.Fighters[1].Position.y >= -.001f;
                }
                dealt += 100 - m.Fighters[0].Health;
            }
            Check(dealt > 50 && inside, $"{d} bot attacks a standing player: average damage {dealt / 5:0}{(flew ? ", uses flight" : "")}");
        }

        float Versus(Difficulty d1, Difficulty d2)
        {
            float wins = 0;
            for (int seed = 1; seed <= 30; seed++)
            {
                var mm = Ready();
                bool swap = seed % 2 == 0;
                var x = new BotAI(0, swap ? d2 : d1, seed);
                var y = new BotAI(1, swap ? d1 : d2, seed + 1000);
                for (int i = 0; i < 130 * 60 && mm.Phase == MatchPhase.Fighting; i++)
                    mm.Step(x.Think(mm, Rules.Tick), y.Think(mm, Rules.Tick));
                int strong = swap ? 1 : 0;
                wins += mm.Winner == strong ? 1 : mm.Winner < 0 ? .5f : 0;
            }
            return wins / 30;
        }
        float rate = Versus(Difficulty.Hard, Difficulty.Easy);
        Check(rate > .6f, $"Hard beats Easy more often than not: {rate:P0}");

        Extras();
        Network();

        Console.WriteLine($"\n{passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }
}
