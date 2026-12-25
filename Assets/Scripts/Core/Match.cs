using System;
using System.Collections.Generic;

namespace DAW.Core
{
    public enum EventType : byte { Swing, Hit, Blocked, Counter, Dodged, Fire, Explode, Burst, Boost, Dash, Aura, KO, TimeUp, TakeOff, Land, Clash, ClashEnd }

    public struct GameEvent
    {
        public int Sequence;
        public EventType Type;
        public byte Actor;
        public AttackId Attack;
        public Vec3 Position;
        public float Value;
    }

    public class Projectile
    {
        public int Id;
        public byte Owner;
        public AttackId Attack;
        public Vec3 Position, Velocity;
        public float Life;
        public float Damage;
    }

    public enum MatchPhase : byte { Countdown, Fighting, Over }

    /// <summary>
    /// The authoritative fight simulation. Bot mode runs it locally; in friend mode only the host runs it.
    /// All movement, hit detection and damage happen here.
    /// </summary>
    public partial class Match
    {
        public readonly FighterState[] Fighters = new FighterState[2];
        public readonly List<Projectile> Projectiles = new List<Projectile>();
        public readonly List<GameEvent> Events = new List<GameEvent>();   // ring of recent events
        public MatchPhase Phase = MatchPhase.Countdown;
        public float Countdown = 3f;
        public float TimeLeft = Rules.MatchSeconds;
        public int Winner = -1;   // 0, 1 or -1 for draw / not finished
        public float ArenaRadius = Rules.ArenaRadius;

        // Beam clash: two beams meet head on and the players mash attack buttons to push.
        public bool Clashing;
        public float ClashBalance;   // -1 .. 1, positive = fighter 0 is winning
        public float ClashTime;
        readonly bool[][] pressedNow = new bool[2][];

        readonly FighterRuntime[] rt = { new FighterRuntime(), new FighterRuntime() };
        float hitStop;
        int eventSequence;
        int projectileSequence;

        public Match(int character0, int character1)
        {
            for (int i = 0; i < 2; i++)
                Fighters[i] = new FighterState
                {
                    Character = i == 0 ? character0 : character1,
                    Position = new Vec3(0, 0, i == 0 ? -1.8f : 1.8f),
                    Yaw = i == 0 ? 0 : 180
                };
        }

        public float CooldownLeft(int fighter, AttackId id) => rt[fighter].Cooldowns[(int)id];

        /// <summary>Advance by one fixed tick.</summary>
        public void Step(InputState input0, InputState input1, float dt = Rules.Tick)
        {
            var inputs = new[] { input0, input1 };

            if (Phase == MatchPhase.Countdown)
            {
                Countdown -= dt;
                for (int i = 0; i < 2; i++) Consume(i, inputs[i]);   // presses during countdown are ignored
                if (Countdown <= 0) Phase = MatchPhase.Fighting;
                return;
            }

            if (Phase == MatchPhase.Over)
            {
                for (int i = 0; i < 2; i++)
                {
                    var f = Fighters[i];
                    f.ActionTime += dt;
                    f.Velocity = Vec3.Zero;
                    f.Position.y = Math.Max(0, f.Position.y - 3f * dt);
                }
                return;
            }

            // Hit-stop: the whole fight freezes for a few frames on impact. Button presses made meanwhile
            // are counters, so they are picked up on the next live tick (input buffering).
            if (hitStop > 0) { hitStop -= dt; return; }

            TimeLeft -= dt;
            if (Clashing) { UpdateClash(inputs, dt); CheckEnd(); return; }

            for (int i = 0; i < 2; i++) UpdateTimers(i, dt);
            for (int i = 0; i < 2; i++) UpdateActions(i, inputs[i], dt);
            for (int i = 0; i < 2; i++)
            {
                bool was = Fighters[i].Grounded;
                UpdateMovement(i, inputs[i], dt);
                var f = Fighters[i];
                if (was && !f.Grounded) Emit(EventType.TakeOff, i, AttackId.None, f.Position, 0);
                else if (!was && f.Grounded) Emit(EventType.Land, i, AttackId.None, f.Position, 0);
            }
            Separate();
            if (TryStartClash()) return;
            for (int i = 0; i < 2; i++) UpdateAttack(i, dt);
            UpdateProjectiles(dt);
            CheckEnd();
        }

        // ---------------------------------------------------------------- beam clash

