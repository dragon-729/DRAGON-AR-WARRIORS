using System;

namespace DAW.Core
{
    /// <summary>Tuning values. Distances are in "fighter units": a fighter is 1.8 units tall.</summary>
    public static class Rules
    {
        public const float TickRate = 60f;
        public const float Tick = 1f / TickRate;

        public const float ArenaRadius = 6f;
        public const float ArenaCeiling = 4.5f;
        public const float BodyRadius = 0.35f;
        public const float BodyHeight = 1.8f;

        public const float WalkSpeed = 2.2f;
        public const float FlySpeed = 3.2f;
        public const float VerticalSpeed = 2.6f;
        public const float BoostMultiplier = 2.2f;
        public const float BoostDuration = 1.5f;
        public const float BoostCooldown = 4f;
        public const float Acceleration = 14f;
        public const float Gravity = 9.8f;
        public const float JumpSpeed = 4.2f;
        public const float TurnSpeed = 720f;

        public const float MaxHealth = 100f;
        public const float MaxEnergy = 100f;
        public const float StartEnergy = 30f;
        public const float ChargePerSecond = 28f;

        public const float MatchSeconds = 120f;
        public const float BlockDamageFactor = 0.2f;
        public const float PerfectBlockWindow = 0.18f;
        public const float CounterBonus = 1.5f;
        public const float ComboWindow = 1.4f;
        public const float DodgeDuration = 0.35f;
        public const float DodgeCooldown = 0.9f;
        public const float DodgeSpeed = 6f;
        public const float DashDuration = 0.22f;
        public const float DashCooldown = 1.2f;
        public const float DashSpeed = 10f;
        public const float ShieldDrain = 14f;
        public const float AuraDuration = 8f;
        public const float AuraDamageFactor = 1.3f;
        public const float AuraSpeedFactor = 1.2f;
        public const float HitStopLight = 0.05f;
        public const float HitStopHeavy = 0.1f;
        public const float BurstAcceleration = 70f;
        public const float BufferSeconds = 0.25f;
        public const float ClashSeconds = 1.8f;
    }

    public enum AttackId : byte
    {
        None = 0,
        LightPunch, LightPunch2, HeavyPunch,
        LeftKick, RightKick, HeavyKick,
        ComboFinisher, DashAttack,
        EnergyBall, ChargedBlast, EnergyBeam, EnergyWave, Shockwave, Ultimate, PowerAura,
        Count
    }

    public enum AttackKind : byte { Melee, Projectile, Beam, Burst, Buff }

    public class AttackDef
    {
        public AttackId Id;
        public AttackKind Kind;
        public string Name;
        public float Damage;
        public float Startup, Active, Recovery;
        public float Range;       // melee reach, beam length or burst radius
        public float Radius;      // projectile / beam thickness
        public float Speed;       // projectile speed
        public float EnergyCost;
        public float Cooldown;
        public float Knockback;
        public bool Heavy;        // causes knockdown / air knockback
        public float Duration => Startup + Active + Recovery;
    }

    public static class Attacks
    {
        static readonly AttackDef[] table = Build();

        public static AttackDef Get(AttackId id) => table[(int)id];

        static AttackDef[] Build()
        {
            var t = new AttackDef[(int)AttackId.Count];
            void Add(AttackId id, AttackKind kind, string name, float dmg, float su, float ac, float re,
                     float range, float radius, float speed, float cost, float cd, float kb, bool heavy)
            {
                t[(int)id] = new AttackDef
                {
                    Id = id, Kind = kind, Name = name, Damage = dmg, Startup = su, Active = ac, Recovery = re,
                    Range = range, Radius = radius, Speed = speed, EnergyCost = cost, Cooldown = cd,
                    Knockback = kb, Heavy = heavy
                };
            }
            Add(AttackId.None, AttackKind.Buff, "", 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, false);
            Add(AttackId.LightPunch, AttackKind.Melee, "Punch", 4, .08f, .08f, .14f, 1.15f, 0, 0, 0, 0, 1.2f, false);
            Add(AttackId.LightPunch2, AttackKind.Melee, "Punch", 5, .08f, .08f, .15f, 1.15f, 0, 0, 0, 0, 1.4f, false);
            Add(AttackId.HeavyPunch, AttackKind.Melee, "Heavy Punch", 9, .18f, .10f, .26f, 1.25f, 0, 0, 0, 0, 4f, true);
            Add(AttackId.LeftKick, AttackKind.Melee, "Left Kick", 6, .12f, .10f, .18f, 1.35f, 0, 0, 0, 0, 1.8f, false);
            Add(AttackId.RightKick, AttackKind.Melee, "Right Kick", 7, .12f, .10f, .20f, 1.35f, 0, 0, 0, 0, 2f, false);
            Add(AttackId.HeavyKick, AttackKind.Melee, "Heavy Kick", 12, .22f, .12f, .30f, 1.45f, 0, 0, 0, 0, 5f, true);
            Add(AttackId.ComboFinisher, AttackKind.Melee, "Combo!", 15, .14f, .14f, .34f, 1.45f, 0, 0, 0, 0, 6f, true);
            Add(AttackId.DashAttack, AttackKind.Melee, "Dash Attack", 10, .10f, .22f, .24f, 1.3f, 0, 0, 0, 0, 4.5f, true);
            Add(AttackId.EnergyBall, AttackKind.Projectile, "Energy Ball", 9, .22f, .05f, .22f, 14f, .28f, 9f, 15, .8f, 2.5f, false);
            Add(AttackId.ChargedBlast, AttackKind.Projectile, "Charged Blast", 14, .20f, .05f, .34f, 14f, .45f, 8f, 20, 2.5f, 5f, true);
            Add(AttackId.EnergyBeam, AttackKind.Beam, "Energy Beam", 22, .55f, .60f, .35f, 12f, .35f, 0, 35, 4f, 5f, true);
            Add(AttackId.EnergyWave, AttackKind.Projectile, "Energy Wave", 16, .35f, .05f, .35f, 10f, 1.1f, 6f, 30, 4f, 4f, true);
            Add(AttackId.Shockwave, AttackKind.Burst, "Shockwave", 14, .30f, .10f, .35f, 2.6f, 0, 0, 25, 5f, 7f, true);
            Add(AttackId.Ultimate, AttackKind.Beam, "DRAGON STORM", 45, 1.1f, 1.0f, .6f, 14f, .8f, 0, 100, 10f, 9f, true);
            Add(AttackId.PowerAura, AttackKind.Buff, "Power Aura", 0, .4f, .05f, .15f, 0, 0, 0, 40, 12f, 0, false);
            return t;
        }
    }

    public class CharacterDef
    {
        public string Id, Name, Style;
        public int Power;
        public float SpeedFactor, DamageFactor, DefenseFactor;
        public float AuraR, AuraG, AuraB;
    }

    public static class Characters
    {
        public static readonly CharacterDef[] All =
        {
            new CharacterDef { Id = "kai", Name = "KAI", Style = "Balanced striker", Power = 8500,
                SpeedFactor = 1f, DamageFactor = 1f, DefenseFactor = 1f, AuraR = .25f, AuraG = .75f, AuraB = 1f },
            new CharacterDef { Id = "mira", Name = "MIRA", Style = "Fast aerial", Power = 8300,
                SpeedFactor = 1.15f, DamageFactor = .92f, DefenseFactor = .95f, AuraR = .8f, AuraG = .35f, AuraB = 1f },
        };

        public static CharacterDef Get(int index) => All[((index % All.Length) + All.Length) % All.Length];
    }
}
