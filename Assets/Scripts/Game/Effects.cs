using System.Collections.Generic;
using DAW.Core;
using UnityEngine;

namespace DAW.Game
{
    /// <summary>Pooled, mobile friendly effects. Everything lives in arena space so it scales with the fighters.</summary>
    public class Effects : MonoBehaviour
    {
        public Material Additive, Alpha, LineMaterial;
        public Transform Root;

        ParticleSystem sparks, smoke;
        readonly Dictionary<int, Transform> orbs = new Dictionary<int, Transform>();
        readonly Stack<Transform> orbPool = new Stack<Transform>();
        readonly Beam[] beams = new Beam[2];
        Transform marker, clash;
        readonly Transform[] shields = new Transform[2];
        class Pulse { public Transform What; public float Age, Life, From, To; public Color Color; public LineRenderer Ring; }
        readonly List<Pulse> pulses = new List<Pulse>();
        static Mesh sphere;

        class Beam
        {
            public LineRenderer Core, Glow;
            public Transform Head;
        }

        public void Build(Transform root)
        {
            Root = root;
            sparks = Particles("Sparks", Additive, 0.35f, 4f, 0.09f, 200);
            smoke = Particles("Smoke", Alpha, 0.8f, 0.7f, 0.5f, 60);
            for (int i = 0; i < 2; i++)
            {
                beams[i] = new Beam { Core = Line("BeamCore", 0.18f), Glow = Line("BeamGlow", 0.55f), Head = Glow("BeamHead") };
                SetBeam(i, false, Vector3.zero, Vector3.zero, Color.white, 1);
            }
            for (int i = 0; i < 2; i++)
            {
                shields[i] = Sphere("Shield " + i).transform;
                shields[i].gameObject.SetActive(false);
            }
            clash = Glow("Clash");
            clash.gameObject.SetActive(false);
            var ring = ARStage.Ring("Destination", 0.3f, 0.04f, LineMaterial, new Color(0.3f, 1f, 1f));
            ring.transform.SetParent(Root, false);
            marker = ring.transform;
            marker.gameObject.SetActive(false);
        }

        ParticleSystem Particles(string name, Material material, float life, float speed, float size, int max)
        {
            var go = new GameObject(name);
            go.transform.SetParent(Root, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = false;
            main.playOnAwake = false;
            main.startLifetime = life;
            main.startSpeed = speed;
            main.startSize = size;
            main.maxParticles = max;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            var emission = ps.emission;
            emission.enabled = false;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.1f;
            var fade = ps.colorOverLifetime;
            fade.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                             new[] { new GradientAlphaKey(1, 0), new GradientAlphaKey(0, 1) });
            fade.color = gradient;
            go.GetComponent<ParticleSystemRenderer>().sharedMaterial = material;
            return ps;
        }

        LineRenderer Line(string name, float width)
        {
            var line = new GameObject(name).AddComponent<LineRenderer>();
            line.transform.SetParent(Root, false);
            line.useWorldSpace = true;
            line.positionCount = 2;
            line.numCapVertices = 6;
            line.widthMultiplier = width;
            line.sharedMaterial = LineMaterial;
            return line;
        }

        Transform Glow(string name)
        {
            var go = Sprite3D(name, Root, Additive);   // camera facing glow
            go.AddComponent<FaceCamera>();
            return go.transform;
        }

        static Mesh quad;