        bool BeamActive(int i)
        {
            var f = Fighters[i];
            if (f.Action != ActionState.Attack) return false;
            var def = Attacks.Get(f.Attack);
            return def.Kind == AttackKind.Beam && f.ActionTime >= def.Startup && f.ActionTime <= def.Startup + def.Active;
        }

        bool TryStartClash()
        {
            if (!BeamActive(0) || !BeamActive(1)) return false;
            // A beam that starts now has not fixed its aim yet: aim both at each other.
            for (int i = 0; i < 2; i++)
                if (!rt[i].HitDone)
                {
                    rt[i].HitDone = true;
                    rt[i].BeamDirection = (Fighters[1 - i].Center - Fighters[i].Center).Normalized;
                    Emit(EventType.Fire, i, Fighters[i].Attack, Fighters[i].Center, 0);
                }
            if (Vec3.Dot(rt[0].BeamDirection, rt[1].BeamDirection) > -0.85f) return false;
            if (rt[0].BeamDamageLeft <= 0 || rt[1].BeamDamageLeft <= 0) return false;

            Clashing = true;
            ClashTime = 0;
            float a = Attacks.Get(Fighters[0].Attack).Damage, b = Attacks.Get(Fighters[1].Attack).Damage;
            ClashBalance = MathD.Clamp((a - b) / 80f, -0.4f, 0.4f);   // the stronger beam starts ahead
            Emit(EventType.Clash, 0, AttackId.None, Vec3.Lerp(Fighters[0].Center, Fighters[1].Center, 0.5f), 0);
            return true;
        }

        void UpdateClash(InputState[] inputs, float dt)
        {
            ClashTime += dt;
            for (int i = 0; i < 2; i++)
            {
                var pressed = Consume(i, inputs[i]);
                int mash = 0;
                foreach (var p in new[] { Press.Punch, Press.Kick, Press.Beam, Press.Ultimate, Press.Blast })
                    if (pressed[(int)p]) mash++;
                ClashBalance = MathD.Clamp(ClashBalance + (i == 0 ? 0.07f : -0.07f) * mash, -1f, 1f);
                Fighters[i].Velocity = Vec3.Zero;
            }
            if (ClashTime < Rules.ClashSeconds && Math.Abs(ClashBalance) < 1f) return;

            Clashing = false;
            Emit(EventType.ClashEnd, ClashBalance >= 0 ? 0 : 1, AttackId.None,
                 Vec3.Lerp(Fighters[0].Center, Fighters[1].Center, 0.5f), ClashBalance);
            if (Math.Abs(ClashBalance) < 0.05f)
            {
                for (int i = 0; i < 2; i++)
                {
                    SetAction(Fighters[i], ActionState.Hit);
                    rt[i].StunTime = 0.5f;
                    Fighters[i].Velocity = (Fighters[i].Position - Fighters[1 - i].Position).Flat.Normalized * 5f;
                }
                return;
            }
            int win = ClashBalance > 0 ? 0 : 1;
            var def = Attacks.Get(Fighters[win].Attack);
            var direction = rt[win].BeamDirection;
            SetAction(Fighters[win], ActionState.Free);
            SetAction(Fighters[1 - win], ActionState.Free);
            rt[1 - win].Invulnerable = 0;
            // Delivered as one heavy blow.
            var blow = new AttackDef { Id = def.Id, Kind = AttackKind.Burst, Damage = def.Damage, Heavy = true, Knockback = def.Knockback };
            ApplyHit(win, 1 - win, blow, def.Damage, direction, Fighters[1 - win].Center);
        }

        // ---------------------------------------------------------------- input

        bool[] Consume(int i, InputState input)
        {
            var r = rt[i];
            var pressed = new bool[(int)Press.Count];
            for (int p = 0; p < pressed.Length; p++)
            {
                pressed[p] = r.PressesPrimed && input.Presses[p] != r.SeenPresses[p];
                r.SeenPresses[p] = input.Presses[p];
            }
            r.PressesPrimed = true;
            return pressed;
        }

