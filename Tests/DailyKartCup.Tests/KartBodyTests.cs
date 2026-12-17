using System;
using System.Collections.Generic;
using DailyKartCup.Core;
using DailyKartCup.Kart;
using Xunit;

namespace DailyKartCup.Tests
{
    /// <summary>The engine-free kart used by the browser game.</summary>
    public class KartBodyTests
    {
        const float Dt = DailyChallenge.StepSeconds;

        [Fact]
        public void Starts_on_the_start_line_facing_down_the_track()
        {
            var day = DailyChallenge.ForDate(DailyChallenge.FirstDay);
            var body = new KartBody(day.Track);

            Assert.Equal(day.Track.StartPosition, body.Position);
            Assert.Equal(day.Track.StartYawDegrees, body.Motion.Yaw, 3);
        }

        [Fact]
        public void Barriers_keep_the_kart_on_the_road()
        {
            var day = DailyChallenge.ForDate(DailyChallenge.FirstDay);
            var body = new KartBody(day.Track);
            bool hitWall = false;

            // Full throttle, steering hard right, for 20 seconds: it will hit the barrier a lot.
            for (int i = 0; i < 20 * DailyChallenge.StepsPerSecond; i++)
            {
                body.Step(new KartInputFrame { Throttle = 1f, Steer = i % 240 < 120 ? 1f : -1f }, day.Kart, Dt);
                hitWall |= body.HitWall;
                Assert.True(day.Track.DistanceToCenterline(body.Position) <= body.Limit + 0.01f, $"Left the road at step {i}.");
            }
            Assert.True(hitWall);
        }

        [Fact]
        public void Hitting_a_barrier_head_on_stops_the_kart_going_into_it()
        {
            var day = DailyChallenge.ForDate(DailyChallenge.FirstDay);
            var body = new KartBody(day.Track);
            // Face straight at the right-hand barrier and floor it.
            body.Motion.Yaw = day.Track.StartYawDegrees + 90f;
            for (int i = 0; i < 3 * DailyChallenge.StepsPerSecond; i++)
                body.Step(new KartInputFrame { Throttle = 1f }, day.Kart, Dt);

            Assert.True(body.SpeedKmh < 5f, $"Still going {body.SpeedKmh} km/h into the wall.");
        }

        [Fact]
        public void Crashing_into_a_barrier_costs_speed()
        {
            var day = DailyChallenge.ForDate(DailyChallenge.FirstDay);
            var body = new KartBody(day.Track);
            // Flying along at top speed, angled 30 degrees towards the barrier.
            body.Motion = new KartMotion { Yaw = day.Track.StartYawDegrees + 30f, ForwardSpeed = day.Kart.MaxSpeed };
            float before = body.Motion.ForwardSpeed;
            bool hit = false;
            for (int i = 0; i < DailyChallenge.StepsPerSecond && !hit; i++)
            {
                body.Step(new KartInputFrame { Throttle = 1f }, day.Kart, Dt);
                hit = body.HitWall;
            }
            Assert.True(hit);
            Assert.True(body.SpeedKmh / 3.6f < before * 0.9f, $"only slowed to {body.SpeedKmh} km/h");
        }

        [Fact]
        public void Gravel_and_grass_slow_the_kart_down()
        {
            var day = DailyChallenge.ForDate(DailyChallenge.FirstDay);
            float onRoad = TopSpeedAt(day, 0f);
            float inRunOff = TopSpeedAt(day, day.Track.HalfWidth + 2.5f);

            Assert.True(inRunOff < onRoad * 0.75f, $"Run-off {inRunOff} m/s vs road {onRoad} m/s.");
        }

        [Fact]
        public void Going_past_the_white_line_counts_as_track_limits()
        {
            var day = DailyChallenge.ForDate(DailyChallenge.FirstDay);
            var body = new KartBody(day.Track);
            body.Step(default, day.Kart, Dt);
            Assert.False(body.BeyondTrackLimits);

            body.Position += Vec2.FromYawDegrees(body.Motion.Yaw).Right * (day.Track.HalfWidth + 1f);
            body.Step(default, day.Kart, Dt);
            Assert.True(body.BeyondTrackLimits);
        }

