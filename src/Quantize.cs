using System;
using UnityEngine;

namespace GearBlocksMultiplayer
{
    internal static class Quantize
    {
        public const float PositionStep = 0.0005f;
        public const float PositionRange = 16f;
        private const float RotRange = 0.70710678f;
        private const int RotMax = 32767;

        /// <summary>"Smallest three" encoding on 6 bytes (about 0.005 degree of error).</summary>
        public static void WriteRotation(Writer w, Quaternion q)
        {
            Span<float> c = stackalloc float[4] { q.x, q.y, q.z, q.w };
            int big = 0;
            for (int i = 1; i < 4; i++) if (Math.Abs(c[i]) > Math.Abs(c[big])) big = i;
            float sign = c[big] < 0 ? -1 : 1;
            ulong bits = (ulong)big;
            for (int i = 0; i < 4; i++)
            {
                if (i == big) continue;
                float v = Math.Clamp(c[i] * sign / RotRange, -1f, 1f);
                bits = (bits << 15) | (uint)Math.Clamp((int)Math.Round((v * 0.5f + 0.5f) * RotMax), 0, RotMax);
            }
            w.Write((ushort)(bits >> 32)); w.Write((uint)bits);
        }

        public static Quaternion ReadRotation(Reader r)
        {
            ulong bits = ((ulong)r.ReadUInt16() << 32) | r.ReadUInt32();
            int big = (int)((bits >> 45) & 3);
            Span<float> c = stackalloc float[4];
            float sum = 0;
            int shift = 30;
            for (int i = 0; i < 4; i++)
            {
                if (i == big) continue;
                float v = (((bits >> shift) & RotMax) / (float)RotMax * 2f - 1f) * RotRange;
                c[i] = v; sum += v * v; shift -= 15;
            }
            c[big] = (float)Math.Sqrt(Math.Max(0f, 1f - sum));
            return new Quaternion(c[0], c[1], c[2], c[3]);
        }

        public static void WriteVector(Writer w, Vector3 v) { w.Write(v.x); w.Write(v.y); w.Write(v.z); }

        public static Vector3 ReadVector(Reader r)
        {
            var v = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            if (!IsFinite(v)) throw new System.IO.InvalidDataException("Bad vector");
            return v;
        }

        /// <summary>Half precision, for velocities.</summary>
        public static void WriteSmallVector(Writer w, Vector3 v)
        {
            w.Write(BitConverter.HalfToInt16Bits((Half)v.x)); w.Write(BitConverter.HalfToInt16Bits((Half)v.y)); w.Write(BitConverter.HalfToInt16Bits((Half)v.z));
        }

        public static Vector3 ReadSmallVector(Reader r)
        {
            var v = new Vector3((float)BitConverter.Int16BitsToHalf(r.ReadInt16()), (float)BitConverter.Int16BitsToHalf(r.ReadInt16()), (float)BitConverter.Int16BitsToHalf(r.ReadInt16()));
            if (!IsFinite(v)) throw new System.IO.InvalidDataException("Bad vector");
            return v;
        }

        public static bool IsFinite(Vector3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);
    }
}