        void UpdateTimers(int i, float dt)
        {
            var f = Fighters[i];
            var r = rt[i];
            for (int a = 0; a < r.Cooldowns.Length; a++)
                if (r.Cooldowns[a] > 0) r.Cooldowns[a] -= dt;
            r.DodgeCooldown -= dt;
            r.DashCooldown -= dt;
            r.BufferTime -= dt;
            r.Invulnerable -= dt;
            r.CounterTime -= dt;
            r.ChainTimer -= dt;
            if (r.ChainTimer <= 0) { r.ChainStep = 0; r.PunchesInChain = 0; }
            r.ComboTimer -= dt;
            if (r.ComboTimer <= 0) f.Combo = 0;
            f.BoostTime = Math.Max(0, f.BoostTime - dt);
            f.BoostCooldown = Math.Max(0, f.BoostCooldown - dt);
            f.AuraTime = Math.Max(0, f.AuraTime - dt);
            f.ActionTime += dt;
        }

        void SetAction(FighterState f, ActionState a)
        {
            f.Action = a;
            f.ActionTime = 0;
            if (a != ActionState.Attack) f.Attack = AttackId.None;
        }

        void UpdateActions(int i, InputState input, float dt)
        {
            var f = Fighters[i];
            var r = rt[i];
            var pressed = Consume(i, input);
            pressedNow[i] = pressed;

            // Input buffering: a move pressed a moment too early (while stunned or dodging) still comes out.
            bool busy = f.Action == ActionState.Hit || f.Action == ActionState.Knockdown
                        || f.Action == ActionState.GetUp || f.Action == ActionState.Dodge;
            if (busy)
            {
                foreach (var p in Bufferable)
                    if (pressed[(int)p]) { r.Buffered = p; r.BufferTime = Rules.BufferSeconds; }
            }
            else if (r.BufferTime > 0)
            {
                pressed[(int)r.Buffered] = true;
                r.BufferTime = 0;
            }

            if (pressed[(int)Press.ToggleFlight])
            {
                f.Flying = !f.Flying;
                if (f.Flying && f.Grounded) f.Position.y = 0.35f;
            }
            if (pressed[(int)Press.CancelTap]) f.HasDestination = false;
            if (pressed[(int)Press.Tap])
            {
                f.Destination = ClampToArena(input.TapTarget);
                f.HasDestination = true;
                if (f.Destination.y > 0.1f) f.Flying = true;
            }

            // Stunned states run out on their own.
            if (f.Action == ActionState.Hit)
            {
                if (f.ActionTime >= r.StunTime) SetAction(f, ActionState.Free);
                return;
            }
            if (f.Action == ActionState.Knockdown)
            {
                if (f.ActionTime >= 0.9f) { SetAction(f, ActionState.GetUp); r.Invulnerable = 0.8f; }
                return;
            }
            if (f.Action == ActionState.GetUp)
            {
                if (f.ActionTime >= 0.4f) SetAction(f, ActionState.Free);
                return;
            }
            if (f.Action == ActionState.Dodge)
            {
                if (f.ActionTime >= Rules.DodgeDuration) SetAction(f, ActionState.Free);
                return;
            }
            if (f.Action == ActionState.Dash)
            {
                if (pressed[(int)Press.Punch] || pressed[(int)Press.Kick]) StartAttack(i, AttackId.DashAttack);
                else if (f.ActionTime >= Rules.DashDuration) SetAction(f, ActionState.Free);
                return;
            }
            if (f.Action == ActionState.Attack)
            {
                // Buffer the next hit of a chain.
                if (pressed[(int)Press.Punch]) r.Queued = NextChain(r, true);
                else if (pressed[(int)Press.Kick]) r.Queued = NextChain(r, false);

                var def = Attacks.Get(f.Attack);

                // Cancel window: once a melee blow has connected it can be cancelled into a dodge or a power.
                if (def.Kind == AttackKind.Melee && r.HitDone && f.ActionTime >= def.Startup + def.Active)
                {
                    if (pressed[(int)Press.Dodge] && TryDodge(i, input)) return;
                    if (TrySpecial(i, pressed)) { r.Queued = AttackId.None; return; }
                }

                bool chainable = def.Kind == AttackKind.Melee && r.Queued != AttackId.None
                                 && f.ActionTime >= def.Startup + def.Active;
                if (chainable)
                {
                    var next = r.Queued;
                    r.Queued = AttackId.None;
                    StartAttack(i, next);
                }
                else if (f.ActionTime >= def.Duration)
                {
                    r.Queued = AttackId.None;
                    SetAction(f, ActionState.Free);
                }
                return;
            }

            // Free / Block / Charge / Shield can all be cancelled into other moves.
            if (pressed[(int)Press.Dodge] && TryDodge(i, input)) return;
            if (pressed[(int)Press.Dash] && r.DashCooldown <= 0)
            {
                r.DashCooldown = Rules.DashCooldown;
                var toFoe = (Fighters[1 - i].Position - f.Position).Normalized;
                r.DashDirection = input.Move.SqrLength > 0.04f ? input.Move.Flat.Normalized : toFoe;
                f.HasDestination = false;
                SetAction(f, ActionState.Dash);
                Emit(EventType.Dash, i, AttackId.None, f.Center, 0);
                return;
            }
            if (pressed[(int)Press.Boost] && f.BoostCooldown <= 0)
            {
                f.BoostTime = Rules.BoostDuration;
                f.BoostCooldown = Rules.BoostCooldown;
                Emit(EventType.Boost, i, AttackId.None, f.Center, 0);
            }

            if (pressed[(int)Press.Punch]) { StartAttack(i, NextChain(r, true)); return; }
            if (pressed[(int)Press.Kick]) { StartAttack(i, NextChain(r, false)); return; }
            if (TrySpecial(i, pressed)) return;

            if ((input.Held & Held.Shield) != 0 && f.Energy > 0.5f)
            {
                if (f.Action != ActionState.Shield) SetAction(f, ActionState.Shield);
                f.Energy = Math.Max(0, f.Energy - Rules.ShieldDrain * dt);
            }
            else if ((input.Held & Held.Block) != 0)
            {
                if (f.Action != ActionState.Block) { SetAction(f, ActionState.Block); r.BlockAge = 0; }
                else r.BlockAge += dt;
            }
            else if ((input.Held & Held.Charge) != 0)
            {
                if (f.Action != ActionState.Charge) SetAction(f, ActionState.Charge);
                f.Energy = Math.Min(Rules.MaxEnergy, f.Energy + Rules.ChargePerSecond * dt);
            }
            else if (f.Action != ActionState.Free) SetAction(f, ActionState.Free);
        }

