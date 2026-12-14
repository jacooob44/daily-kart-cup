using System;

namespace DailyKartCup.Core
{
    /// <summary>
    /// A 2D point/vector on the ground plane: X = Unity's x, Z = Unity's z.
    /// We use our own type (not UnityEngine.Vector2) so this code also runs on the server.
    /// </summary>
    [Serializable]
    public struct Vec2 : IEquatable<Vec2>
    {
        public float X;
        public float Z;

        public Vec2(float x, float z)
        {
            X = x;
            Z = z;
        }

        public float Length => (float)Math.Sqrt(X * X + Z * Z);
        public float LengthSquared => X * X + Z * Z;

        public Vec2 Normalized
        {
            get
            {
                float len = Length;
                return len > 1e-6f ? new Vec2(X / len, Z / len) : new Vec2(0f, 0f);
            }
        }

        /// <summary>The direction 90 degrees clockwise when seen from above (to the right of travel).</summary>
        public Vec2 Right => new Vec2(Z, -X);

        /// <summary>Heading in Unity degrees: 0 = +Z, 90 = +X.</summary>
        public float YawDegrees => (float)(Math.Atan2(X, Z) * 180.0 / Math.PI);

        public static Vec2 FromYawDegrees(float yaw)
        {
            double r = yaw * Math.PI / 180.0;
            return new Vec2((float)Math.Sin(r), (float)Math.Cos(r));
        }

        public static Vec2 operator +(Vec2 a, Vec2 b) => new Vec2(a.X + b.X, a.Z + b.Z);
        public static Vec2 operator -(Vec2 a, Vec2 b) => new Vec2(a.X - b.X, a.Z - b.Z);
        public static Vec2 operator *(Vec2 a, float s) => new Vec2(a.X * s, a.Z * s);
        public static Vec2 operator *(float s, Vec2 a) => new Vec2(a.X * s, a.Z * s);

        public static float Dot(Vec2 a, Vec2 b) => a.X * b.X + a.Z * b.Z;

        /// <summary>2D cross product (z-component). Sign tells which side b is of a.</summary>
        public static float Cross(Vec2 a, Vec2 b) => a.X * b.Z - a.Z * b.X;

        public static float Distance(Vec2 a, Vec2 b) => (a - b).Length;

        public static Vec2 Lerp(Vec2 a, Vec2 b, float t) => a + (b - a) * t;

        /// <summary>Shortest distance from point p to the segment a-b.</summary>
        public static float DistanceToSegment(Vec2 p, Vec2 a, Vec2 b)
        {
            Vec2 ab = b - a;
            float lenSq = ab.LengthSquared;
            if (lenSq < 1e-9f) return Distance(p, a);
            float t = Dot(p - a, ab) / lenSq;
            t = t < 0f ? 0f : (t > 1f ? 1f : t);
            return Distance(p, a + ab * t);
        }

        /// <summary>True if segment p1-p2 crosses segment q1-q2.</summary>
        public static bool SegmentsIntersect(Vec2 p1, Vec2 p2, Vec2 q1, Vec2 q2)
        {
            float d1 = Cross(q2 - q1, p1 - q1);
            float d2 = Cross(q2 - q1, p2 - q1);
            float d3 = Cross(p2 - p1, q1 - p1);
            float d4 = Cross(p2 - p1, q2 - p1);
            return ((d1 > 0f && d2 <= 0f) || (d1 <= 0f && d2 > 0f)) &&
                   ((d3 > 0f && d4 <= 0f) || (d3 <= 0f && d4 > 0f));
        }

        public bool Equals(Vec2 other) => X.Equals(other.X) && Z.Equals(other.Z);
        public override bool Equals(object obj) => obj is Vec2 other && Equals(other);
        public override int GetHashCode() => (X.GetHashCode() * 397) ^ Z.GetHashCode();
        public override string ToString() => $"({X:0.00}, {Z:0.00})";
    }
}
