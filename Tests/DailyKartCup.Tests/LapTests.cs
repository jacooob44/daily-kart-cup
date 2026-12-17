using System.Collections.Generic;
using System.Linq;
using DailyKartCup.Core;
using Xunit;

namespace DailyKartCup.Tests
{
    public class LapTests
    {
        readonly DailyChallenge daily = DailyChallenge.ForDate(DailyChallenge.FirstDay);

        [Fact]
        public void Tracker_HitsEveryCheckpointThenFinishes()
        {
            var samples = TestLaps.DriveCenterline(daily.Track, 15f);
            var tracker = new LapTracker(daily.Track);
            var events = samples.Select(s => tracker.Step(s.Position)).Where(e => e != LapEvent.None).ToList();

            Assert.Equal(new[] { LapEvent.Checkpoint, LapEvent.Checkpoint, LapEvent.Checkpoint, LapEvent.Finished }, events);
            Assert.Equal(samples.Count - 1, tracker.FinishFrame);

            // Lap time ≈ track length / speed.
            float seconds = DailyChallenge.FramesToSeconds(tracker.FinishFrame);
            Assert.InRange(seconds, daily.Track.Length / 15f - 1f, daily.Track.Length / 15f + 1f);
        }

        [Fact]
        public void Validator_AcceptsALegalLap()
        {
            var samples = TestLaps.DriveCenterline(daily.Track, daily.Kart.MaxSpeed * 0.8f, sideOffset: 2f);
            var result = LapValidator.Validate(daily.Track, daily.Kart, samples);
            Assert.True(result.IsValid, result.Reason);
            Assert.Equal(samples.Count - 1, result.Frames);
        }

        [Fact]
        public void Validator_AcceptsALapAfterGhostCompression()
        {
            var samples = TestLaps.DriveCenterline(daily.Track, 18f);
            var decoded = GhostCodec.Decode(GhostCodec.Encode(samples));
            Assert.True(LapValidator.Validate(daily.Track, daily.Kart, decoded).IsValid);
        }

        [Theory]
        [InlineData(12f)]
        [InlineData(15f)]
        [InlineData(18f)]
        [InlineData(20f)]
        [InlineData(21f)]
        public void GameAndServer_AgreeOnTheFinishFrame(float speed)
        {
            // The game records rounded samples; the server decodes the upload.
            // Both must find the finish on exactly the same step.
            var samples = TestLaps.DriveCenterline(daily.Track, speed);
            var decoded = GhostCodec.Decode(GhostCodec.Encode(samples));
            var result = LapValidator.Validate(daily.Track, daily.Kart, decoded);
            Assert.True(result.IsValid, result.Reason);
            Assert.Equal(samples.Count - 1, result.Frames);
        }

        [Fact]
        public void Validator_RejectsASpeedHack()
        {
            var samples = TestLaps.DriveCenterline(daily.Track, daily.Kart.MaxSpeed * 2f);
            var result = LapValidator.Validate(daily.Track, daily.Kart, samples);
            Assert.False(result.IsValid);
            Assert.Contains("too fast", result.Reason);
        }

        [Fact]
        public void Validator_RejectsATeleport()
        {
            var samples = TestLaps.DriveCenterline(daily.Track, 15f);
            samples.RemoveRange(100, 300); // jump ahead
            Assert.False(LapValidator.Validate(daily.Track, daily.Kart, samples).IsValid);
        }

        [Fact]
        public void Validator_RejectsDrivingOffTheTrack()
        {
            var samples = TestLaps.DriveCenterline(daily.Track, 15f, sideOffset: daily.Track.HalfWidth + 4f);
            var result = LapValidator.Validate(daily.Track, daily.Kart, samples);
            Assert.False(result.IsValid);
        }

        /// <summary>Drift smoothly out to `offset` between 100 m and 200 m into the lap, then back.</summary>
        static float Swerve(float distance, float offset)
        {
            float ramp = System.Math.Min(distance - 100f, 200f - distance) / 20f;
            return offset * System.Math.Max(0f, System.Math.Min(1f, ramp));
        }