        static readonly Press[] Bufferable =
        {
            Press.Punch, Press.Kick, Press.Blast, Press.ChargedBlast, Press.Beam, Press.Wave, Press.Shockwave, Press.Ultimate
        };

        bool TryDodge(int i, InputState input)
        {
            var f = Fighters[i];
            var r = rt[i];
            if (r.DodgeCooldown > 0) return false;
            r.DodgeCooldown = Rules.DodgeCooldown;
            r.Invulnerable = Rules.DodgeDuration;
            r.DashDirection = input.Move.SqrLength > 0.04f ? input.Move.Flat.Normalized : MathD.FromYaw(f.Yaw + 90);
            f.HasDestination = false;
            r.Queued = AttackId.None;
            SetAction(f, ActionState.Dodge);
            return true;
        }

        bool TrySpecial(int i, bool[] pressed)
            => (pressed[(int)Press.Ultimate] && StartAttack(i, AttackId.Ultimate))
               || (pressed[(int)Press.Beam] && StartAttack(i, AttackId.EnergyBeam))
               || (pressed[(int)Press.Wave] && StartAttack(i, AttackId.EnergyWave))
               || (pressed[(int)Press.Shockwave] && StartAttack(i, AttackId.Shockwave))
               || (pressed[(int)Press.ChargedBlast] && StartAttack(i, AttackId.ChargedBlast))
               || (pressed[(int)Press.Blast] && StartAttack(i, AttackId.EnergyBall))
               || (pressed[(int)Press.Aura] && StartAttack(i, AttackId.PowerAura));

        /// <summary>Punch, punch, heavy punch; kick, kick, heavy kick; two punches then kick is the finisher.</summary>
        AttackId NextChain(FighterRuntime r, bool punch)
        {
            if (punch)
                return r.ChainStep % 3 == 0 ? AttackId.LightPunch
                     : r.ChainStep % 3 == 1 ? AttackId.LightPunch2 : AttackId.HeavyPunch;
            if (r.PunchesInChain >= 2) return AttackId.ComboFinisher;
            return r.ChainStep % 3 == 0 ? AttackId.LeftKick
                 : r.ChainStep % 3 == 1 ? AttackId.RightKick : AttackId.HeavyKick;
        }

