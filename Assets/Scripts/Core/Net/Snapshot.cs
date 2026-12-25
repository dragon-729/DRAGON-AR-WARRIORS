using System;
using System.IO;

namespace DAW.Core
{
    using DAW.Core.Net;

    /// <summary>The host writes the whole fight into a packet; the guest reads it back into its own copy.</summary>
    public partial class Match
    {
        const int MaxSentShots = 12, MaxSentEvents = 10;

        public void WriteSnapshot(BinaryWriter w)
        {
            w.Write((byte)Phase);
            w.Write(Countdown);
            w.Write(TimeLeft);
            w.Write((sbyte)Winner);
            w.Write(ArenaRadius);
            w.Write(Clashing);
            w.Write(ClashBalance);
            w.Write(ClashTime);

            for (int i = 0; i < 2; i++)
            {
                var f = Fighters[i];
                w.Write((byte)f.Character);
                w.Write(f.Position);
                w.Write(f.Velocity);
                w.Write(f.Yaw);
                w.Write(f.Health);
                w.Write(f.Energy);
                w.Write(f.Flying);
                w.Write((byte)f.Action);
                w.Write(f.ActionTime);
                w.Write((byte)f.Attack);
                w.Write(f.AerialAttack);
                w.Write(f.BoostTime);
                w.Write(f.BoostCooldown);
                w.Write(f.AuraTime);
                w.Write((ushort)f.Combo);
                w.Write(f.HasDestination);
                w.Write(f.Destination);
                w.Write(rt[i].BeamDirection);
                for (var a = AttackId.EnergyBall; a < AttackId.Count; a++) w.Write(Math.Max(0, rt[i].Cooldowns[(int)a]));
            }

            int shots = Math.Min(Projectiles.Count, MaxSentShots);
            w.Write((byte)shots);
            for (int k = Projectiles.Count - shots; k < Projectiles.Count; k++)
            {
                var p = Projectiles[k];
                w.Write(p.Id);
                w.Write(p.Owner);
                w.Write((byte)p.Attack);
                w.Write(p.Position);
                w.Write(p.Velocity);
            }

            int events = Math.Min(Events.Count, MaxSentEvents);
            w.Write((byte)events);
            for (int k = Events.Count - events; k < Events.Count; k++)
            {
                var e = Events[k];
                w.Write(e.Sequence);
                w.Write((byte)e.Type);
                w.Write(e.Actor);
                w.Write((byte)e.Attack);
                w.Write(e.Position);
                w.Write(e.Value);
            }
        }

        /// <summary>Replaces this match's state with the host's. Events are appended once each.</summary>
        public void ReadSnapshot(BinaryReader r)
        {
            Phase = (MatchPhase)r.ReadByte();
            Countdown = r.ReadFinite();
            TimeLeft = r.ReadFinite();
            Winner = r.ReadSByte();
            ArenaRadius = r.ReadFinite();
            Clashing = r.ReadBoolean();
            ClashBalance = r.ReadFinite();
            ClashTime = r.ReadFinite();

            for (int i = 0; i < 2; i++)
            {
                var f = Fighters[i];
                f.Character = r.ReadByte();
                f.Position = r.ReadVec();
                f.Velocity = r.ReadVec();
                f.Yaw = r.ReadFinite();
                f.Health = r.ReadFinite();
                f.Energy = r.ReadFinite();
                f.Flying = r.ReadBoolean();
                f.Action = (ActionState)r.ReadByte();
                f.ActionTime = r.ReadFinite();
                var attack = (AttackId)r.ReadByte();
                f.Attack = attack < AttackId.Count ? attack : AttackId.None;
                f.AerialAttack = r.ReadBoolean();
                f.BoostTime = r.ReadFinite();
                f.BoostCooldown = r.ReadFinite();
                f.AuraTime = r.ReadFinite();
                f.Combo = r.ReadUInt16();
                f.HasDestination = r.ReadBoolean();
                f.Destination = r.ReadVec();
                rt[i].BeamDirection = r.ReadVec();
                for (var a = AttackId.EnergyBall; a < AttackId.Count; a++) rt[i].Cooldowns[(int)a] = r.ReadFinite();
            }

            Projectiles.Clear();
            int shots = r.ReadByte();
            for (int k = 0; k < shots; k++)
            {
                var p = new Projectile { Id = r.ReadInt32(), Owner = (byte)(r.ReadByte() & 1), Attack = (AttackId)r.ReadByte() };
                p.Position = r.ReadVec();
                p.Velocity = r.ReadVec();
                if (p.Attack < AttackId.Count) Projectiles.Add(p);
            }

            int events = r.ReadByte();
            for (int k = 0; k < events; k++)
            {
                var e = new GameEvent
                {
                    Sequence = r.ReadInt32(), Type = (EventType)r.ReadByte(), Actor = (byte)(r.ReadByte() & 1),
                    Attack = (AttackId)r.ReadByte()
                };
                e.Position = r.ReadVec();
                e.Value = r.ReadFinite();
                if (e.Sequence <= eventSequence) continue;
                eventSequence = e.Sequence;
                Events.Add(e);
                if (Events.Count > 24) Events.RemoveAt(0);
            }
        }
    }
}
