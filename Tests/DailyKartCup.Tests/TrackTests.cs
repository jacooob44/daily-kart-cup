using System;
using System.Linq;
using DailyKartCup.Core;
using Xunit;

namespace DailyKartCup.Tests
{
    public class TrackTests
    {
        [Fact]
        public void SameSeed_GivesIdenticalTrack()
        {
            var a = TrackGenerator.Generate(12345);
            var b = TrackGenerator.Generate(12345);
            Assert.Equal(a.Points, b.Points);
        }

        [Fact]
        public void DifferentSeeds_GiveDifferentTracks()
        {
            var a = TrackGenerator.Generate(1);
            var b = TrackGenerator.Generate(2);
            Assert.NotEqual(a.Points, b.Points);
        }

        [Fact]
        public void AYearOfDailyTracks_AreAllSensible()
        {
            for (int day = 0; day < 365; day++)
            {
                var daily = DailyChallenge.ForDate(DailyChallenge.FirstDay.AddDays(day));
                var track = daily.Track;

                Assert.InRange(track.Length, 400f, 1150f);
                Assert.Equal(TrackGenerator.CheckpointCount + 1, track.Gates.Length);

                // Points should be evenly spaced, and the loop must close.
                for (int i = 0; i < track.Count; i++)
                    Assert.InRange(Vec2.Distance(track.Point(i), track.Point(i + 1)), 1.5f, 2.5f);
            }
        }

        [Fact]
        public void DailyChallenge_IsStableForADate()
        {
            var date = new DateTime(2027, 3, 1, 0, 0, 0, DateTimeKind.Utc);
            var a = DailyChallenge.ForDate(date);
            var b = DailyChallenge.ForDate(date.AddHours(15));
            Assert.Equal(a.Seed, b.Seed);
            Assert.Equal(a.KartName, b.KartName);
            Assert.Equal(a.Kart.MaxSpeed, b.Kart.MaxSpeed);
            Assert.Equal(78, a.DayNumber);
        }

        [Fact]
        public void FirstDay_IsNumberOne()
        {
            Assert.Equal(1, DailyChallenge.ForDate(DailyChallenge.FirstDay).DayNumber);
        }

        [Fact]
        public void FormatTime_ShowsMinutesSecondsMillis()
        {
            Assert.Equal("0:41.350", DailyChallenge.FormatTime(2481)); // 2481 / 60 = 41.35 s
            Assert.Equal("1:02.000", DailyChallenge.FormatTime(62 * 60));
        }

        [Fact]
        public void DistanceToCenterline_IsZeroOnTheLine()
        {
            var track = TrackGenerator.Generate(99);
            Assert.True(track.DistanceToCenterline(track.Points[10]) < 0.01f);
            Vec2 off = track.Points[10] + track.Direction(10).Right * 3f;
            Assert.InRange(track.DistanceToCenterline(off), 2.5f, 3.1f);
        }
    }
}
