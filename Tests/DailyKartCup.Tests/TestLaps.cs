using System.Collections.Generic;
using DailyKartCup.Core;

namespace DailyKartCup.Tests
{
    /// <summary>Makes fake but legal laps by "driving" along the centre line at a fixed speed.</summary>
    static class TestLaps
    {
        public static List<GhostSample> DriveCenterline(Track track, float speed, float sideOffset = 0f)
        {
            var samples = new List<GhostSample>();
            var tracker = new LapTracker(track);
            float distance = 0f;
            float step = speed * DailyChallenge.StepSeconds;

            while (samples.Count < GhostCodec.MaxSamples)
            {
                Vec2 p = PointAt(track, distance, out Vec2 dir) + dir.Right * sideOffset;
                var sample = GhostCodec.Round(new GhostSample(p.X, p.Z, dir.YawDegrees));
                samples.Add(sample);
                if (tracker.Step(sample.Position) == LapEvent.Finished) break;
                distance += step;
            }
            return samples;
        }

        static Vec2 PointAt(Track track, float distance, out Vec2 direction)
        {
            float along = distance / track.Spacing;
            int i = (int)along;
            float t = along - i;
            Vec2 a = track.Point(i), b = track.Point(i + 1);
            // Blend the direction smoothly so a side offset doesn't jump at each point.
            direction = Vec2.Lerp(track.Direction(i), track.Direction(i + 1), t).Normalized;
            return Vec2.Lerp(a, b, t);
        }
    }
}