        bool StartAttack(int i, AttackId id)
        {
            var f = Fighters[i];
            var r = rt[i];
            var def = Attacks.Get(id);
            if (r.Cooldowns[(int)id] > 0 || f.Energy < def.EnergyCost) return false;

            f.Energy -= def.EnergyCost;
            r.Cooldowns[(int)id] = def.Cooldown;
            SetAction(f, ActionState.Attack);
            f.Attack = id;
            f.AerialAttack = !f.Grounded;
            r.HitDone = false;
            r.LastAttack = id;
            r.BeamDamageLeft = def.Damage;

            if (def.Kind == AttackKind.Melee)
            {
                r.ChainTimer = def.Duration + 0.45f;
                if (id == AttackId.LightPunch || id == AttackId.LightPunch2 || id == AttackId.HeavyPunch) r.PunchesInChain++;
                else r.PunchesInChain = 0;
                r.ChainStep++;
                if (id == AttackId.ComboFinisher || def.Heavy) { r.ChainStep = 0; r.PunchesInChain = 0; }
                Emit(EventType.Swing, i, id, f.Center, 0);
                f.HasDestination = false;
            }

            // Lock on to the opponent when attacking.
            var to = Fighters[1 - i].Center - f.Center;
            if (to.Flat.SqrLength > 0.01f) f.Yaw = MathD.Yaw(to);
            r.BeamDirection = to.SqrLength > 0.01f ? to.Normalized : f.Facing;
            return true;
        }

        // ---------------------------------------------------------------- movement

        void UpdateMovement(int i, InputState input, float dt)
        {
            var f = Fighters[i];
            var r = rt[i];
            var foe = Fighters[1 - i];
            float speedFactor = f.Def.SpeedFactor * (f.AuraTime > 0 ? Rules.AuraSpeedFactor : 1f)
                                * (f.BoostTime > 0 ? Rules.BoostMultiplier : 1f);
            float planar = (f.Flying ? Rules.FlySpeed : Rules.WalkSpeed) * speedFactor;

            Vec3 wanted = Vec3.Zero;
            bool stunned = f.Action == ActionState.Hit || f.Action == ActionState.Knockdown || f.Action == ActionState.GetUp;
            bool rooted = f.Action == ActionState.Charge || f.Action == ActionState.Attack;
            bool manual = input.Move.SqrLength > 0.01f || Math.Abs(input.Vertical) > 0.05f;
            if (manual && !stunned) f.HasDestination = false;

            if (stunned)
            {
                // Knockback keeps its momentum and slows down.
                f.Velocity = Vec3.MoveTowards(f.Velocity, new Vec3(0, f.Flying ? 0 : f.Velocity.y, 0), 10f * dt);
            }
            else if (f.Action == ActionState.Dodge)
            {
                f.Velocity = Vec3.MoveTowards(f.Velocity, r.DashDirection * Rules.DodgeSpeed, Rules.BurstAcceleration * dt);
            }
            else if (f.Action == ActionState.Dash)
            {
                f.Velocity = Vec3.MoveTowards(f.Velocity, r.DashDirection * Rules.DashSpeed, Rules.BurstAcceleration * dt);
            }
            else
            {
                if (f.HasDestination)
                {
                    Vec3 to = f.Destination - f.Position;
                    if (!f.Flying) to = to.Flat;
                    float dist = to.Length;
                    if (dist < 0.08f) f.HasDestination = false;
                    else
                    {
                        float s = Math.Min(planar, dist * 4f);
                        wanted = to.Normalized * s;
                        // Simple avoidance: steer around the opponent if it sits in the way.
                        Vec3 toFoe = foe.Position - f.Position;
                        if (toFoe.Length < 1.2f && Vec3.Dot(toFoe.Normalized, to.Normalized) > 0.7f && dist > 1.2f)
                            wanted = wanted + MathD.FromYaw(MathD.Yaw(toFoe) + 90) * planar;
                    }
                }
                else
                {
                    wanted = input.Move.Flat.ClampLength(1f) * planar;
                    if (f.Flying) wanted.y = MathD.Clamp(input.Vertical, -1, 1) * Rules.VerticalSpeed * speedFactor;
                }

                if (rooted) wanted = wanted * 0.15f;

                // A melee swing drifts towards the opponent so aerial combos connect.
                if (f.Action == ActionState.Attack)
                {
                    var def = Attacks.Get(f.Attack);
                    Vec3 gap = foe.Position - f.Position;
                    if (def.Kind == AttackKind.Melee && f.ActionTime < def.Startup + def.Active
                        && gap.Length > 0.8f && gap.Length < 2.6f)
                        wanted = gap.Normalized * (f.Attack == AttackId.DashAttack ? 7f : 3.2f);
                    if (!f.Flying) wanted.y = 0;
                }

                float accel = Rules.Acceleration * (f.BoostTime > 0 ? 2f : 1f);
                Vec3 target = f.Flying ? wanted : new Vec3(wanted.x, f.Velocity.y, wanted.z);
                f.Velocity = Vec3.MoveTowards(f.Velocity, target, accel * dt);

                if (!f.Flying && f.Grounded && input.Vertical > 0.5f && f.Action == ActionState.Free)
                    f.Velocity.y = Rules.JumpSpeed;
            }

            // Hovering fighters never fall; grounded-mode fighters do.
            if (!f.Flying && !f.Grounded) f.Velocity.y -= Rules.Gravity * dt;
            if (f.Action == ActionState.Knockdown && !f.Grounded) f.Velocity.y -= Rules.Gravity * dt;

            f.Position = ClampToArena(f.Position + f.Velocity * dt);
            if (f.Position.y <= 0 && f.Velocity.y < 0) f.Velocity.y = 0;

            // Facing: stay locked on the opponent (so backwards and sideways flight work),
            // except when travelling to a tapped point or boosting away.
            if (!stunned && f.Action != ActionState.Attack)
            {
                Vec3 look = foe.Position - f.Position;
                bool freeLook = (input.Held & Held.FreeLook) != 0;
                if ((freeLook || f.HasDestination || f.BoostTime > 0) && f.Velocity.Flat.Length > 0.3f) look = f.Velocity;
                else if (freeLook) look = f.Facing;
                if (look.Flat.SqrLength > 0.01f)
                    f.Yaw = MathD.MoveTowardsAngle(f.Yaw, MathD.Yaw(look), Rules.TurnSpeed * dt);
            }
        }

