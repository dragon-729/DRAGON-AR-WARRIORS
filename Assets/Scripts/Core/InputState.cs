using System;

namespace DAW.Core
{
    /// <summary>One-shot actions. They are sent as counters so a lost UDP packet cannot lose a button press.</summary>
    public enum Press : byte
    {
        Punch, Kick, Dodge, Dash, Boost, ToggleFlight, Blast, ChargedBlast,
        Beam, Wave, Shockwave, Ultimate, Aura, Tap, CancelTap,
        Count
    }

    [Flags]
    public enum Held : byte { None = 0, Block = 1, Charge = 2, Shield = 4, FreeLook = 8 }

    /// <summary>Everything a player (or the bot) can tell the simulation.</summary>
    public class InputState
    {
        public Vec3 Move;          // arena space, x/z, length <= 1
        public float Vertical;     // -1 .. 1
        public Held Held;
        public Vec3 TapTarget;     // arena space destination
        public readonly byte[] Presses = new byte[(int)Press.Count];

        public void Trigger(Press p) { unchecked { Presses[(int)p]++; } }

        public void TapTo(Vec3 target)
        {
            TapTarget = target;
            Trigger(Press.Tap);
        }

        public void CopyFrom(InputState o)
        {
            Move = o.Move; Vertical = o.Vertical; Held = o.Held; TapTarget = o.TapTarget;
            Array.Copy(o.Presses, Presses, Presses.Length);
        }
    }
}
