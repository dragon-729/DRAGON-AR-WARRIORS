using DAW.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace DAW.Game
{
    /// <summary>Draws one fighter from its simulation state. It never changes the state.</summary>
    public class FighterView : MonoBehaviour
    {
        Animator animator;
        class Face { public SkinnedMeshRenderer Skin; public int BlinkL = -1, BlinkR = -1, Jaw = -1, BrowL = -1, BrowR = -1; }
        readonly System.Collections.Generic.List<Face> faces = new System.Collections.Generic.List<Face>();   // one per detail level
        Renderer[] renderers;
        Transform model, shadow;
        ParticleSystem aura;
        TrailRenderer trail;
        AudioSource voice, loop;
        Effects effects;
        FighterState state, other;
        FighterView opponent;
        Color color;
        string playing;
        float flash, blinkTimer = 2f, pain, hitStop, blendX, blendY, bank, lastYaw, warpYaw;
        bool wasGrounded = true;
        MaterialPropertyBlock block;
        string oneShot;
        float oneShotLeft, lastSpeed, gatherTimer;
        bool heavyHit;

        /// <summary>Set by the game while two beams collide.</summary>
        public bool Clashing { get; set; }
        public int Index { get; set; }

        static readonly int MoveX = Animator.StringToHash("MoveX");
        static readonly int MoveY = Animator.StringToHash("MoveY");
        static readonly int Emission = Shader.PropertyToID("_EmissionColor");

        public Transform Model => model;
        public Vector3 HeadWorld => transform.TransformPoint(new Vector3(0, 2.05f, 0));

        public static FighterView Create(CharacterDef def, Transform parent, Effects fx)
        {
            var root = new GameObject(def.Name);
            root.transform.SetParent(parent, false);
            var view = root.AddComponent<FighterView>();
            view.Build(def, fx);
            return view;
        }

        void Build(CharacterDef def, Effects fx)
        {
            effects = fx;
            color = new Color(def.AuraR, def.AuraG, def.AuraB);

            model = CreateModel(def, transform);
            renderers = model.GetComponentsInChildren<Renderer>();
            animator = model.GetComponent<Animator>();
            var ik = animator.gameObject.AddComponent<FighterIK>();
            ik.Owner = this;

            foreach (var renderer in renderers)
            {
                if (renderer is SkinnedMeshRenderer skin && skin.sharedMesh.blendShapeCount > 0)
                {
                    var face = new Face { Skin = skin };
                    for (int i = 0; i < skin.sharedMesh.blendShapeCount; i++)
                    {
                        string n = skin.sharedMesh.GetBlendShapeName(i);
                        if (n.Contains("EyeBlinkLeft")) face.BlinkL = i;
                        else if (n.Contains("EyeBlinkRight")) face.BlinkR = i;
                        else if (n.Contains("JawOpen")) face.Jaw = i;
                        else if (n.Contains("BrowDownLeft")) face.BrowL = i;
                        else if (n.Contains("BrowDownRight")) face.BrowR = i;
                    }
                    faces.Add(face);
                }
            }

            BuildShadow();
            BuildAura();

            trail = new GameObject("Trail").AddComponent<TrailRenderer>();
            trail.transform.SetParent(transform, false);
            trail.transform.localPosition = new Vector3(0, 0.9f, 0);
            trail.time = 0.25f;
            trail.sharedMaterial = effects.LineMaterial;
            trail.startColor = new Color(color.r, color.g, color.b, 0.6f);
            trail.endColor = new Color(color.r, color.g, color.b, 0);
            trail.emitting = false;

            voice = Source(false);
            loop = Source(true);
        }

        /// <summary>The dressed and animated character, also used by the character select preview.</summary>
        public static Transform CreateModel(CharacterDef def, Transform parent)
        {
            var prefab = Resources.Load<GameObject>($"Fighters/{def.Id}/model");
            var body = Instantiate(prefab, parent).transform;
            // Models are about 1.8 m; keep them exactly at the height the rules use.
            var parts = body.GetComponentsInChildren<Renderer>();
            var bounds = parts[0].bounds;
            float height = bounds.size.y / Mathf.Max(0.0001f, parent.lossyScale.y);
            if (height > 0.5f) body.localScale *= Rules.BodyHeight / height;

            var mover = body.GetComponent<Animator>();
            if (mover == null) mover = body.gameObject.AddComponent<Animator>();
            mover.runtimeAnimatorController = Resources.Load<RuntimeAnimatorController>("Generated/Fighter");
            mover.applyRootMotion = false;
            mover.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            foreach (var renderer in parts)
            {
                var materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                {
                    string source = materials[i] != null ? materials[i].name : "";
                    string part = source.Contains("opacity") ? "opacity" : source.Contains("head") ? "head" : "body";
                    var mine = Resources.Load<Material>($"Generated/{def.Id}_{part}");
                    if (mine != null) materials[i] = mine;
                }
                renderer.sharedMaterials = materials;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
            }
            return body;
        }

        /// <summary>The arena is switched off while it is being moved; start the animation and loops again.</summary>
        void OnEnable()
        {
            playing = null;
            if (loop != null) loop.clip = null;
        }

        AudioSource Source(bool looping)
        {
            var source = gameObject.AddComponent<AudioSource>();
            source.spatialBlend = 0.7f;
            source.minDistance = 1f;
            source.maxDistance = 15f;
            source.loop = looping;
            source.playOnAwake = false;
            return source;
        }

        void BuildShadow()
        {
            const int size = 64;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float d = new Vector2(x - 31.5f, y - 31.5f).magnitude / 31.5f;
                    texture.SetPixel(x, y, new Color(0, 0, 0, Mathf.Clamp01(1 - d) * 0.75f));
                }
            texture.Apply();
            var quad = Effects.Sprite3D("Contact Shadow", transform, effects.Alpha);
            quad.transform.localRotation = Quaternion.Euler(90, 0, 0);
            var renderer = quad.GetComponent<MeshRenderer>();
            renderer.material = new Material(effects.Alpha);
            renderer.material.SetTexture("_BaseMap", texture);
            renderer.material.SetColor("_BaseColor", Color.white);
            shadow = quad.transform;
        }

        void BuildAura()
        {
            var go = new GameObject("Aura");
            go.transform.SetParent(transform, false);
            go.transform.localRotation = Quaternion.Euler(-90, 0, 0);
            aura = go.AddComponent<ParticleSystem>();
            aura.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = aura.main;
            main.startLifetime = 0.6f;
            main.startSpeed = 2.2f;
            main.startSize = 0.22f;
            main.startColor = new Color(color.r, color.g, color.b, 0.6f);
            main.maxParticles = 50;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            var emission = aura.emission;
            emission.rateOverTime = 50;
            var shape = aura.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 0;
            shape.radius = 0.4f;
            go.GetComponent<ParticleSystemRenderer>().sharedMaterial = effects.Additive;
        }

        public void Bind(FighterState mine, FighterState theirs, FighterView theirView)
        {
            state = mine;
            other = theirs;
            opponent = theirView;
            playing = null;
            flash = pain = hitStop = 0;
            wasGrounded = true;
            lastYaw = mine.Yaw;
        }

        public void Play(string sound, float volume = 1f)
        {
            var clip = Audio.Clip(sound);
            if (clip != null) voice.PlayOneShot(clip, volume * Settings.EffectsVolume);
        }

        /// <summary>A short movement (take-off, landing, counter) shown while nothing more important happens.</summary>
        public void OneShot(string clip, float seconds)
        {
            oneShot = clip;
            oneShotLeft = seconds;
        }

        public void OnHit(bool heavy)
        {
            heavyHit = heavy;
            flash = 0.14f;
            pain = heavy ? 0.7f : 0.4f;
        }

        public void Freeze(float seconds) => hitStop = seconds;

        static Vector3 V(Vec3 v) => new Vector3(v.x, v.y, v.z);

        void Update()
        {
            if (state == null) return;
            float dt = Time.deltaTime;
            hitStop -= dt;
            animator.speed = hitStop > 0 ? 0 : 1;

            transform.localPosition = Vector3.Lerp(transform.localPosition, V(state.Position), 1 - Mathf.Exp(-30 * dt));
            transform.localRotation = Quaternion.Euler(0, state.Yaw, 0);

            var local = Quaternion.Euler(0, -state.Yaw, 0) * V(state.Velocity);
            float reference = state.Flying ? Rules.FlySpeed : Rules.WalkSpeed;
            blendX = Mathf.Lerp(blendX, Mathf.Clamp(local.x / reference, -1, 1), 1 - Mathf.Exp(-10 * dt));
            blendY = Mathf.Lerp(blendY, Mathf.Clamp(local.z / reference, -1, 1), 1 - Mathf.Exp(-10 * dt));

            oneShotLeft -= dt;
            // Braking: coming to a halt from speed gets its own movement.
            float now = state.Velocity.Flat.Length;
            if (state.Action == ActionState.Free && oneShotLeft <= 0)
            {
                if (state.Flying && lastSpeed > Rules.FlySpeed * 0.9f && now < lastSpeed - Rules.Acceleration * 0.4f * dt && now < Rules.FlySpeed * 0.6f)
                    OneShot("brake", 0.4f);
                else if (!state.Flying && lastSpeed > Rules.WalkSpeed * 1.2f && now < Rules.WalkSpeed * 0.5f)
                    OneShot("stop", 0.6f);
            }
            if (now > 1f && (oneShot == "brake" || oneShot == "stop") && now > lastSpeed + 0.01f) oneShotLeft = 0;
            lastSpeed = now;

            string next = Choose(local, out float x, out float y);
            animator.SetFloat(MoveX, x);
            animator.SetFloat(MoveY, y);
            bool restart = state.Action != ActionState.Free && state.ActionTime < dt + Rules.Tick && next == playing;
            if (next != playing || restart)
            {
                animator.CrossFadeInFixedTime(next, restart ? 0.05f : 0.12f, 0, 0);
                playing = next;
            }

            UpdateBodyTilt(local, dt);
            UpdateExtras(dt);
        }

        string Choose(Vector3 local, out float x, out float y)
        {
            x = blendX; y = blendY;
            float speed = new Vector2(local.x, local.z).magnitude;
            switch (state.Action)
            {
                case ActionState.Attack:
                    if (Clashing) return "clash";
                    switch (state.Attack)
                    {
                        case AttackId.EnergyBall: return "energyball";
                        case AttackId.ChargedBlast: return "chargedblast";
                        case AttackId.EnergyBeam: return "beam";
                        case AttackId.EnergyWave: return "wave";
                        case AttackId.Shockwave: return "shockwave";
                        case AttackId.Ultimate: return "ultimate";
                        case AttackId.PowerAura: return "aura";
                        default: return state.Attack.ToString();   // melee clips are named like the attacks
                    }
                case ActionState.Block:
                case ActionState.Shield: return oneShotLeft > 0 && oneShot == "counter" ? "counter" : "block";
                case ActionState.Dodge: return "dodge";
                case ActionState.Dash: return "dash";
                case ActionState.Charge: return "charge";
                case ActionState.Hit: return !heavyHit ? "hit" : state.Flying ? "knockback" : "hitheavy";
                case ActionState.Knockdown: return "knockdown";
                case ActionState.GetUp: return "getup";
                case ActionState.Victory: return "victory";
                case ActionState.Defeat: return "defeat";
            }
            if (oneShotLeft > 0) return oneShot;
            if (state.Flying || !state.Grounded)
            {
                if (state.BoostTime > 0 && speed > 1f) return "boost";
                if (local.y > 0.9f && local.y > speed) return "flyUp";
                if (local.y < -0.9f && -local.y > speed) return "flyDown";
                return "Air";
            }
            // Sideways steps reuse the forward walk; the hips turn towards the travel direction (see tilt).
            float blend = speed < 0.15f ? 0 : speed <= Rules.WalkSpeed * 1.1f ? 0.5f : 1f;
            y = local.z < -0.3f ? -0.5f : blend;
            x = 0;
            return "Ground";
        }

        void UpdateBodyTilt(Vector3 local, float dt)
        {
            float turn = Mathf.DeltaAngle(lastYaw, state.Yaw) / Mathf.Max(dt, 0.001f);
            lastYaw = state.Yaw;
            float planar = new Vector2(local.x, local.z).magnitude;
            bool airborne = state.Flying || !state.Grounded;
            bool free = state.Action == ActionState.Free;

            // Bank into turns while flying, straighten when hovering.
            bank = Mathf.Lerp(bank, airborne && free && planar > 0.5f ? Mathf.Clamp(-turn * 0.08f, -25, 25) : 0, 1 - Mathf.Exp(-6 * dt));

            float target = 0;
            if (!airborne && free && planar > 0.2f)
            {
                target = Mathf.Atan2(local.x, Mathf.Abs(local.z)) * Mathf.Rad2Deg;
                if (local.z < -0.3f) target = -target;
                target = Mathf.Clamp(target, -75, 75);
            }
            warpYaw = Mathf.Lerp(warpYaw, target, 1 - Mathf.Exp(-10 * dt));
            model.localRotation = Quaternion.Euler(0, warpYaw, bank);
        }

        void UpdateExtras(float dt)
        {
            float height = Mathf.Max(0, transform.localPosition.y);
            shadow.localPosition = new Vector3(0, -height + 0.01f, 0);
            float size = Mathf.Lerp(1.2f, 0.45f, height / Rules.ArenaCeiling);
            shadow.localScale = new Vector3(size, size, 1);

            if (state.Grounded && !wasGrounded) effects.Dust(transform.localPosition);
            wasGrounded = state.Grounded;

            bool charging = state.Action == ActionState.Charge || state.AuraTime > 0 || state.BoostTime > 0
                            || state.Action == ActionState.Shield;
            if (charging && !aura.isEmitting) aura.Play();
            else if (!charging && aura.isEmitting) aura.Stop();

            trail.emitting = state.BoostTime > 0 || state.Action == ActionState.Dash;
            trail.widthMultiplier = 0.5f * transform.lossyScale.x;

            AudioClip wanted = state.Action == ActionState.Charge ? Audio.Clip("charge")
                             : state.Action == ActionState.Shield ? Audio.Clip("shield")
                             : state.Action == ActionState.Attack && Attacks.Get(state.Attack).Kind == AttackKind.Beam
                               && state.ActionTime > Attacks.Get(state.Attack).Startup ? Audio.Clip("beam")
                             : state.Flying && state.Velocity.Length > 1.5f ? Audio.Clip("fly") : null;
            if (loop.clip != wanted)
            {
                loop.clip = wanted;
                if (wanted != null) { loop.volume = (wanted.name == "fly" ? 0.3f : 0.7f) * Settings.EffectsVolume; loop.Play(); }
                else loop.Stop();
            }

            effects.Shield(Index, state.Action == ActionState.Shield, transform.localPosition + Vector3.up * 0.95f, color);
            bool gathering = state.Action == ActionState.Charge
                             || state.Action == ActionState.Attack && state.ActionTime < Attacks.Get(state.Attack).Startup
                                && Attacks.Get(state.Attack).Kind != AttackKind.Melee;
            gatherTimer -= dt;
            if (gathering && gatherTimer <= 0)
            {
                gatherTimer = 0.03f;
                effects.Gather(transform.localPosition + Vector3.up * 1.1f, color);
            }

            flash -= dt;
            if (block == null) block = new MaterialPropertyBlock();
            block.SetColor(Emission, flash > 0 ? new Color(0.8f, 0.35f, 0.3f)
                                   : state.Action == ActionState.Shield ? color * 0.7f
                                   : state.AuraTime > 0 ? color * 0.25f : Color.black);
            foreach (var r in renderers) r.SetPropertyBlock(block);

            UpdateFace(dt);
        }

        void UpdateFace(float dt)
        {
            blinkTimer -= dt;
            if (blinkTimer < -0.12f) blinkTimer = Random.Range(1.5f, 4.5f);
            pain = Mathf.Max(0, pain - dt);
            bool down = state.Action == ActionState.Knockdown || state.Action == ActionState.Defeat;
            float lids = down || blinkTimer < 0 ? 100 : pain > 0 ? 70 : 0;
            bool shout = state.Action == ActionState.Attack || state.Action == ActionState.Charge;
            float mouth = pain > 0 ? 45 : shout ? 35 : 0;
            float frown = shout || pain > 0 ? 80 : 20;
            foreach (var face in faces)
            {
                Weight(face.Skin, face.BlinkL, lids); Weight(face.Skin, face.BlinkR, lids);
                Weight(face.Skin, face.Jaw, mouth);
                Weight(face.Skin, face.BrowL, frown); Weight(face.Skin, face.BrowR, frown);
            }
        }

        static void Weight(SkinnedMeshRenderer skin, int index, float value)
        {
            if (index >= 0) skin.SetBlendShapeWeight(index, value);
        }

        /// <summary>Head looks at the opponent; standing feet rest on the arena floor.</summary>
        public void ApplyIK(Animator a)
        {
            if (state == null || opponent == null) return;
            bool look = state.Action != ActionState.Knockdown && state.Action != ActionState.GetUp
                        && state.Action != ActionState.Defeat && !(state.Flying && state.Velocity.Flat.Length > 1f);
            a.SetLookAtWeight(look ? 0.7f : 0f, 0.15f, 0.8f, 0.9f, 0.5f);
            if (look) a.SetLookAtPosition(opponent.HeadWorld - opponent.transform.up * 0.2f * opponent.transform.lossyScale.y);

            bool plant = state.Grounded && !state.Flying && state.Action != ActionState.Knockdown
                         && state.Action != ActionState.Defeat;
            Plant(a, AvatarIKGoal.LeftFoot, plant);
            Plant(a, AvatarIKGoal.RightFoot, plant);
        }

        void Plant(Animator a, AvatarIKGoal goal, bool on)
        {
            var position = a.GetIKPosition(goal);
            float above = transform.InverseTransformPoint(position).y;
            float weight = on && above < 0.12f ? Mathf.Clamp01((0.12f - above) / 0.06f) : 0;
            a.SetIKPositionWeight(goal, weight);
            if (weight <= 0) return;
            var floor = transform.InverseTransformPoint(position);
            floor.y = 0.08f;   // ankle height
            a.SetIKPosition(goal, transform.TransformPoint(floor));
        }
    }

    /// <summary>OnAnimatorIK is only sent to the object that holds the Animator.</summary>
    public class FighterIK : MonoBehaviour
    {
        public FighterView Owner;
        Animator animator;

        void OnAnimatorIK(int layer)
        {
            if (animator == null) animator = GetComponent<Animator>();
            if (Owner != null) Owner.ApplyIK(animator);
        }
    }
}
