using System;
using System.Collections.Generic;
using DailyKartCup.Kart;

namespace DailyKartCup.Core
{
    /// <summary>
    /// A simple robot driver. It steers towards a point on the centre line ahead and follows
    /// the track's ideal speeds (<see cref="SpeedProfile"/>), scaled by how brave it is.
    ///
    /// It drives the real physics, so its laps are real laps. The game uses one to set the
    /// medal times and the gold ghost; the tests use it to check that skill shows on the clock.
    /// Same track + same kart + same bravery = exactly the same lap, on every machine.
    /// </summary>
    public static class RobotDriver
    {
        /// <param name="bravery">Share of the ideal speed to aim for: 0.8 = careful, 0.95 = quick, 1+ = too brave.</param>
        public static List<GhostSample> DriveLap(Track track, KartTuning kart, float bravery)
        {
            var samples = new List<GhostSample>();
            foreach (var step in Drive(track, kart, bravery)) samples.Add(step.Sample);
            return samples;
        }

        /// <summary>One recorded step of a robot lap, with what the kart was doing.</summary>
        public readonly struct Step
        {
            public readonly GhostSample Sample;
            public readonly float ForwardSpeed;
            public readonly bool BeyondTrackLimits;

            public Step(GhostSample sample, float forwardSpeed, bool beyondTrackLimits)
            {
                Sample = sample;
                ForwardSpeed = forwardSpeed;
                BeyondTrackLimits = beyondTrackLimits;
            }

            public Vec2 Position => Sample.Position;
        }

        /// <summary>Drive one lap, step by step (the first step is standing on the line).</summary>
        public static IEnumerable<Step> Drive(Track track, KartTuning kart, float bravery)
        {
            var profile = new SpeedProfile(track, kart);
            var body = new KartBody(track);
            var tracker = new LapTracker(track);

            for (int count = 0; count < GhostCodec.MaxSamples; count++)
            {
                // Record exactly like the game does: rounded, then fed to the lap tracker.
                var sample = GhostCodec.Round(new GhostSample(body.Position.X, body.Position.Z, body.Motion.Yaw));
                yield return new Step(sample, body.Motion.ForwardSpeed, body.BeyondTrackLimits);
                if (tracker.Step(sample.Position) == LapEvent.Finished) yield break;

                int index = body.NearestPoint;
                float speed = body.Motion.ForwardSpeed;

                // Aim along the direction of travel (not the nose), a little further ahead the faster we go.
                Vec2 target = track.Point(index + 3 + (int)(speed * 0.25f));
                Vec2 forward = Vec2.FromYawDegrees(body.Motion.Yaw);
                Vec2 toTarget = (target - body.Position).Normalized;
                float error = (float)(Math.Atan2(Vec2.Cross(toTarget, forward), Vec2.Dot(toTarget, forward)) * 180.0 / Math.PI);

                // Aim for the slowest ideal speed just ahead (a moment of reaction time).
                float targetSpeed = float.MaxValue;
                int reaction = 2 + (int)(speed * 0.15f);
                for (int k = 0; k <= reaction; k++) targetSpeed = Math.Min(targetSpeed, profile.Speeds[track.Wrap(index + k)]);
                targetSpeed *= bravery;

                var input = new KartInputFrame
                {
                    Steer = Math.Max(-1f, Math.Min(1f, error / 8f)),
                    Throttle = speed < targetSpeed ? 1f : (speed > targetSpeed + 0.5f ? -1f : 0f),
                };
                body.Step(input, kart, DailyChallenge.StepSeconds);
            }
        }
    }

    /// <summary>
    /// Bronze, silver and gold target times for a day, so there is always something to race
    /// against, even before your friends have played. Gold is a robot lap near the limit:
    /// beatable, but only with a clean lap that uses the whole road.
    /// </summary>
    public sealed class Medals
    {
        public const float GoldBravery = 0.97f;
        public const float SilverFactor = 1.06f;
        public const float BronzeFactor = 1.14f;

        public int GoldFrames { get; }
        public int SilverFrames => (int)Math.Round(GoldFrames * SilverFactor);
        public int BronzeFrames => (int)Math.Round(GoldFrames * BronzeFactor);

        /// <summary>The gold robot lap, to show as a ghost.</summary>
        public List<GhostSample> GoldLap { get; }

        public Medals(Track track, KartTuning kart)
        {
            // The bravest robot lap that stays inside the track limits.
            for (float bravery = GoldBravery; ; bravery -= 0.03f)
            {
                var lap = RobotDriver.DriveLap(track, kart, bravery);
                var check = LapValidator.Validate(track, kart, lap);
                if (check.IsValid || bravery < 0.6f)
                {
                    GoldLap = lap;
                    GoldFrames = check.IsValid ? check.Frames : lap.Count - 1;
                    return;
                }
            }
        }

        /// <summary>0 = none, 1 = bronze, 2 = silver, 3 = gold.</summary>
        public int MedalFor(int frames) =>
            frames <= 0 ? 0 : frames <= GoldFrames ? 3 : frames <= SilverFrames ? 2 : frames <= BronzeFrames ? 1 : 0;
    }
}
