using System;
using UnityEngine;

namespace GearBlocksMultiplayer
{
    /// <summary>Rigid transform. The maths are done here rather than through interop, which costs a native call per operator.</summary>
    internal struct Pose3
    {
        public Vector3 P;
        public Quaternion R;
        public Pose3(Vector3 p, Quaternion r) { P = p; R = r; }

        public static Quaternion Mul(Quaternion a, Quaternion b) => new Quaternion(
            a.w * b.x + a.x * b.w + a.y * b.z - a.z * b.y,
            a.w * b.y + a.y * b.w + a.z * b.x - a.x * b.z,
            a.w * b.z + a.z * b.w + a.x * b.y - a.y * b.x,
            a.w * b.w - a.x * b.x - a.y * b.y - a.z * b.z);

        public static Quaternion Conj(Quaternion q) => new Quaternion(-q.x, -q.y, -q.z, q.w);

        public static Vector3 Rotate(Quaternion q, Vector3 v)
        {
            float tx = 2 * (q.y * v.z - q.z * v.y), ty = 2 * (q.z * v.x - q.x * v.z), tz = 2 * (q.x * v.y - q.y * v.x);
            return new Vector3(
                v.x + q.w * tx + q.y * tz - q.z * ty,
                v.y + q.w * ty + q.z * tx - q.x * tz,
                v.z + q.w * tz + q.x * ty - q.y * tx);
        }

        public static Vector3 Add(Vector3 a, Vector3 b) => new Vector3(a.x + b.x, a.y + b.y, a.z + b.z);
        public static Vector3 Sub(Vector3 a, Vector3 b) => new Vector3(a.x - b.x, a.y - b.y, a.z - b.z);
        public static float SqrLength(Vector3 a) => a.x * a.x + a.y * a.y + a.z * a.z;

        /// <summary>this * child: the world pose of a child given in local space.</summary>
        public Pose3 Transform(Pose3 child) => new Pose3(Add(P, Rotate(R, child.P)), Normalize(Mul(R, child.R)));

        /// <summary>The pose of <paramref name="world"/> relative to this one.</summary>
        public Pose3 Relative(Pose3 world)
        {
            var inv = Conj(R);
            return new Pose3(Rotate(inv, Sub(world.P, P)), Normalize(Mul(inv, world.R)));
        }

        /// <summary>Pose of the parent, given the world pose of a child and its local pose.</summary>
        public static Pose3 ParentOf(Pose3 childWorld, Pose3 childLocal)
        {
            var r = Normalize(Mul(childWorld.R, Conj(childLocal.R)));
            return new Pose3(Sub(childWorld.P, Rotate(r, childLocal.P)), r);
        }

        public static Quaternion Normalize(Quaternion q)
        {
            float l = (float)Math.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
            return l < 1e-6f ? new Quaternion(0, 0, 0, 1) : new Quaternion(q.x / l, q.y / l, q.z / l, q.w / l);
        }

        public static Pose3 Lerp(Pose3 a, Pose3 b, float t)
        {
            float dot = a.R.x * b.R.x + a.R.y * b.R.y + a.R.z * b.R.z + a.R.w * b.R.w, s = dot < 0 ? -t : t, u = 1 - t;
            return new Pose3(
                new Vector3(a.P.x + (b.P.x - a.P.x) * t, a.P.y + (b.P.y - a.P.y) * t, a.P.z + (b.P.z - a.P.z) * t),
                Normalize(new Quaternion(a.R.x * u + b.R.x * s, a.R.y * u + b.R.y * s, a.R.z * u + b.R.z * s, a.R.w * u + b.R.w * s)));
        }

        /// <summary>1 - |cos(half angle)|: 0 when both rotations are the same.</summary>
        public static float AngleError(Quaternion a, Quaternion b) => 1 - Math.Abs(a.x * b.x + a.y * b.y + a.z * b.z + a.w * b.w);

        public static bool Near(Pose3 a, Pose3 b, float dist, float angleError) =>
            SqrLength(Sub(a.P, b.P)) <= dist * dist && AngleError(a.R, b.R) <= angleError;
    }
}
