using System;
using DailyKartCup.Kart;

namespace DailyKartCup.Core
{
    /// <summary>
    /// The fastest speed a kart could have at every point of a track, worked out the way real
    /// race engineers do a first lap-time estimate:
    ///
    ///   1. Corners: at each point, the top speed the tyres allow for that corner's radius.
    ///   2. Forwards pass: you can't be faster than what you could accelerate to since the
    ///      previous point.
    ///   3. Backwards pass: you can't be faster than what you can still brake down from in
    ///      time for the next point. This is where the braking zones appear.
    ///
    /// The track generator uses this to throw away tracks where you'd just hold the throttle,
    /// and the tests use it to check that tracks have enough braking zones.
    /// It follows the centre line, so a good driver who uses the whole road beats it a little.
    /// </summary>
    public sealed class SpeedProfile
    {
        /// <summary>Within this share of top speed counts as "flat out".</summary>
        const float FlatOutRatio = 0.97f;

        /// <summary>A slow-down of at least this much (m/s) counts as a braking zone, not just a lift.</summary>
        public const float BrakingZoneDrop = 3f;

        /// <summary>Best possible speed (m/s) at each track point.</summary>
        public float[] Speeds { get; }

        /// <summary>Share of the lap's distance driven at (nearly) top speed. 0.9 = "just hold W".</summary>
        public float FlatOutShare { get; }

        /// <summary>How many times per lap you must brake by at least <see cref="BrakingZoneDrop"/>.</summary>
        public int BrakingZones { get; }

        /// <summary>Lap time if you drove this profile perfectly (from a flying start).</summary>
        public float LapSeconds { get; }

        /// <summary>Slowest corner speed on the lap.</summary>
        public float SlowestSpeed { get; }

        public SpeedProfile(Track track, KartTuning kart)
        {
            Vec2[] pts = track.Points;
            int n = pts.Length;
            float ds = track.Spacing;
            float[] radii = TrackGenerator.CornerRadii(pts, ds);

            var v = new float[n];
            for (int i = 0; i < n; i++) v[i] = KartSimulation.MaxCornerSpeed(radii[i], kart);

            // The loop is closed, so run both passes twice to carry speeds over the start line.
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < n; i++)
                {
                    int next = (i + 1) % n;
                    float a = KartSimulation.AccelerationAt(v[i], kart);
                    v[next] = Math.Min(v[next], (float)Math.Sqrt(v[i] * v[i] + 2f * a * ds));
                }
                for (int i = n - 1; i >= 0; i--)
                {
                    int next = (i + 1) % n;
                    v[i] = Math.Min(v[i], (float)Math.Sqrt(v[next] * v[next] + 2f * kart.BrakeDeceleration * ds));
                }
            }

            float flat = 0f, time = 0f, slowest = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                if (v[i] >= kart.MaxSpeed * FlatOutRatio) flat += ds;
                time += ds / Math.Max(v[i], 0.5f);
                slowest = Math.Min(slowest, v[i]);
            }

            Speeds = v;
            FlatOutShare = flat / (n * ds);
            LapSeconds = time;
            SlowestSpeed = slowest;
            BrakingZones = CountBrakingZones(v);
        }

        /// <summary>
        /// Walk round the lap and count each stretch where the speed falls from a peak to a
        /// valley by at least BrakingZoneDrop.
        /// </summary>
        static int CountBrakingZones(float[] v)
        {
            int n = v.Length;
            // Start at the fastest point so a zone that wraps over the start is counted once.
            int start = 0;
            for (int i = 1; i < n; i++) if (v[i] > v[start]) start = i;

            int zones = 0;
            bool inZone = false;
            float peak = v[start], valley = v[start];
            for (int k = 1; k <= n; k++)
            {
                float s = v[(start + k) % n];
                if (!inZone)
                {
                    peak = Math.Max(peak, s);
                    if (peak - s >= BrakingZoneDrop)
                    {
                        zones++;
                        inZone = true;
                        valley = s;
                    }
                }
                else
                {
                    valley = Math.Min(valley, s);
                    // Back on the power: the next big drop is a new braking zone.
                    if (s - valley >= BrakingZoneDrop)
                    {
                        inZone = false;
                        peak = s;
                    }
                }
            }
            return zones;
        }
    }
}