        [Fact]
        public void TrackLimits_TwoWheelsOverTheLineIsFine()
        {
            // 100 m with the kart's centre half a metre past the line: still touching it, like riding a kerb.
            var samples = TestLaps.DriveCenterline(daily.Track, 15f, d => Swerve(d, daily.Track.HalfWidth + 0.5f));
            var result = LapValidator.Validate(daily.Track, daily.Kart, samples);
            Assert.True(result.IsValid, result.Reason);
        }

        [Fact]
        public void TrackLimits_AllFourWheelsOverTheLineDeletesTheLap()
        {
            // 100 m driven one metre past the line: every wheel is off, like cutting a corner.
            var samples = TestLaps.DriveCenterline(daily.Track, 15f, d => Swerve(d, -(daily.Track.HalfWidth + 1f)));
            var result = LapValidator.Validate(daily.Track, daily.Kart, samples);
            Assert.False(result.IsValid);
            Assert.Contains("Track limits", result.Reason);
        }

        [Fact]
        public void Validator_RejectsAnUnfinishedLap()
        {
            var samples = TestLaps.DriveCenterline(daily.Track, 15f);
            samples.RemoveRange(samples.Count - 20, 20);
            var result = LapValidator.Validate(daily.Track, daily.Kart, samples);
            Assert.False(result.IsValid);
            Assert.Contains("finish", result.Reason);
        }

        [Fact]
        public void Validator_RejectsSamplesAfterTheFinish()
        {
            var samples = TestLaps.DriveCenterline(daily.Track, 15f);
            var last = samples[samples.Count - 1];
            samples.Add(last);
            Assert.False(LapValidator.Validate(daily.Track, daily.Kart, samples).IsValid);
        }

        [Fact]
        public void GhostCodec_RoundTripsWithinACentimetre()
        {
            var samples = new List<GhostSample> { new GhostSample(12.345f, -98.761f, 271.5f), new GhostSample(-200f, 150f, 0f) };
            var decoded = GhostCodec.Decode(GhostCodec.Encode(samples));
            Assert.Equal(2, decoded.Count);
            Assert.InRange(decoded[0].X, 12.34f, 12.36f);
            Assert.InRange(decoded[0].Z, -98.77f, -98.75f);
            Assert.InRange(decoded[0].Yaw, 271.49f, 271.51f);
        }

        [Fact]
        public void GhostCodec_RejectsGarbage()
        {
            Assert.Throws<System.FormatException>(() => GhostCodec.Decode(new byte[] { 1, 2, 3, 4, 5, 6 }));
        }

        [Fact]
        public void LapProgress_CountsMetresAlongTheTrack()
        {
            var track = DailyChallenge.ForDate(DailyChallenge.FirstDay).Track;
            var lap = TestLaps.DriveCenterline(track, 15f);
            var progress = new LapProgress(track);
            float metres = 0f;
            foreach (var s in lap) metres = progress.Step(s.Position);
            // One full lap, give or take a step.
            Assert.InRange(metres, track.Length - 1f, track.Length + 1f);
        }

        [Fact]
        public void LapTimeline_GivesTheLiveGapToAGhost()
        {
            var track = DailyChallenge.ForDate(DailyChallenge.FirstDay).Track;
            var slow = TestLaps.DriveCenterline(track, 10f);
            var fast = TestLaps.DriveCenterline(track, 12f);
            var ghost = LapTimeline.FromPositions(track, fast.ConvertAll(s => s.Position));

            // Halfway round, the slow lap is behind the fast ghost by the difference in time taken.
            float half = track.Length / 2f;
            float slowFrame = half / 10f * DailyChallenge.StepsPerSecond;
            float fastFrame = half / 12f * DailyChallenge.StepsPerSecond;
            Assert.InRange(ghost.FrameAt(half), fastFrame - 1.5f, fastFrame + 1.5f);
            float gapSeconds = (slowFrame - ghost.FrameAt(half)) * DailyChallenge.StepSeconds;
            Assert.InRange(gapSeconds, half / 10f - half / 12f - 0.05f, half / 10f - half / 12f + 0.05f);
        }
    }
}
