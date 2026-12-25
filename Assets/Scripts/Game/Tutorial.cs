using System;
using DAW.Core;
using UnityEngine;
using UnityEngine.UI;

namespace DAW.Game
{
    /// <summary>A short practice round: the opponent stands still and each step waits for the real action.</summary>
    public class Tutorial
    {
        static readonly string[] Steps =
        {
            "tut_move", "tut_fly", "tut_tap", "tut_punch", "tut_kick", "tut_block", "tut_charge", "tut_ball", "tut_beam", "tut_done"
        };

        readonly GameObject root;
        readonly LocLabel text;
        readonly Action finished;
        int step, hits, lastEvent;
        float progress;
        Vec3 last;
        bool started;

        public Tutorial(Transform canvas, Action finished)
        {
            this.finished = finished;
            var box = UI.Rect("Tutorial", canvas, new Vector2(0.5f, 1), new Vector2(0, -195), new Vector2(1000, 150));
            root = box.gameObject;
            UI.Image(box, UI.Panel);
            text = LocLabel.Create(box, Steps[0], 38, new Vector2(0, 0.5f), new Vector2(20, 0), new Vector2(780, 140));
            UI.Button(box, "skip", new Vector2(1, 0.5f), new Vector2(-15, 0), new Vector2(170, 100), UI.Purple, finished, 30);
        }

        public void SetVisible(bool visible)
        {
            if (root != null) root.SetActive(visible);
        }

        public void Destroy() => UnityEngine.Object.Destroy(root);

        public void Update(Match match, float dt)
        {
            var me = match.Fighters[0];
            var dummy = match.Fighters[1];
            // Practice never ends: nobody is knocked out and the clock stands still.
            me.Health = dummy.Health = Rules.MaxHealth;
            match.TimeLeft = Rules.MatchSeconds;
            if (!started) { last = me.Position; started = true; }

            bool punched = false, kicked = false, ball = false, beam = false;
            foreach (var e in match.Events)
            {
                if (e.Sequence <= lastEvent) continue;
                lastEvent = e.Sequence;
                if (e.Actor != 0) continue;
                if (e.Type == DAW.Core.EventType.Hit)
                {
                    punched |= e.Attack == AttackId.LightPunch || e.Attack == AttackId.LightPunch2 || e.Attack == AttackId.HeavyPunch;
                    kicked |= e.Attack == AttackId.LeftKick || e.Attack == AttackId.RightKick || e.Attack == AttackId.HeavyKick;
                }
                if (e.Type == DAW.Core.EventType.Fire)
                {
                    ball |= e.Attack == AttackId.EnergyBall;
                    beam |= e.Attack == AttackId.EnergyBeam;
                }
            }

            float moved = (me.Position - last).Flat.Length;
            last = me.Position;
            bool done = false;
            switch (Steps[step])
            {
                case "tut_move": progress += moved; done = progress > 2f; break;
                case "tut_fly": done = me.Flying && me.Position.y > 0.8f; break;
                case "tut_tap": done = me.HasDestination; break;
                case "tut_punch": if (punched) hits++; done = hits >= 3; break;
                case "tut_kick": done = kicked; break;
                case "tut_block": if (me.Action == ActionState.Block) progress += dt; done = progress > 0.8f; break;
                case "tut_charge": done = me.Energy >= Rules.MaxEnergy - 1; break;
                case "tut_ball": done = ball; if (me.Energy < 15) me.Energy = Rules.MaxEnergy; break;
                case "tut_beam": done = beam; if (me.Energy < 35) me.Energy = Rules.MaxEnergy; break;
                case "tut_done":
                    progress += dt;
                    if (progress > 3f) finished();
                    return;
            }
            if (!done) return;
            step++;
            progress = 0;
            hits = 0;
            text.Set(Steps[step]);
            Audio.Play("click");
        }
    }
}
