using System;
using System.Collections.Generic;
using DailyKartCup.Kart;

namespace DailyKartCup.Core
{
    /// <summary>
    /// Turns a seed into a kart track. Same seed = same track, on every machine.
    ///
    /// How it works:
    ///   1. Scatter random points in a rectangle and wrap them in their convex hull
    ///      (the shape a rubber band would make around them). Its long edges become straights.
    ///   2. Push a point into the middle of the longer edges, often inwards. That's what
    ///      makes hairpins, chicanes and esses instead of a plain blob.
    ///   3. Spread points apart and soften corners that would be impossibly sharp.
    ///   4. Draw a smooth curve through the points (centripetal Catmull-Rom spline,
    ///      which never makes loops or cusps) and re-sample it every 2 m.
    ///   5. Reject tracks that are undrivable (corners too tight, roads overlapping) or
    ///      boring (too much flat out, too few braking zones, endless straights), and try again.
    ///   6. Put the start line in the middle of the straightest section.
    /// </summary>
    public static class TrackGenerator
    {
        public const float DefaultWidth = 10f;
        public const float DefaultSpacing = 2f;
        public const int CheckpointCount = 3;

        public const float MinLength = 650f;
        public const float MaxLength = 1150f;
        public const float MinCornerRadius = 11f;

        /// <summary>A corner tighter than this is "slow": the kart must brake for it.</summary>
        public const float SlowCornerRadius = 22f;
        /// <summary>Road bending less than this counts as straight.</summary>
        public const float StraightRadius = 150f;
        public const int MinSlowCorners = 3;
        /// <summary>At least one corner must be this tight: a real hairpin, whatever the kart.</summary>
        public const float HairpinRadius = 16f;
        /// <summary>One straight to get up to speed (and for the start line)...</summary>
        public const float MinLongestStraight = 50f;
        /// <summary>...but no endless drag strips where you just hold the throttle.</summary>
        public const float MaxLongestStraight = 120f;

        /// <summary>
        /// Measured with a standard kart (<see cref="SpeedProfile"/>): at most this share of
        /// the lap may be flat out, and there must be at least this many braking zones.
        /// </summary>
        public const float MaxFlatOutShare = 0.5f;
        public const int MinBrakingZones = 5;

        const int MaxAttempts = 1000;

        public static Track Generate(int seed, float width = DefaultWidth) => Generate(seed, width, out _);

        /// <summary>Same, and says how many tries it took (MaxAttempts + 1 = gave up and made an oval).</summary>
        public static Track Generate(int seed, float width, out int attempts)
        {
            for (int attempt = 0; attempt < MaxAttempts; attempt++)
            {
                attempts = attempt + 1;
                var rng = new DeterministicRandom(((ulong)(uint)seed << 20) ^ (ulong)attempt);

                List<Vec2> control = MakeControlPoints(rng);
                if (control == null) continue;

                List<Vec2> smooth = CentripetalCatmullRomLoop(control, 16);
                Vec2[] points = Resample(smooth, DefaultSpacing);

                if (!IsDrivable(points, width, DefaultSpacing)) continue;
                if (!IsInteresting(points, DefaultSpacing)) continue;

                points = RotateStartToStraightest(points);
                return new Track(seed, points, width, DefaultSpacing, CheckpointCount);
            }

            // Practically never happens, but a game must never crash on a bad day.
            attempts = MaxAttempts + 1;
            return Oval(seed, width);
        }

        // ---------- 1-3: control points ----------

        static List<Vec2> MakeControlPoints(DeterministicRandom rng)
        {
            // A compact area: a kart circuit winds back and forth instead of doing big loops.
            float sizeX = rng.Range(190f, 270f);
            float sizeZ = rng.Range(130f, 190f);
            int count = rng.Range(10, 20);

            var scattered = new List<Vec2>(count);
            for (int i = 0; i < count; i++)
                scattered.Add(new Vec2(rng.Range(-sizeX / 2, sizeX / 2), rng.Range(-sizeZ / 2, sizeZ / 2)));

            List<Vec2> hull = ConvexHull(scattered);
            if (hull.Count < 4) return null;

            // 2. Displace edge midpoints. Inwards more often than outwards: inward
            //    pushes make the tight, technical corners.
            var points = new List<Vec2>();
            for (int i = 0; i < hull.Count; i++)
            {
                Vec2 a = hull[i], b = hull[(i + 1) % hull.Count];
                points.Add(a);

                float length = Vec2.Distance(a, b);
                if (length < 40f) continue;

                // One bend for every ~55 m of edge, so long edges turn into a series of corners.
                int inserts = Math.Max(1, Math.Min(3, (int)(length / 55f)));
                Vec2 inward = (b - a).Normalized.Right * -1f; // hull is counter-clockwise, so left is inside
                for (int k = 1; k <= inserts; k++)
                {
                    float t = k / (inserts + 1f) + rng.Range(-0.1f, 0.1f);
                    float amount = length / inserts * rng.Range(0.2f, 0.6f);
                    float direction = rng.Range(0f, 1f) < 0.7f ? 1f : -0.6f;
                    // Leave a few bends out: those become the straights.
                    if (rng.Range(0f, 1f) < 0.12f) amount = 0f;
                    points.Add(Vec2.Lerp(a, b, t) + inward * (amount * direction));
                }
            }

            PushApart(points, 30f, 8);
            for (int pass = 0; pass < 6; pass++) SoftenSharpAngles(points, 120f);

            // Drive the other way round half the time, for more variety.
            if (rng.Range(0f, 1f) < 0.5f) points.Reverse();
            return points;
        }

