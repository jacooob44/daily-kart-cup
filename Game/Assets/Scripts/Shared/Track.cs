using System;

namespace DailyKartCup.Core
{
    /// <summary>
    /// A line the kart must cross, going forwards. Gate 0 is the start/finish line,
    /// the others are checkpoints, in driving order.
    /// </summary>
    public struct Gate
    {
        public int PointIndex;
        public Vec2 Left;
        public Vec2 Right;
        /// <summary>Direction of travel through the gate.</summary>
        public Vec2 Forward;
    }

    /// <summary>
    /// A closed loop track: a centre line of evenly spaced points, a width, and gates.
    /// Point 0 is the start/finish line. Driving direction = increasing point index.
    /// </summary>
    public sealed class Track
    {
        /// <summary>
        /// Run-off: metres between the white line at the road's edge and the barrier.
        /// Like a real circuit, you can drive there, but it doesn't count (see TrackLimit).
        /// </summary>
        public const float BarrierMargin = 4f;

        /// <summary>Half the kart's width. Used for track limits: a kart is "off" once all four wheels are past the line.</summary>
        public const float KartHalfWidth = 0.75f;

        public int Seed { get; }
        public float Width { get; }
        public float Spacing { get; }
        public Vec2[] Points { get; }
        public Gate[] Gates { get; }

        public int Count => Points.Length;
        public float Length => Points.Length * Spacing;
        public float HalfWidth => Width * 0.5f;

        /// <summary>
        /// Track limits, like Formula 1: the white lines are the edge of the track. Once the
        /// kart's centre is this far from the centre line, all four wheels are past the line
        /// and the lap doesn't count.
        /// </summary>
        public float TrackLimit => HalfWidth + KartHalfWidth;

        public Vec2 StartPosition => Points[0];
        public float StartYawDegrees => Direction(0).YawDegrees;

        public Track(int seed, Vec2[] points, float width, float spacing, int checkpointCount)
        {
            if (points == null || points.Length < 8) throw new ArgumentException("A track needs at least 8 points.");
            Seed = seed;
            Points = points;
            Width = width;
            Spacing = spacing;

            Gates = new Gate[checkpointCount + 1];
            for (int g = 0; g < Gates.Length; g++)
            {
                int index = g * points.Length / Gates.Length;
                Vec2 forward = Direction(index);
                Vec2 halfSpan = forward.Right * (HalfWidth + BarrierMargin + 1f);
                Gates[g] = new Gate
                {
                    PointIndex = index,
                    Left = points[index] - halfSpan,
                    Right = points[index] + halfSpan,
                    Forward = forward,
                };
            }
        }

        public Vec2 Point(int i) => Points[Wrap(i)];

        /// <summary>Direction of travel at point i.</summary>
        public Vec2 Direction(int i) => (Point(i + 1) - Point(i - 1)).Normalized;

        public int Wrap(int i)
        {
            int n = Points.Length;
            return ((i % n) + n) % n;
        }

        /// <summary>How far p is from the centre line (0 = in the middle of the road).</summary>
        public float DistanceToCenterline(Vec2 p) => DistanceToCenterline(p, out _);

        public float DistanceToCenterline(Vec2 p, out int nearestIndex)
        {
            float best = float.MaxValue;
            nearestIndex = 0;
            for (int i = 0; i < Points.Length; i++)
            {
                float d = Vec2.DistanceToSegment(p, Points[i], Point(i + 1));
                if (d < best)
                {
                    best = d;
                    nearestIndex = i;
                }
            }
            return best;
        }
    }
}
