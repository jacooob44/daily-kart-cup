using System;
using System.Collections.Generic;
using System.Linq;
using DailyKartCup.Core;
using DailyKartCup.Kart;
using Xunit;
using Xunit.Abstractions;

namespace DailyKartCup.Tests
{
    public class CornerCoachTests
    {
        readonly ITestOutputHelper output;
        public CornerCoachTests(ITestOutputHelper output) => this.output = output;

        static DailyChallenge Day(int day) => DailyChallenge.ForDate(DailyChallenge.FirstDay.AddDays(day));

        [Fact]
        public void EveryDay_HasCornersInOrder_WithBrakingBeforeTheApex()
        {
            for (int day = 0; day < 60; day++)
            {
                var daily = Day(day);
                var coach = new CornerCoach(daily.Track, daily.Kart);
                var profile = new SpeedProfile(daily.Track, daily.Kart);

                Assert.True(coach.Corners.Length >= 4, $"day {day}: only {coach.Corners.Length} corners");
                int last = -1;
                foreach (var c in coach.Corners)
                {
                    Assert.True(c.BrakeIndex >= last, $"day {day}: corner {c.Number} out of order");
                    Assert.True(c.BrakeIndex <= c.TurnInIndex && c.TurnInIndex <= c.ApexIndex && c.ApexIndex <= c.ExitIndex);
                    Assert.True(profile.Speeds[c.BrakeIndex] - c.TargetSpeed >= SpeedProfile.BrakingZoneDrop - 0.01f);
                    last = c.ExitIndex;
                }
            }
        }

        /// <summary>Drive a robot lap and feed every step to the coach, the way the game does.</summary>
        static List<CornerResult> Coach(DailyChallenge daily, float bravery)
        {
            var track = daily.Track;
            var coach = new CornerCoach(track, daily.Kart);
            var progress = new LapProgress(track);
            var results = new List<CornerResult>();
            int seen = 0;
            foreach (var step in RobotDriver.Drive(track, daily.Kart, bravery))
            {
                coach.Step(progress.Step(step.Position), step.ForwardSpeed, step.BeyondTrackLimits);
                if (coach.ResultCount != seen)
                {
                    seen = coach.ResultCount;
                    results.Add(coach.LastResult!.Value);
                }
            }
            return results;
        }

        [Fact]
        public void AQuickCleanLap_IsMostlyPerfect()
        {
            for (int day = 0; day < 10; day++)
            {
                var daily = Day(day);
                var results = Coach(daily, Medals.GoldBravery);
                int perfect = results.Count(r => r.Verdict == CornerVerdict.Perfect);
                output.WriteLine($"day {day}: {perfect}/{results.Count} perfect: " +
                    string.Join(" ", results.Select(r => $"T{r.Corner.Number}:{r.EntryKmh:0}/{r.Corner.TargetKmh:0}{r.Verdict.ToString()[0]}")));
                Assert.True(results.Count >= 4);
                int clean = results.Count(r => r.Verdict is CornerVerdict.Perfect or CornerVerdict.Good);
                Assert.True(clean >= results.Count * 0.6, $"day {day}: only {clean}/{results.Count} clean corners");
                Assert.DoesNotContain(results, r => r.Verdict == CornerVerdict.TooFast);
            }
        }

        [Fact]
        public void ABraveLap_IsToldItWasTooFast()
        {
            for (int day = 0; day < 10; day++)
            {
                var results = Coach(Day(day), 1.15f);
                Assert.Contains(results, r => r.Verdict == CornerVerdict.TooFast);
            }
        }

        [Fact]
        public void ABraveLap_SaysHowFastYouArrived()
        {
            var daily = Day(3);
            var tooFast = Coach(daily, 1.15f).First(r => r.Verdict == CornerVerdict.TooFast);
            Assert.True(tooFast.EntrySpeed > tooFast.Corner.TargetSpeed * CornerCoach.TooFastRatio);
        }

        [Fact]
        public void ACarefulLap_IsToldItWasTooSlow()
        {
            for (int day = 0; day < 10; day++)
            {
                var results = Coach(Day(day), 0.75f);
                Assert.True(results.Count(r => r.Verdict == CornerVerdict.TooSlow) >= results.Count / 2);
                Assert.DoesNotContain(results, r => r.Verdict == CornerVerdict.TooFast);
            }
        }
    }
}