        public Vec3 ClampToArena(Vec3 p)
        {
            var flat = p.Flat.ClampLength(ArenaRadius);
            return new Vec3(flat.x, MathD.Clamp(p.y, 0, Rules.ArenaCeiling), flat.z);
        }

        void Separate()
        {
            var a = Fighters[0];
            var b = Fighters[1];
            if (Math.Abs(a.Position.y - b.Position.y) > Rules.BodyHeight * 0.8f) return;
            Vec3 d = (b.Position - a.Position).Flat;
            float min = Rules.BodyRadius * 2;
            float len = d.Length;
            if (len >= min) return;
            Vec3 n = len > 1e-4f ? d * (1f / len) : Vec3.Forward;
            float push = (min - len) * 0.5f;
            a.Position = ClampToArena(a.Position - n * push);
            b.Position = ClampToArena(b.Position + n * push);
        }

        // ---------------------------------------------------------------- attacks

        void UpdateAttack(int i, float dt)
        {
            var f = Fighters[i];
            if (f.Action != ActionState.Attack) return;
            var r = rt[i];
            var def = Attacks.Get(f.Attack);
            float t = f.ActionTime;
            if (t < def.Startup) return;
            bool active = t <= def.Startup + def.Active;
            var foe = Fighters[1 - i];

            switch (def.Kind)
            {
                case AttackKind.Melee:
                    if (!active || r.HitDone) return;
                    Vec3 gap = foe.Center - f.Center;
                    bool inReach = gap.Flat.Length <= def.Range && Math.Abs(gap.y) <= 1.1f;
                    bool inFront = gap.Flat.Length < 0.4f || Vec3.Dot(gap.Flat.Normalized, f.Facing) > 0.45f;
                    if (inReach && inFront)
                    {
                        r.HitDone = true;
                        ApplyHit(i, 1 - i, def, def.Damage, f.Facing, foe.Center);
                    }
                    break;

                case AttackKind.Projectile:
                    if (r.HitDone) return;
                    r.HitDone = true;
                    Vec3 origin = f.Center + f.Facing * 0.6f;
                    Vec3 aim = (foe.Center - origin).Normalized;
                    Projectiles.Add(new Projectile
                    {
                        Id = ++projectileSequence, Owner = (byte)i, Attack = def.Id, Position = origin,
                        Velocity = aim * def.Speed, Life = def.Range / def.Speed, Damage = def.Damage
                    });
                    Emit(EventType.Fire, i, def.Id, origin, 0);
                    break;

                case AttackKind.Beam:
                    if (!active) return;
                    if (!r.HitDone)
                    {
                        // Aim is fixed at the moment of release, so a moving target can escape.
                        r.HitDone = true;
                        r.BeamDirection = (foe.Center - f.Center).Normalized;
                        Emit(EventType.Fire, i, def.Id, f.Center, 0);
                    }
                    if (r.BeamDamageLeft <= 0) return;
                    Vec3 start = f.Center + r.BeamDirection * 0.5f;
                    Vec3 end = start + r.BeamDirection * def.Range;
                    if (Vec3.DistanceToSegment(foe.Center, start, end) <= def.Radius + Rules.BodyRadius)
                    {
                        float amount = Math.Min(r.BeamDamageLeft, def.Damage * dt / (def.Active * 0.75f));
                        r.BeamDamageLeft -= amount;
                        ApplyHit(i, 1 - i, def, amount, r.BeamDirection, foe.Center);
                    }
                    break;

                case AttackKind.Burst:
                    if (r.HitDone) return;
                    r.HitDone = true;
                    Emit(EventType.Burst, i, def.Id, f.Center, def.Range);
                    Vec3 away = foe.Center - f.Center;
                    if (away.Length <= def.Range) ApplyHit(i, 1 - i, def, def.Damage, away.Normalized, foe.Center);
                    break;

                case AttackKind.Buff:
                    if (r.HitDone) return;
                    r.HitDone = true;
                    f.AuraTime = Rules.AuraDuration;
                    Emit(EventType.Aura, i, def.Id, f.Center, 0);
                    break;
            }
        }