        /// <summary>Andrew's monotone chain. Returns the hull counter-clockwise (seen with X right, Z up).</summary>
        static List<Vec2> ConvexHull(List<Vec2> input)
        {
            var pts = new List<Vec2>(input);
            pts.Sort((p, q) => p.X != q.X ? p.X.CompareTo(q.X) : p.Z.CompareTo(q.Z));
            if (pts.Count < 3) return pts;

            var hull = new List<Vec2>();
            for (int pass = 0; pass < 2; pass++)
            {
                int start = hull.Count;
                for (int i = 0; i < pts.Count; i++)
                {
                    Vec2 p = pass == 0 ? pts[i] : pts[pts.Count - 1 - i];
                    while (hull.Count >= start + 2 && Vec2.Cross(hull[hull.Count - 1] - hull[hull.Count - 2], p - hull[hull.Count - 2]) <= 0f)
                        hull.RemoveAt(hull.Count - 1);
                    hull.Add(p);
                }
                hull.RemoveAt(hull.Count - 1);
            }
            return hull;
        }

        /// <summary>Nudge points that are too close to each other apart.</summary>
        static void PushApart(List<Vec2> points, float minDistance, int iterations)
        {
            for (int it = 0; it < iterations; it++)
            {
                for (int i = 0; i < points.Count; i++)
                for (int j = i + 1; j < points.Count; j++)
                {
                    Vec2 d = points[j] - points[i];
                    float dist = d.Length;
                    if (dist >= minDistance || dist < 1e-4f) continue;
                    Vec2 push = d.Normalized * ((minDistance - dist) * 0.5f);
                    points[i] = points[i] - push;
                    points[j] = points[j] + push;
                }
            }
        }

        /// <summary>If the road would turn by more than maxTurnDegrees at a point, pull that point inwards to soften it.</summary>
        static void SoftenSharpAngles(List<Vec2> points, float maxTurnDegrees)
        {
            int n = points.Count;
            for (int i = 0; i < n; i++)
            {
                Vec2 prev = points[(i - 1 + n) % n], cur = points[i], next = points[(i + 1) % n];
                Vec2 a = (cur - prev).Normalized, b = (next - cur).Normalized;
                float turn = (float)(Math.Acos(Math.Max(-1f, Math.Min(1f, Vec2.Dot(a, b)))) * 180.0 / Math.PI);
                if (turn > maxTurnDegrees)
                    points[i] = Vec2.Lerp(cur, (prev + next) * 0.5f, 0.35f);
            }
        }

        // ---------- 4: smooth curve ----------

        /// <summary>
        /// Smooth closed curve through every control point. The "centripetal" version
        /// spaces its parameter by the square root of the distance between points,
        /// which avoids the loops and kinks the simple version makes when points are
        /// unevenly spaced.
        /// </summary>
        static List<Vec2> CentripetalCatmullRomLoop(List<Vec2> p, int samplesPerSegment)
        {
            int n = p.Count;
            var result = new List<Vec2>(n * samplesPerSegment);
            for (int i = 0; i < n; i++)
            {
                Vec2 p0 = p[(i - 1 + n) % n], p1 = p[i], p2 = p[(i + 1) % n], p3 = p[(i + 2) % n];
                float t0 = 0f;
                float t1 = t0 + Knot(p0, p1);
                float t2 = t1 + Knot(p1, p2);
                float t3 = t2 + Knot(p2, p3);

                for (int s = 0; s < samplesPerSegment; s++)
                {
                    float t = t1 + (t2 - t1) * s / samplesPerSegment;
                    Vec2 a1 = Blend(p0, p1, t0, t1, t);
                    Vec2 a2 = Blend(p1, p2, t1, t2, t);
                    Vec2 a3 = Blend(p2, p3, t2, t3, t);
                    Vec2 b1 = Blend(a1, a2, t0, t2, t);
                    Vec2 b2 = Blend(a2, a3, t1, t3, t);
                    result.Add(Blend(b1, b2, t1, t2, t));
                }
            }
            return result;
        }