        /// <summary>A flat textured square for glows and the contact shadow (not a stand-in for any model).</summary>
        public static GameObject Sprite3D(string name, Transform parent, Material material)
        {
            if (quad == null)
            {
                quad = new Mesh
                {
                    vertices = new[] { new Vector3(-0.5f, -0.5f), new Vector3(0.5f, -0.5f), new Vector3(-0.5f, 0.5f), new Vector3(0.5f, 0.5f) },
                    uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) },
                    colors = new[] { Color.white, Color.white, Color.white, Color.white },
                    triangles = new[] { 0, 2, 1, 2, 3, 1 }
                };
                quad.RecalculateNormals();
            }
            var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(parent, false);
            go.GetComponent<MeshFilter>().sharedMesh = quad;
            go.GetComponent<MeshRenderer>().sharedMaterial = material;
            return go;
        }

        public void Burst(Vector3 local, Color color, int count, bool withSmoke = false)
        {
            var emit = new ParticleSystem.EmitParams { position = local, startColor = color, applyShapeToPosition = true };
            sparks.Emit(emit, count);
            if (!withSmoke) return;
            emit.startColor = new Color(0.35f, 0.32f, 0.3f, 0.5f);
            smoke.Emit(emit, count / 4);
        }

        public void Dust(Vector3 local)
        {
            var emit = new ParticleSystem.EmitParams { position = local, startColor = new Color(0.7f, 0.65f, 0.55f, 0.4f), applyShapeToPosition = true };
            smoke.Emit(emit, 8);
        }

        public void SetBeam(int index, bool on, Vector3 from, Vector3 to, Color color, float width)
        {
            var b = beams[index];
            b.Core.enabled = b.Glow.enabled = on;
            b.Head.gameObject.SetActive(on);
            if (!on) return;
            float scale = Root.lossyScale.x;
            float pulse = 1f + Mathf.Sin(Time.time * 40f) * 0.12f;
            b.Core.widthMultiplier = width * 0.35f * scale * pulse;
            b.Glow.widthMultiplier = width * scale * pulse;
            b.Core.startColor = b.Core.endColor = Color.white;
            var soft = new Color(color.r, color.g, color.b, 0.55f);
            b.Glow.startColor = b.Glow.endColor = soft;
            b.Core.SetPosition(0, from); b.Core.SetPosition(1, to);
            b.Glow.SetPosition(0, from); b.Glow.SetPosition(1, to);
            b.Head.position = from;
            b.Head.localScale = Vector3.one * width * 1.8f * pulse;
            Tint(b.Head, color);
        }

        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        MaterialPropertyBlock block;

        void Tint(Transform t, Color c)
        {
            if (block == null) block = new MaterialPropertyBlock();
            block.SetColor(BaseColor, c);
            t.GetComponent<MeshRenderer>().SetPropertyBlock(block);
        }

        /// <summary>Keeps one pooled glow per projectile in the match.</summary>
        public void SyncProjectiles(List<Projectile> list, Match match)
        {
            var alive = new HashSet<int>();
            foreach (var p in list)
            {
                alive.Add(p.Id);
                if (!orbs.TryGetValue(p.Id, out var orb))
                {
                    orb = orbPool.Count > 0 ? orbPool.Pop() : Glow("Orb");
                    orb.gameObject.SetActive(true);
                    var def = match.Fighters[p.Owner].Def;
                    Tint(orb, new Color(def.AuraR, def.AuraG, def.AuraB));
                    orb.localScale = Vector3.one * Attacks.Get(p.Attack).Radius * 3f;
                    orbs[p.Id] = orb;
                }
                orb.localPosition = new Vector3(p.Position.x, p.Position.y, p.Position.z);
                if (Random.value < 0.4f)
                {
                    var d = match.Fighters[p.Owner].Def;
                    Burst(orb.localPosition, new Color(d.AuraR, d.AuraG, d.AuraB, 0.7f), 1);   // flight trail
                }
            }
            var gone = new List<int>();
            foreach (var pair in orbs)
                if (!alive.Contains(pair.Key)) gone.Add(pair.Key);
            foreach (var id in gone)
            {
                orbs[id].gameObject.SetActive(false);
                orbPool.Push(orbs[id]);
                orbs.Remove(id);
            }
        }

        GameObject Sphere(string name)
        {
            if (sphere == null)
            {
                const int rings = 10, slices = 20;
                var v = new List<Vector3>();
                var uv = new List<Vector2>();
                var colors = new List<Color>();
                var t = new List<int>();
                for (int r = 0; r <= rings; r++)
                    for (int c = 0; c <= slices; c++)
                    {
                        float polar = Mathf.PI * r / rings, around = 2 * Mathf.PI * c / slices;
                        v.Add(new Vector3(Mathf.Sin(polar) * Mathf.Cos(around), Mathf.Cos(polar), Mathf.Sin(polar) * Mathf.Sin(around)) * 0.5f);
                        uv.Add(new Vector2((float)c / slices, (float)r / rings));
                        colors.Add(Color.white);
                    }
                for (int r = 0; r < rings; r++)
                    for (int c = 0; c < slices; c++)
                    {
                        int a = r * (slices + 1) + c, b = a + slices + 1;
                        t.AddRange(new[] { a, a + 1, b, a + 1, b + 1, b });
                    }
                sphere = new Mesh();
                sphere.SetVertices(v);
                sphere.SetUVs(0, uv);
                sphere.SetColors(colors);
                sphere.SetTriangles(t, 0);
                sphere.RecalculateNormals();
            }
            var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(Root, false);
            go.GetComponent<MeshFilter>().sharedMesh = sphere;
            go.GetComponent<MeshRenderer>().sharedMaterial = LineMaterial;   // soft bright band around the middle
            return go;
        }

        public void Shield(int index, bool on, Vector3 local, Color color)
        {
            var s = shields[index];
            s.gameObject.SetActive(on);
            if (!on) return;
            s.localPosition = local;
            s.localScale = new Vector3(1.6f, 2.2f, 1.6f) * (1f + Mathf.Sin(Time.time * 9f) * 0.03f);
            s.localRotation = Quaternion.Euler(0, Time.time * 90f, 0);
            Tint(s, new Color(color.r, color.g, color.b, 0.4f));
        }

        public void Clash(bool on, Vector3 world, float size)
        {
            clash.gameObject.SetActive(on);
            if (!on) return;
            clash.position = world;
            clash.localScale = Vector3.one * size * (1f + Mathf.Sin(Time.time * 55f) * 0.18f);
            Tint(clash, Color.white);
            var local = Root.InverseTransformPoint(world);
            Burst(local, new Color(1f, 0.95f, 0.7f), 3);
        }

        /// <summary>A flash that grows and fades: explosions and the start of big attacks.</summary>
        public void Flash(Vector3 local, Color color, float from, float to, float life = 0.3f)
        {
            var glow = Glow("Flash");
            glow.localPosition = local;
            pulses.Add(new Pulse { What = glow, Life = life, From = from, To = to, Color = color });
        }

        /// <summary>A ring that races outwards (shockwave).</summary>
        public void Wave(Vector3 local, Color color, float radius)
        {
            var ring = ARStage.Ring("Shock Ring", 1f, 0.12f, LineMaterial, color);
            ring.transform.SetParent(Root, false);
            ring.transform.localPosition = local;
            pulses.Add(new Pulse { What = ring.transform, Ring = ring, Life = 0.4f, From = 0.2f, To = radius, Color = color });
        }

        /// <summary>A spark that is drawn inwards while a fighter gathers energy.</summary>
        public void Gather(Vector3 local, Color color)
        {
            var from = Random.onUnitSphere * 1.1f;
            var emit = new ParticleSystem.EmitParams
            {
                position = local + from, velocity = -from * 2.6f, startColor = color, startLifetime = 0.4f, startSize = 0.06f
            };
            sparks.Emit(emit, 1);
        }

        void Update()
        {
            for (int i = pulses.Count - 1; i >= 0; i--)
            {
                var p = pulses[i];
                p.Age += Time.deltaTime;
                float t = p.Age / p.Life;
                if (t >= 1)
                {
                    Destroy(p.What.gameObject);
                    pulses.RemoveAt(i);
                    continue;
                }
                float size = Mathf.Lerp(p.From, p.To, Mathf.Sqrt(t));
                p.What.localScale = Vector3.one * size;
                var c = new Color(p.Color.r, p.Color.g, p.Color.b, p.Color.a * (1 - t));
                if (p.Ring != null)
                {
                    p.Ring.startColor = p.Ring.endColor = c;
                    p.Ring.widthMultiplier = 0.12f * Root.lossyScale.x;
                }
                else Tint(p.What, c);
            }
        }

        public void Clear()
        {
            foreach (var p in pulses) Destroy(p.What.gameObject);
            pulses.Clear();
            foreach (var orb in orbs.Values)
            {
                orb.gameObject.SetActive(false);
                orbPool.Push(orb);
            }
            orbs.Clear();
            for (int i = 0; i < 2; i++)
            {
                SetBeam(i, false, Vector3.zero, Vector3.zero, Color.white, 1);
                shields[i].gameObject.SetActive(false);
            }
            clash.gameObject.SetActive(false);
            marker.gameObject.SetActive(false);
        }

        public void Destination(bool on, Vector3 local)
        {
            marker.gameObject.SetActive(on);
            if (!on) return;
            marker.localPosition = local;
            marker.localScale = Vector3.one * (1f + Mathf.Sin(Time.time * 6f) * 0.15f);
        }
    }

    public class FaceCamera : MonoBehaviour
    {
        void LateUpdate()
        {
            var cam = Camera.main;
            if (cam != null) transform.rotation = cam.transform.rotation;
        }
    }
}
