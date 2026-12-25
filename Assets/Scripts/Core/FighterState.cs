namespace DAW.Core
{
    public enum ActionState : byte
    {
        Free, Attack, Block, Dodge, Dash, Charge, Shield, Hit, Knockdown, GetUp, Victory, Defeat
    }

    public class FighterState
    {
        public int Character;
        public Vec3 Position;      // feet position in arena space
        public Vec3 Velocity;
        public float Yaw;
        public float Health = Rules.MaxHealth;
        public float Energy = Rules.StartEnergy;
        public bool Flying;
        public ActionState Action;
        public float ActionTime;
        public AttackId Attack;
        public bool AerialAttack;
        public float BoostTime, BoostCooldown;
        public float AuraTime;
        public int Combo;
        public bool HasDestination;
        public Vec3 Destination;

        public CharacterDef Def => Characters.Get(Character);
        public bool Grounded => Position.y <= 0.01f;
        public bool Alive => Health > 0;
        public Vec3 Center => Position + new Vec3(0, Rules.BodyHeight * 0.55f, 0);
        public Vec3 Facing => MathD.FromYaw(Yaw);
    }

    /// <summary>Server-only bookkeeping that is never sent over the network.</summary>
    internal class FighterRuntime
    {
        public readonly float[] Cooldowns = new float[(int)AttackId.Count];
        public readonly byte[] SeenPresses = new byte[(int)Press.Count];
        public bool PressesPrimed;
        public float DodgeCooldown, DashCooldown;
        public float ComboTimer;
        public float StunTime;
        public float BlockAge;
        public float CounterTime;
        public float Invulnerable;
        public bool HitDone;           // melee/burst already connected, or projectile already spawned
        public float BeamDamageLeft;
        public Vec3 BeamDirection;
        public AttackId LastAttack;
        public float ChainTimer;
        public int ChainStep;
        public int PunchesInChain;
        public AttackId Queued;
        public Vec3 DashDirection;
        public Press Buffered;
        public float BufferTime;
    }
}
