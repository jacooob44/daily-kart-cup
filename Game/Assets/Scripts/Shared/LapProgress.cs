using System;
using System.Collections.Generic;

namespace DailyKartCup.Core
{
    /// <summary>
    /// How far round the lap the kart is, in metres along the centre line. Used for the live
    /// "+0.32 / -0.15" gap to a ghost: we compare where you are with when the ghost was there.
    ///
    /// Call <see cref="Step"/> once per physics step. It only searches near the last known
    /// point (a kart moves at most a metre per step), so it is cheap.
    /// </summary>
    public sealed class LapProgress
    {
        const int Window = 12;

        readonly Track track;
        int index;      // nearest centre-line point (wrapped)
        int laps;       // times we went past point 0 since the start (can go -1 just behind the line)

        public LapProgress(Track track)
        {
            this.track = track;
        }

        /// <summary>Metres from the start line along the track. Can be slightly negative just behind it.</summary>
        public float Metres { get; private set; }

        public void Reset()
        {
            index = 0;
            laps = 0;
            Metres = 0f;
        }

        public float Step(Vec2 position)
        {
            int n = track.Count;
            float best = float.MaxValue;
            int bestIndex = index;
            float bestT = 0f;
            for (int k = -Window; k <= Window; k++)
            {
                int i = track.Wrap(index + k);
                Vec2 a = track.Points[i], b = track.Point(i + 1);
                Vec2 ab = b - a;
                float t = Vec2.Dot(position - a, ab) / Math.Max(ab.LengthSquared, 1e-9f);
                t = t < 0f ? 0f : (t > 1f ? 1f : t);
                float d = (position - (a + ab * t)).LengthSquared;
                if (d < best)
                {
                    best = d;
                    bestIndex = i;
                    bestT = t;
                }
            }

            // Crossing point 0 forwards or backwards changes the lap count.
            if (index > n * 3 / 4 && bestIndex < n / 4) laps++;
            else if (index < n / 4 && bestIndex > n * 3 / 4) laps--;
            index = bestIndex;

            Metres = ((laps * n) + index + bestT) * track.Spacing;
            return Metres;
        }
    }

    /// <summary>
    /// When a recorded lap reached each point of the track. Ask it "at which frame was this
    /// lap 312 m round?" and compare with your own clock to get the live gap.
    /// </summary>
    public sealed class LapTimeline
    {
        readonly float[] frameAtPoint; // one entry per centre-line point, plus the finish
        readonly float spacing;

        LapTimeline(float[] frameAtPoint, float spacing)
        {
            this.frameAtPoint = frameAtPoint;
            this.spacing = spacing;
        }

        public static LapTimeline FromPositions(Track track, IReadOnlyList<Vec2> positions)
        {
            int n = track.Count;
            var frames = new float[n + 1];
            var progress = new LapProgress(track);
            int next = 0;           // next point index we're waiting for
            float lastMetres = 0f;

            for (int f = 0; f < positions.Count && next <= n; f++)
            {
                float metres = progress.Step(positions[f]);
                // Fill in every point passed during this step, interpolating the time between steps.
                while (next <= n && metres >= next * track.Spacing)
                {
                    float target = next * track.Spacing;
                    float share = metres > lastMetres ? (target - lastMetres) / (metres - lastMetres) : 1f;
                    frames[next] = f == 0 ? 0f : f - 1 + Math.Max(0f, Math.Min(1f, share));
                    next++;
                }
                lastMetres = Math.Max(lastMetres, metres);
            }
            // A lap that stopped early: the rest is "never" (very late).
            for (; next <= n; next++) frames[next] = float.MaxValue;
            return new LapTimeline(frames, track.Spacing);
        }

        /// <summary>The (fractional) frame at which the recorded lap was this far round.</summary>
        public float FrameAt(float metres)
        {
            if (metres <= 0f) return 0f;
            float along = metres / spacing;
            int i = (int)along;
            if (i >= frameAtPoint.Length - 1) return frameAtPoint[frameAtPoint.Length - 1];
            float a = frameAtPoint[i], b = frameAtPoint[i + 1];
            if (b == float.MaxValue) return float.MaxValue;
            return a + (b - a) * (along - i);
        }
    }
}
