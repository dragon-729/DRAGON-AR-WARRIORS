using System;

namespace DAW.Core
{
    /// <summary>Engine independent vector. +X right, +Y up, +Z forward.</summary>
    public struct Vec3
    {
        public float x, y, z;

        public Vec3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }

        public static readonly Vec3 Zero = new Vec3(0, 0, 0);
        public static readonly Vec3 Up = new Vec3(0, 1, 0);
        public static readonly Vec3 Forward = new Vec3(0, 0, 1);

        public static Vec3 operator +(Vec3 a, Vec3 b) => new Vec3(a.x + b.x, a.y + b.y, a.z + b.z);
        public static Vec3 operator -(Vec3 a, Vec3 b) => new Vec3(a.x - b.x, a.y - b.y, a.z - b.z);
        public static Vec3 operator -(Vec3 a) => new Vec3(-a.x, -a.y, -a.z);
        public static Vec3 operator *(Vec3 a, float s) => new Vec3(a.x * s, a.y * s, a.z * s);

        public float Length => (float)Math.Sqrt(x * x + y * y + z * z);
        public float SqrLength => x * x + y * y + z * z;
        public Vec3 Flat => new Vec3(x, 0, z);

        public Vec3 Normalized
        {
            get { float l = Length; return l > 1e-5f ? this * (1f / l) : Zero; }
        }

        public Vec3 ClampLength(float max)
        {
            float l = Length;
            return l > max && l > 0 ? this * (max / l) : this;
        }

        public static float Dot(Vec3 a, Vec3 b) => a.x * b.x + a.y * b.y + a.z * b.z;
        public static float Distance(Vec3 a, Vec3 b) => (a - b).Length;
        public static Vec3 Lerp(Vec3 a, Vec3 b, float t) => a + (b - a) * MathD.Clamp01(t);

        public static Vec3 MoveTowards(Vec3 from, Vec3 to, float maxDelta)
        {
            Vec3 d = to - from;
            float l = d.Length;
            return l <= maxDelta || l < 1e-6f ? to : from + d * (maxDelta / l);
        }

        /// <summary>Shortest distance from point p to segment ab.</summary>
        public static float DistanceToSegment(Vec3 p, Vec3 a, Vec3 b)
        {
            Vec3 ab = b - a;
            float len = ab.SqrLength;
            float t = len > 1e-6f ? MathD.Clamp01(Dot(p - a, ab) / len) : 0f;
            return Distance(p, a + ab * t);
        }

        public override string ToString() => $"({x:0.00}, {y:0.00}, {z:0.00})";
    }

    public static class MathD
    {
        public static float Clamp(float v, float min, float max) => v < min ? min : (v > max ? max : v);
        public static float Clamp01(float v) => Clamp(v, 0f, 1f);
        public static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);

        /// <summary>Yaw in degrees of a direction, 0 = +Z, positive towards +X.</summary>
        public static float Yaw(Vec3 dir) => (float)(Math.Atan2(dir.x, dir.z) * 180.0 / Math.PI);

        public static Vec3 FromYaw(float deg)
        {
            double r = deg * Math.PI / 180.0;
            return new Vec3((float)Math.Sin(r), 0, (float)Math.Cos(r));
        }

        public static float DeltaAngle(float from, float to)
        {
            float d = (to - from) % 360f;
            if (d > 180f) d -= 360f;
            if (d < -180f) d += 360f;
            return d;
        }

        public static float MoveTowardsAngle(float from, float to, float maxDelta)
        {
            float d = DeltaAngle(from, to);
            return Math.Abs(d) <= maxDelta ? to : from + Math.Sign(d) * maxDelta;
        }
    }
}
