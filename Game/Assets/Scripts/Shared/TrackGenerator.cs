using System;
using System.Collections.Generic;

namespace DailyKartCup.Core
{
    /// <summary>
    /// Turns a seed into a kart track. Same seed = same track, on every machine.
    ///
    /// How it works:
    ///   1. Place 8-12 "control points" in a rough circle, each at a random distance
    ///      from the centre. Because the angles keep increasing, the loop can't cross itself.
    ///   2. Draw a smooth curve through them (Catmull-Rom spline).
    ///   3. Re-sample the curve so points are evenly spaced (every 2 m).
    ///   4. Reject tracks with corners that are too tight or parts that run too close
    ///      to each other, and try again with the next random numbers.
    ///   5. Rotate the point list so the start line sits on the straightest section.
    /// </summary>
    public static class TrackGenerator
    {
        public const float DefaultWidth = 12f;
        public const float DefaultSpacing = 2f;
        public const int CheckpointCount = 3;

        const int MaxAttempts = 50;
        const float MinCornerRadius = 11f;

        public static Track Generate(int seed, float width = DefaultWidth)
        {
            for (int attempt = 0; attempt < MaxAttempts; attempt++)
            {
                var rng = new DeterministicRandom(((ulong)(uint)seed << 16) ^ (ulong)attempt);
                Vec2[] control = MakeControlPoints(rng);
                List<Vec2> smooth = CatmullRomLoop(control, 24);
                Vec2[] points = Resample(smooth, DefaultSpacing);

                if (!IsDrivable(points, width, DefaultSpacing)) continue;

                points = RotateStartToStraightest(points);
                return new Track(seed, points, width, DefaultSpacing, CheckpointCount);
            }

            // Practically never happens, but a game must never crash on a bad day.
            return Oval(seed, width);
        }

        static Vec2[] MakeControlPoints(DeterministicRandom rng)
        {
            int count = rng.Range(8, 13);
            float baseRadius = rng.Range(75f, 115f);
            float stretch = rng.Range(1.0f, 1.5f);
            float rotation = rng.Range(0f, (float)(Math.PI * 2));

            var points = new Vec2[count];
            for (int i = 0; i < count; i++)
            {
                double angle = rotation + Math.PI * 2 * (i + rng.Range(-0.3f, 0.3f)) / count;
                float radius = baseRadius * rng.Range(0.55f, 1.2f);
                // Negative angle direction so the loop runs clockwise seen from above:
                // most corners then turn right, like a lot of real kart tracks.
                points[i] = new Vec2((float)(Math.Cos(-angle) * radius * stretch), (float)(Math.Sin(-angle) * radius));
            }
            return points;
        }

        /// <summary>Smooth closed curve through every control point.</summary>
        static List<Vec2> CatmullRomLoop(Vec2[] p, int samplesPerSegment)
        {
            int n = p.Length;
            var result = new List<Vec2>(n * samplesPerSegment);
            for (int i = 0; i < n; i++)
            {
                Vec2 p0 = p[(i - 1 + n) % n], p1 = p[i], p2 = p[(i + 1) % n], p3 = p[(i + 2) % n];
                for (int s = 0; s < samplesPerSegment; s++)
                {
                    float t = s / (float)samplesPerSegment;
                    float t2 = t * t, t3 = t2 * t;
                    result.Add(0.5f * (
                        (2f * p1) +
                        (p2 - p0) * t +
                        (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 +
                        (3f * p1 - p0 - 3f * p2 + p3) * t3));
                }
            }
            return result;
        }

        /// <summary>Walk along the curve and drop a point every `spacing` metres.</summary>
        static Vec2[] Resample(List<Vec2> curve, float spacing)
        {
            float total = 0f;
            for (int i = 0; i < curve.Count; i++) total += Vec2.Distance(curve[i], curve[(i + 1) % curve.Count]);

            // Round so the loop closes with an exact spacing.
            int count = Math.Max(8, (int)Math.Round(total / spacing));
            float step = total / count;

            var result = new Vec2[count];
            int seg = 0;
            float segStart = 0f;
            float segLength = Vec2.Distance(curve[0], curve[1 % curve.Count]);
            for (int k = 0; k < count; k++)
            {
                float target = k * step;
                while (segStart + segLength < target && seg < curve.Count - 1)
                {
                    segStart += segLength;
                    seg++;
                    segLength = Vec2.Distance(curve[seg], curve[(seg + 1) % curve.Count]);
                }
                float t = segLength > 1e-6f ? (target - segStart) / segLength : 0f;
                result[k] = Vec2.Lerp(curve[seg], curve[(seg + 1) % curve.Count], t);
            }
            return result;
        }

        static bool IsDrivable(Vec2[] pts, float width, float spacing)
        {
            int n = pts.Length;
            if (n * spacing < 450f || n * spacing > 1100f) return false;

            // 1. No hairpins tighter than MinCornerRadius. Measure the heading change
            //    over a 6-point (12 m) window: radius ≈ arc length / angle.
            const int w = 3;
            for (int i = 0; i < n; i++)
            {
                Vec2 a = (pts[i] - pts[(i - w + n) % n]).Normalized;
                Vec2 b = (pts[(i + w) % n] - pts[i]).Normalized;
                float cos = Math.Max(-1f, Math.Min(1f, Vec2.Dot(a, b)));
                float angle = (float)Math.Acos(cos);
                float arc = 2 * w * spacing;
                if (angle > 1e-4f && arc / angle < MinCornerRadius) return false;
            }

            // 2. Parts of the track that are far apart along the road must also be far
            //    apart in space, so the two roads (and their barriers) don't overlap.
            float minGap = width * 2f;
            int skip = (int)(minGap * 3f / spacing);
            for (int i = 0; i < n; i++)
            {
                for (int j = i + skip; j < n; j++)
                {
                    int along = Math.Min(j - i, n - (j - i));
                    if (along < skip) continue;
                    if (Vec2.Distance(pts[i], pts[j]) < minGap) return false;
                }
            }
            return true;
        }

        /// <summary>Put point 0 in the middle of the straightest stretch, so the start is fair.</summary>
        static Vec2[] RotateStartToStraightest(Vec2[] pts)
        {
            int n = pts.Length;
            const int window = 12;
            int bestIndex = 0;
            float bestBend = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                float bend = 0f;
                for (int k = -window; k < window; k++)
                {
                    Vec2 a = (pts[(i + k + n) % n] - pts[(i + k - 1 + n) % n]).Normalized;
                    Vec2 b = (pts[(i + k + 1 + n) % n] - pts[(i + k + n) % n]).Normalized;
                    bend += 1f - Vec2.Dot(a, b);
                }
                if (bend < bestBend)
                {
                    bestBend = bend;
                    bestIndex = i;
                }
            }

            var result = new Vec2[n];
            for (int i = 0; i < n; i++) result[i] = pts[(i + bestIndex) % n];
            return result;
        }

        static Track Oval(int seed, float width)
        {
            const int count = 300;
            var pts = new Vec2[count];
            for (int i = 0; i < count; i++)
            {
                double a = -Math.PI * 2 * i / count;
                pts[i] = new Vec2((float)Math.Cos(a) * 130f, (float)Math.Sin(a) * 70f);
            }
            return new Track(seed, Resample(new List<Vec2>(pts), DefaultSpacing), width, DefaultSpacing, CheckpointCount);
        }
    }
}