        /// <summary>Holds the kart at a sideways offset from the start line and floors it for 4 s.</summary>
        static float TopSpeedAt(DailyChallenge day, float offset)
        {
            var body = new KartBody(day.Track);
            Vec2 start = body.Position + Vec2.FromYawDegrees(body.Motion.Yaw).Right * offset;
            for (int i = 0; i < 4 * DailyChallenge.StepsPerSecond; i++)
            {
                body.Position = start; // stay put so the road doesn't curve away underneath
                body.Step(new KartInputFrame { Throttle = 1f }, day.Kart, Dt);
            }
            return body.Motion.ForwardSpeed;
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(7)]
        [InlineData(40)]
        [InlineData(200)]
        public void A_lap_driven_with_the_kart_body_is_accepted_by_the_server(int dayOffset)
        {
            var day = DailyChallenge.ForDate(DailyChallenge.FirstDay.AddDays(dayOffset));
            List<GhostSample> lap = Autopilot.DriveLap(day);

            var result = LapValidator.Validate(day.Track, day.Kart, lap);

            Assert.True(result.IsValid, result.Reason);
            Assert.InRange(DailyChallenge.FramesToSeconds(result.Frames), 20f, 180f);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(3)]
        [InlineData(9)]
        public void A_clean_lap_is_clearly_faster_than_a_sloppy_one(int dayOffset)
        {
            // A time trial is only fun if skill shows on the clock. Same robot, same track:
            // one drives near the limit, the other brakes too early and too much.
            var day = DailyChallenge.ForDate(DailyChallenge.FirstDay.AddDays(dayOffset));
            var clean = LapValidator.Validate(day.Track, day.Kart, Autopilot.DriveLap(day, cornerSpeed: 0.9f));
            var sloppy = LapValidator.Validate(day.Track, day.Kart, Autopilot.DriveLap(day, cornerSpeed: 0.8f));
            Assert.True(clean.IsValid && sloppy.IsValid);

            float gap = DailyChallenge.FramesToSeconds(sloppy.Frames - clean.Frames);
            Assert.True(gap > 2f, $"only {gap:0.00} s between a clean and a sloppy lap");
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(9)]
        public void Arriving_too_fast_is_slower_than_a_clean_lap(int dayOffset)
        {
            // Overdriving: the kart still turns in, but slides wide and loses time (or the lap).
            var day = DailyChallenge.ForDate(DailyChallenge.FirstDay.AddDays(dayOffset));
            var clean = Autopilot.DriveLap(day, cornerSpeed: 0.9f);
            var tooFast = Autopilot.DriveLap(day, cornerSpeed: 1.2f);
            bool tooFastValid = LapValidator.Validate(day.Track, day.Kart, tooFast).IsValid;
            Assert.True(!tooFastValid || tooFast.Count > clean.Count, "arriving too fast should not pay off");
        }

        [Theory]
        [InlineData(0)]
        [InlineData(7)]
        public void Never_braking_ends_off_the_track(int dayOffset)
        {
            // "Just hold W" must not work any more.
            var day = DailyChallenge.ForDate(DailyChallenge.FirstDay.AddDays(dayOffset));
            var lap = Autopilot.DriveLap(day, cornerSpeed: 10f);
            Assert.False(LapValidator.Validate(day.Track, day.Kart, lap).IsValid);
        }
    }

    /// <summary>Drives laps with the game's own robot driver.</summary>
    static class Autopilot
    {
        public static List<GhostSample> DriveLap(DailyChallenge day, float cornerSpeed = 0.85f) =>
            RobotDriver.DriveLap(day.Track, day.Kart, cornerSpeed);
    }
}