        /// <summary>World-space beam of a fighter, for rendering. Returns false when no beam is active.</summary>
        public static bool TryGetBeam(FighterState f, FighterState foe, out Vec3 start, out float length, out float radius)
        {
            start = f.Center; length = 0; radius = 0;
            if (f.Action != ActionState.Attack) return false;
            var def = Attacks.Get(f.Attack);
            if (def.Kind != AttackKind.Beam || f.ActionTime < def.Startup || f.ActionTime > def.Startup + def.Active) return false;
            length = def.Range;
            radius = def.Radius;
            return true;
        }

        public Vec3 BeamDirection(int fighter) => rt[fighter].BeamDirection;

        void UpdateProjectiles(float dt)
        {
            // Opposing shots destroy each other.
            for (int k = Projectiles.Count - 1; k > 0; k--)
                for (int j = k - 1; j >= 0; j--)
                {
                    var x = Projectiles[k];
                    var y = Projectiles[j];
                    if (x.Owner == y.Owner) continue;
                    if (Vec3.Distance(x.Position, y.Position) > Attacks.Get(x.Attack).Radius + Attacks.Get(y.Attack).Radius) continue;
                    Emit(EventType.Explode, x.Owner, x.Attack, Vec3.Lerp(x.Position, y.Position, 0.5f), 0.8f);
                    Projectiles.RemoveAt(k);
                    Projectiles.RemoveAt(j);
                    k--;
                    break;
                }

            for (int k = Projectiles.Count - 1; k >= 0; k--)
            {
                var p = Projectiles[k];
                var def = Attacks.Get(p.Attack);
                var foe = Fighters[1 - p.Owner];

                // Gentle homing: enough to feel good, weak enough to dodge.
                Vec3 desired = (foe.Center - p.Position).Normalized * def.Speed;
                if (Vec3.Dot(desired, p.Velocity) > 0)
                    p.Velocity = Vec3.MoveTowards(p.Velocity, desired, 4f * dt).Normalized * def.Speed;

                Vec3 next = p.Position + p.Velocity * dt;
                p.Life -= dt;
                bool touching = Vec3.DistanceToSegment(foe.Center, p.Position, next) <= def.Radius + Rules.BodyRadius;
                p.Position = next;

                if (touching && rt[1 - p.Owner].Invulnerable <= 0)
                {
                    Emit(EventType.Explode, p.Owner, p.Attack, p.Position, def.Radius);
                    ApplyHit(p.Owner, 1 - p.Owner, def, p.Damage, p.Velocity.Normalized, foe.Center);
                    Projectiles.RemoveAt(k);
                }
                else if (p.Life <= 0 || p.Position.y < 0)
                {
                    Emit(EventType.Explode, p.Owner, p.Attack, p.Position, def.Radius);
                    Projectiles.RemoveAt(k);
                }
            }
        }