        static float Knot(Vec2 a, Vec2 b) => Math.Max(1e-3f, (float)Math.Sqrt(Vec2.Distance(a, b)));

        static Vec2 Blend(Vec2 a, Vec2 b, float ta, float tb, float t) =>
            a * ((tb - t) / (tb - ta)) + b * ((t - ta) / (tb - ta));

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

        // ---------- 5: checks ----------

        /// <summary>
        /// Radius of the road's curve at every point, in metres (large = straight).
        /// Measured over a 12 m window: radius ≈ arc length / change of direction.
        /// </summary>
        public static float[] CornerRadii(Vec2[] pts, float spacing)
        {
            const int w = 3;
            int n = pts.Length;
            var radii = new float[n];
            for (int i = 0; i < n; i++)
            {
                Vec2 a = (pts[i] - pts[(i - w + n) % n]).Normalized;
                Vec2 b = (pts[(i + w) % n] - pts[i]).Normalized;
                float angle = (float)Math.Acos(Math.Max(-1f, Math.Min(1f, Vec2.Dot(a, b))));
                radii[i] = angle > 1e-4f ? 2 * w * spacing / angle : float.MaxValue;
            }
            return radii;
        }

        static bool IsDrivable(Vec2[] pts, float width, float spacing)
        {
            int n = pts.Length;
            if (n * spacing < MinLength || n * spacing > MaxLength) return false;

            // 1. No corner tighter than a kart can get round.
            foreach (float r in CornerRadii(pts, spacing))
                if (r < MinCornerRadius) return false;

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

        /// <summary>
        /// A good kart track keeps you busy: lots of corners you must brake for, one decent
        /// straight, and no long stretches where you'd just hold the throttle.
        /// </summary>
        static bool IsInteresting(Vec2[] pts, float spacing)
        {
            Describe(pts, spacing, out int slowCorners, out float longestStraight);
            if (slowCorners < MinSlowCorners) return false;
            if (longestStraight < MinLongestStraight || longestStraight > MaxLongestStraight) return false;

            float tightest = float.MaxValue;
            foreach (float r in CornerRadii(pts, spacing)) tightest = Math.Min(tightest, r);
            if (tightest > HairpinRadius) return false;

            // Finally, "drive" it with a standard kart and check how often you'd brake.
            var profile = new SpeedProfile(new Track(0, pts, DefaultWidth, spacing, CheckpointCount), ReferenceKart);
            return profile.FlatOutShare <= MaxFlatOutShare && profile.BrakingZones >= MinBrakingZones;
        }

        /// <summary>
        /// The standard kart used to judge tracks. Its numbers are fixed here on purpose:
        /// retuning how the karts drive must not change which tracks get made, or today's
        /// track (and its leaderboard) would change in the middle of the day.
        /// </summary>
        public static readonly KartTuning ReferenceKart = new KartTuning
        {
            MaxSpeed = 27f,
            Acceleration = 16f,
            TopEndAcceleration = 0.08f,
            BrakeDeceleration = 17f,
            TurnSpeed = 135f,
            HighSpeedTurn = 1f,
            CornerGrip = 17f,
            FullSteerSpeed = 6f,
        };

        public static void Describe(Vec2[] pts, float spacing, out int slowCorners, out float longestStraight)
        {
            float[] radii = CornerRadii(pts, spacing);
            int n = radii.Length;

            // Start counting at a point that isn't in a slow corner or a straight,
            // so a section that wraps around the end of the array is counted once.
            int start = 0;
            while (start < n && (radii[start] < SlowCornerRadius || radii[start] > StraightRadius)) start++;
            if (start == n) start = 0;

            slowCorners = 0;
            longestStraight = 0f;
            bool inSlow = false;
            float straight = 0f;
            for (int k = 0; k < n; k++)
            {
                float r = radii[(start + k) % n];

                bool slow = r < SlowCornerRadius;
                if (slow && !inSlow) slowCorners++;
                inSlow = slow;

                straight = r > StraightRadius ? straight + spacing : 0f;
                longestStraight = Math.Max(longestStraight, straight);
            }
        }

        // ---------- 6: start line ----------

        /// <summary>Put point 0 in the middle of the straightest stretch, so the start is fair.</summary>
        static Vec2[] RotateStartToStraightest(Vec2[] pts)
        {
            int n = pts.Length;
            const int window = 15;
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
            var pts = new List<Vec2>(count);
            for (int i = 0; i < count; i++)
            {
                double a = -Math.PI * 2 * i / count;
                pts.Add(new Vec2((float)Math.Cos(a) * 130f, (float)Math.Sin(a) * 70f));
            }
            return new Track(seed, Resample(pts, DefaultSpacing), width, DefaultSpacing, CheckpointCount);
        }
    }
}
