using System;
using System.IO;

namespace DAW.Core.Net
{
    /// <summary>Packet layout shared by host, guest and relay.</summary>
    public enum Msg : byte { Discover = 1, Announce, Join, Welcome, Reject, Lobby, Input, Snapshot, Bye }

    public static class Wire
    {
        public const int Port = 47777;
        public const int RelayPort = 47778;
        public const byte Version = 1;
        public const int MaxPacket = 1400;
        static readonly byte[] Magic = { (byte)'D', (byte)'A', (byte)'W', Version };

        public static byte[] Pack(Msg type, Action<BinaryWriter> body = null)
        {
            using var stream = new MemoryStream();
            using var w = new BinaryWriter(stream);
            w.Write(Magic);
            w.Write((byte)type);
            body?.Invoke(w);
            w.Flush();
            return stream.ToArray();
        }

        /// <summary>False for anything that is not a packet of this game and version.</summary>
        public static bool TryOpen(byte[] data, out Msg type, out BinaryReader reader)
        {
            type = 0; reader = null;
            if (data == null || data.Length < 5 || data.Length > MaxPacket) return false;
            for (int i = 0; i < 4; i++) if (data[i] != Magic[i]) return false;
            type = (Msg)data[4];
            reader = new BinaryReader(new MemoryStream(data, 5, data.Length - 5));
            return true;
        }

        public static void Write(this BinaryWriter w, Vec3 v) { w.Write(v.x); w.Write(v.y); w.Write(v.z); }

        /// <summary>Reads a float from the network; rejects NaN and infinity.</summary>
        public static float ReadFinite(this BinaryReader r)
        {
            float v = r.ReadSingle();
            if (float.IsNaN(v) || float.IsInfinity(v)) throw new InvalidDataException("bad number");
            return v;
        }

        public static Vec3 ReadVec(this BinaryReader r) => new Vec3(r.ReadFinite(), r.ReadFinite(), r.ReadFinite());

        public static string ReadName(this BinaryReader r)
        {
            var s = r.ReadString();
            return s.Length > 16 ? s.Substring(0, 16) : s;
        }

        public static void WriteInput(BinaryWriter w, InputState i)
        {
            w.Write(i.Move);
            w.Write(i.Vertical);
            w.Write((byte)i.Held);
            w.Write(i.TapTarget);
            w.Write(i.Presses);
        }

        public static void ReadInput(BinaryReader r, InputState i)
        {
            var move = r.ReadVec();
            float vertical = r.ReadFinite();
            var held = (Held)r.ReadByte();
            var tap = r.ReadVec();
            var presses = r.ReadBytes(i.Presses.Length);
            if (presses.Length != i.Presses.Length) throw new EndOfStreamException();
            i.Move = move.ClampLength(1f);
            i.Vertical = MathD.Clamp(vertical, -1f, 1f);
            i.Held = held;
            i.TapTarget = tap;
            Array.Copy(presses, i.Presses, presses.Length);
        }
    }
}