        void ApplyHit(int attacker, int victim, AttackDef def, float baseDamage, Vec3 direction, Vec3 at)
        {
            var a = Fighters[attacker];
            var v = Fighters[victim];
            var rv = rt[victim];
            var ra = rt[attacker];
            bool beam = def.Kind == AttackKind.Beam;

            if (!v.Alive) return;
            if (rv.Invulnerable > 0 || v.Action == ActionState.Knockdown || v.Action == ActionState.GetUp)
            {
                if (!beam) Emit(EventType.Dodged, victim, def.Id, at, 0);
                return;
            }

            float damage = baseDamage * a.Def.DamageFactor / v.Def.DefenseFactor;
            if (a.AuraTime > 0) damage *= Rules.AuraDamageFactor;
            if (ra.CounterTime > 0) damage *= Rules.CounterBonus;

            if (v.Action == ActionState.Shield)
            {
                v.Energy = Math.Max(0, v.Energy - damage * 0.6f);
                if (!beam) Emit(EventType.Blocked, victim, def.Id, at, 0);
                return;
            }

            bool facingIt = Vec3.Dot(v.Facing, -direction.Flat.Normalized) > 0.2f;
            if (v.Action == ActionState.Block && facingIt)
            {
                if (def.Kind == AttackKind.Melee && rv.BlockAge <= Rules.PerfectBlockWindow)
                {
                    rv.CounterTime = 1f;
                    SetAction(a, ActionState.Hit);
                    ra.StunTime = 0.6f;
                    Emit(EventType.Counter, victim, def.Id, at, 0);
                    return;
                }
                damage *= Rules.BlockDamageFactor;
                Damage(v, damage);
                v.Velocity = v.Velocity + direction.Flat * (def.Knockback * 0.25f);
                if (!beam) Emit(EventType.Blocked, victim, def.Id, at, damage);
                return;
            }

            Damage(v, damage);
            a.Energy = Math.Min(Rules.MaxEnergy, a.Energy + damage * 0.6f);
            v.Energy = Math.Min(Rules.MaxEnergy, v.Energy + damage * 0.3f);
            v.HasDestination = false;
            if (!beam || rv.ComboTimer <= 0 || v.Action != ActionState.Hit)
            {
                a.Combo++;
                ra.ComboTimer = Rules.ComboWindow;
            }
            else ra.ComboTimer = Rules.ComboWindow;

            if (def.Heavy && !beam)
            {
                v.Velocity = direction.Flat.Normalized * def.Knockback + new Vec3(0, 1.5f, 0);
                if (v.Flying) { SetAction(v, ActionState.Hit); rv.StunTime = 0.55f; }
                else { SetAction(v, ActionState.Knockdown); rv.StunTime = 0.9f; }
            }
            else
            {
                v.Velocity = direction.Flat.Normalized * (beam ? def.Knockback * 0.4f : def.Knockback);
                if (v.Action != ActionState.Hit) SetAction(v, ActionState.Hit);
                else v.ActionTime = 0;
                rv.StunTime = 0.28f;
            }
            if (!beam) hitStop = def.Heavy ? Rules.HitStopHeavy : Rules.HitStopLight;
            Emit(EventType.Hit, attacker, def.Id, at, damage);
        }

        void Damage(FighterState f, float amount)
        {
            f.Health = Math.Max(0, f.Health - amount);
            if (f.Health < 0.05f) f.Health = 0;
        }

        void CheckEnd()
        {
            var a = Fighters[0];
            var b = Fighters[1];
            bool ko = !a.Alive || !b.Alive;
            if (!ko && TimeLeft > 0) return;

            Phase = MatchPhase.Over;
            if (Math.Abs(a.Health - b.Health) < 0.01f) Winner = -1;
            else Winner = a.Health > b.Health ? 0 : 1;
            TimeLeft = Math.Max(0, TimeLeft);
            Projectiles.Clear();
            for (int i = 0; i < 2; i++)
            {
                SetAction(Fighters[i], Winner == i ? ActionState.Victory : ActionState.Defeat);
                Fighters[i].HasDestination = false;
                Fighters[i].BoostTime = 0;
            }
            Emit(ko ? EventType.KO : EventType.TimeUp, Winner < 0 ? 0 : Winner, AttackId.None, Vec3.Zero, 0);
        }

        void Emit(EventType type, int actor, AttackId attack, Vec3 at, float value)
        {
            Events.Add(new GameEvent
            {
                Sequence = ++eventSequence, Type = type, Actor = (byte)actor, Attack = attack,
                Position = at, Value = value
            });
            if (Events.Count > 24) Events.RemoveAt(0);
        }
    }
}
