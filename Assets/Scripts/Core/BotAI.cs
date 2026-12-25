using System;

namespace DAW.Core
{
    public enum Difficulty { Easy, Medium, Hard }

    public enum BotState { Approach, Melee, Retreat, Charge, Ranged, Evade, Circle }

    /// <summary>
    /// Offline finite state machine opponent. It presses the same buttons a human does,
    /// so it obeys the same cooldowns, energy costs and damage rules.
    /// </summary>
    public class BotAI
    {
        public readonly InputState Input = new InputState();
        public BotState State { get; private set; }

        readonly Difficulty difficulty;
        readonly int me;
        readonly Random random;
        float decisionTimer, actionTimer, reactTimer, stateTime;
        float strafeSign = 1f;
        bool threatSeen;

        public BotAI(int fighterIndex, Difficulty difficulty, int seed = 0)
        {
            me = fighterIndex;
            this.difficulty = difficulty;
            random = seed == 0 ? new Random() : new Random(seed);
        }

        float Reaction => difficulty == Difficulty.Easy ? 0.55f : difficulty == Difficulty.Medium ? 0.3f : 0.14f;
        float Aggression => difficulty == Difficulty.Easy ? 0.35f : difficulty == Difficulty.Medium ? 0.65f : 0.9f;
        float Defense => difficulty == Difficulty.Easy ? 0.15f : difficulty == Difficulty.Medium ? 0.45f : 0.75f;
        float AttackGap => difficulty == Difficulty.Easy ? 0.8f : difficulty == Difficulty.Medium ? 0.4f : 0.2f;

        bool Chance(float p) => random.NextDouble() < p;

        public InputState Think(Match match, float dt)
        {
            var self = match.Fighters[me];
            var foe = match.Fighters[1 - me];

            Input.Move = Vec3.Zero;
            Input.Vertical = 0;
            Input.Held = Held.None;
            if (match.Phase != MatchPhase.Fighting) return Input;

            if (match.Clashing)
            {
                // Mash at a human pace: harder bots push faster.
                actionTimer -= dt;
                if (actionTimer <= 0) Press1(Press.Punch, difficulty == Difficulty.Easy ? 0.4f : difficulty == Difficulty.Medium ? 0.24f : 0.15f);
                return Input;
            }

            decisionTimer -= dt;
            actionTimer -= dt;
            stateTime += dt;

            Vec3 gap = foe.Position - self.Position;
            float dist = gap.Flat.Length;
            Vec3 toward = gap.Flat.Normalized;
            Vec3 side = new Vec3(toward.z, 0, -toward.x) * strafeSign;

            React(match, self, foe, dist, dt);

            if (decisionTimer <= 0)
            {
                decisionTimer = Reaction + (float)random.NextDouble() * 0.6f;
                Decide(self, foe, dist);
            }

            // Flight: medium and hard bots follow the player into the air.
            bool wantsFlight = difficulty != Difficulty.Easy
                               && (foe.Position.y > 0.6f || State == BotState.Evade || (difficulty == Difficulty.Hard && State == BotState.Circle));
            if (difficulty == Difficulty.Easy) wantsFlight = foe.Position.y > 1.4f;
            if (wantsFlight != self.Flying && actionTimer <= 0)
            {
                Input.Trigger(Press.ToggleFlight);
                actionTimer = 0.5f;
            }
            if (self.Flying)
            {
                float targetY = foe.Position.y;
                if (State == BotState.Evade || State == BotState.Ranged) targetY = foe.Position.y + 1.2f;
                Input.Vertical = MathD.Clamp((targetY - self.Position.y) * 1.5f, -1, 1);
            }

            switch (State)
            {
                case BotState.Approach:
                    Input.Move = toward;
                    if (dist > 3f && difficulty == Difficulty.Hard && actionTimer <= 0 && Chance(0.03f))
                        Press1(Chance(0.5f) ? Press.Dash : Press.Boost, 0.3f);
                    if (dist < 1.15f) Change(BotState.Melee);
                    break;

                case BotState.Melee:
                    if (dist > 1.1f) Input.Move = toward;
                    if (dist < 1.4f && Math.Abs(gap.y) < 1f && actionTimer <= 0)
                    {
                        bool punch = Chance(0.6f);
                        Press1(punch ? Press.Punch : Press.Kick, AttackGap);
                        if (difficulty == Difficulty.Hard && self.Energy >= 25 && Chance(0.08f)) Press1(Press.Shockwave, 0.5f);
                    }
                    if (dist > 2.2f) Change(BotState.Approach);
                    break;

                case BotState.Retreat:
                    Input.Move = (-toward + side * 0.5f).Normalized;
                    if (dist > 3.5f || stateTime > 1.2f) Change(self.Energy < 60 ? BotState.Charge : BotState.Ranged);
                    break;

                case BotState.Charge:
                    Input.Held = Held.Charge;
                    if (self.Energy >= 90 || dist < 1.8f || stateTime > 2.2f) Change(BotState.Ranged);
                    break;

                case BotState.Ranged:
                    Input.Move = side * 0.6f;
                    if (actionTimer <= 0)
                    {
                        FireSpecial(self, dist);
                        Change(BotState.Circle);
                    }
                    break;

                case BotState.Evade:
                    Input.Move = (side - toward * 0.4f).Normalized;
                    if (stateTime > 0.8f) Change(BotState.Circle);
                    break;

                case BotState.Circle:
                    Input.Move = (side + toward * (dist > 3f ? 0.8f : 0f)).Normalized;
                    if (stateTime > 1.6f - Aggression) Change(BotState.Approach);
                    break;
            }

            // Stay away from the edge of the arena.
            if (self.Position.Flat.Length > match.ArenaRadius - 0.6f)
                Input.Move = (Input.Move - self.Position.Flat.Normalized).Normalized;
            return Input;
        }

