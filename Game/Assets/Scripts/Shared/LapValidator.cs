using System;
using System.Collections.Generic;
using DailyKartCup.Kart;

namespace DailyKartCup.Core
{
    public sealed class LapValidationResult
    {
        public bool IsValid { get; private set; }
        public string Reason { get; private set; }
        public int Frames { get; private set; }
        public int[] SplitFrames { get; private set; }

        public static LapValidationResult Fail(string reason) => new LapValidationResult { IsValid = false, Reason = reason };

        public static LapValidationResult Ok(int frames, int[] splits) =>
            new LapValidationResult { IsValid = true, Reason = "ok", Frames = frames, SplitFrames = splits };
    }

    /// <summary>
    /// The server's lap checker. It never trusts a time sent by the game. Instead it
    /// takes the recorded positions (the ghost) and checks that:
    ///   - the lap starts on the start line,
    ///   - the kart never moves faster than the kart of the day can go,
    ///   - the kart respects track limits: it never goes fully past the white lines,
    ///   - every checkpoint is crossed in order, and the lap ends right at the finish.
    /// The lap time is then simply the number of recorded steps.
    ///
    /// This stops speed hacks, teleporting and edited times. It can't stop a perfect
    /// bot, but nothing short of re-running the full physics could.
    /// </summary>
    public static class LapValidator
    {
        /// <summary>Extra room for bumps against barriers and rounding.</summary>
        public const float SpeedToleranceMetresPerSecond = 4f;
        public const float StartTolerance = 4f;
        /// <summary>Room for the 1 cm rounding of recorded positions. The game itself is stricter.</summary>
        public const float TrackLimitTolerance = 0.05f;

        public static LapValidationResult Validate(Track track, KartTuning kart, IReadOnlyList<GhostSample> samples)
        {
            if (samples == null || samples.Count < DailyChallenge.StepsPerSecond * 5)
                return LapValidationResult.Fail("Lap is too short.");
            if (samples.Count > GhostCodec.MaxSamples)
                return LapValidationResult.Fail("Lap is too long.");

            if (Vec2.Distance(samples[0].Position, track.StartPosition) > StartTolerance)
                return LapValidationResult.Fail("Lap does not start on the start line.");

            float maxStep = (kart.MaxSpeed + kart.DriftBoostSpeed + SpeedToleranceMetresPerSecond) * DailyChallenge.StepSeconds;
            float maxOffset = track.TrackLimit + TrackLimitTolerance;
            var tracker = new LapTracker(track);

            for (int i = 0; i < samples.Count; i++)
            {
                Vec2 p = samples[i].Position;

                if (i > 0 && Vec2.Distance(p, samples[i - 1].Position) > maxStep)
                    return LapValidationResult.Fail($"Kart moved too fast at step {i}.");

                if (track.DistanceToCenterline(p) > maxOffset)
                    return LapValidationResult.Fail($"Track limits: all four wheels past the white line at step {i}.");

                LapEvent e = tracker.Step(p);
                if (e == LapEvent.Finished && i != samples.Count - 1)
                    return LapValidationResult.Fail("Recording continues after the finish line.");
            }

            if (!tracker.Finished)
                return LapValidationResult.Fail("Lap never reached the finish line.");

            return LapValidationResult.Ok(tracker.FinishFrame, (int[])tracker.SplitFrames.Clone());
        }
    }
}