        /// <summary>Defence with a human-like delay before it notices a threat.</summary>
        void React(Match match, FighterState self, FighterState foe, float dist, float dt)
        {
            bool meleeThreat = foe.Action == ActionState.Attack && Attacks.Get(foe.Attack).Kind == AttackKind.Melee && dist < 1.8f;
            bool bigThreat = foe.Action == ActionState.Attack
                             && (Attacks.Get(foe.Attack).Kind == AttackKind.Beam || Attacks.Get(foe.Attack).Kind == AttackKind.Burst);
            bool shotThreat = false;
            foreach (var p in match.Projectiles)
                if (p.Owner != me && Vec3.Distance(p.Position, self.Center) < 3f) shotThreat = true;

            if (!(meleeThreat || bigThreat || shotThreat)) { threatSeen = false; reactTimer = 0; return; }

            reactTimer += dt;
            if (!threatSeen && reactTimer >= Reaction * 0.5f)
            {
                threatSeen = true;
                if (Chance(Defense))
                {
                    if (meleeThreat && Chance(0.55f)) reactTimer = -0.001f;     // hold block
                    else if (self.Energy > 30 && (bigThreat || shotThreat) && Chance(0.3f)) reactTimer = -0.002f; // shield
                    else
                    {
                        Input.Trigger(Press.Dodge);
                        Change(BotState.Evade);
                    }
                }
            }
            if (threatSeen && reactTimer < 0.4f && reactTimer > -0.01f && reactTimer < 0f)
                Input.Held = reactTimer <= -0.0015f ? Held.Shield : Held.Block;
        }

        void Decide(FighterState self, FighterState foe, float dist)
        {
            if (Chance(0.4f)) strafeSign = -strafeSign;
            if (State == BotState.Charge && self.Energy < 90 && dist > 2f) return;

            if (self.Health < 30 && dist < 2f && Chance(Defense * 0.6f)) { Change(BotState.Retreat); return; }
            if (difficulty != Difficulty.Easy && self.Energy >= 100) { Change(BotState.Ranged); return; }
            if (self.Energy < 30 && dist > 3f && Chance(0.5f)) { Change(BotState.Charge); return; }
            if (self.Energy >= 35 && dist > 2.5f && difficulty != Difficulty.Easy && Chance(0.45f)) { Change(BotState.Ranged); return; }
            if (self.Energy >= 40 && self.AuraTime <= 0 && difficulty == Difficulty.Hard && Chance(0.1f)) Input.Trigger(Press.Aura);

            if (Chance(Aggression)) Change(dist < 1.2f ? BotState.Melee : BotState.Approach);
            else Change(Chance(0.5f) ? BotState.Circle : BotState.Retreat);
        }

        void FireSpecial(FighterState self, float dist)
        {
            if (self.Energy >= 100 && difficulty != Difficulty.Easy) Press1(Press.Ultimate, 1f);
            else if (difficulty != Difficulty.Easy && self.Energy >= 35 && Chance(0.4f)) Press1(Press.Beam, 1f);
            else if (difficulty == Difficulty.Hard && self.Energy >= 30 && Chance(0.3f)) Press1(Press.Wave, 0.8f);
            else if (self.Energy >= 15) Press1(Press.Blast, 0.8f);
        }

        void Press1(Press p, float wait)
        {
            Input.Trigger(p);
            actionTimer = wait;
        }

        void Change(BotState s)
        {
            if (State == s) return;
            State = s;
            stateTime = 0;
        }
    }
}
