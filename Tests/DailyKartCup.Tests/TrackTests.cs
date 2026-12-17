using System;
using System.Linq;
using DailyKartCup.Core;
using DailyKartCup.Kart;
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
            float flatOutTotal = 0f;
            for (int day = 0; day < 365; day++)
            {
                var daily = DailyChallenge.ForDate(DailyChallenge.FirstDay.AddDays(day));
                var track = daily.Track;

                Assert.InRange(track.Length, TrackGenerator.MinLength - 5f, TrackGenerator.MaxLength + 5f);

                // Every day must have slow corners, one decent straight but no endless ones.
                TrackGenerator.Describe(track.Points, track.Spacing, out int slowCorners, out float longestStraight);
                Assert.True(slowCorners >= TrackGenerator.MinSlowCorners, $"day {day}: only {slowCorners} slow corners");
                Assert.InRange(longestStraight, TrackGenerator.MinLongestStraight, TrackGenerator.MaxLongestStraight);

                // "Just hold W" must not work: with a standard kart, at most half the lap is
                // flat out and you have to brake hard at least 5 times.
                var profile = new SpeedProfile(track, TrackGenerator.ReferenceKart);
                Assert.True(profile.FlatOutShare <= TrackGenerator.MaxFlatOutShare, $"day {day}: {profile.FlatOutShare:P0} flat out");
                Assert.True(profile.BrakingZones >= TrackGenerator.MinBrakingZones, $"day {day}: {profile.BrakingZones} braking zones");

                // With the day's own kart too: never mostly flat out, and plenty of braking zones.
                var dayProfile = new SpeedProfile(track, daily.Kart);
                Assert.True(dayProfile.FlatOutShare <= 0.6f, $"day {day}: {dayProfile.FlatOutShare:P0} flat out with the day's kart");
                Assert.True(dayProfile.BrakingZones >= 5, $"day {day}: {dayProfile.BrakingZones} braking zones with the day's kart");
                flatOutTotal += dayProfile.FlatOutShare;

                // ...and the slowest corner really does force this day's kart to slow down.
                float tightest = TrackGenerator.CornerRadii(track.Points, track.Spacing).Min();
                Assert.True(tightest >= TrackGenerator.MinCornerRadius - 0.01f);
                Assert.True(KartSimulation.MaxCornerSpeed(tightest, daily.Kart) < daily.Kart.MaxSpeed * 0.8f, $"day {day}: no hairpin");
                Assert.Equal(TrackGenerator.CheckpointCount + 1, track.Gates.Length);

                // Points should be evenly spaced, and the loop must close.
                for (int i = 0; i < track.Count; i++)
                    Assert.InRange(Vec2.Distance(track.Point(i), track.Point(i + 1)), 1.5f, 2.5f);
            }
            // On average, most of the lap is about braking points and corner speed.
            Assert.True(flatOutTotal / 365f <= 0.4f, $"on average {flatOutTotal / 365f:P0} flat out");
        }

        [Fact]
        public void TheGenerator_NeverHasToFallBackToAnOval()
        {
            for (int day = 0; day < 365; day++)
            {
                int seed = DailyChallenge.ForDate(DailyChallenge.FirstDay.AddDays(day)).Seed;
                TrackGenerator.Generate(seed, TrackGenerator.DefaultWidth, out int attempts);
                Assert.True(attempts <= 1000, $"day {day} gave up");
            }
        }

        [Fact]
        public void Medals_AreReachableAndInOrder()
        {
            var day = DailyChallenge.ForDate(DailyChallenge.FirstDay);
            var medals = new Medals(day.Track, day.Kart);
            Assert.True(LapValidator.Validate(day.Track, day.Kart, medals.GoldLap).IsValid, "the gold lap must be a legal lap");
            Assert.True(medals.GoldFrames < medals.SilverFrames && medals.SilverFrames < medals.BronzeFrames);
            Assert.Equal(3, medals.MedalFor(medals.GoldFrames));
            Assert.Equal(2, medals.MedalFor(medals.GoldFrames + 1));
            Assert.Equal(0, medals.MedalFor(medals.BronzeFrames + 1));
        }

        [Fact]
        public void SpeedProfile_CountsBrakingZones()
        {
            // An oval has two tight ends: two braking zones, and flat out on the straights.
            var points = new Vec2[326]; // about 2 m apart
            for (int i = 0; i < points.Length; i++)
            {
                double a = -Math.PI * 2 * i / points.Length;
                points[i] = new Vec2((float)Math.Cos(a) * 160f, (float)Math.Sin(a) * 18f);
            }
            var oval = new Track(0, points, 10f, 2f, 3);
            var profile = new SpeedProfile(oval, TrackGenerator.ReferenceKart);
            Assert.Equal(2, profile.BrakingZones);
            Assert.True(profile.FlatOutShare > 0.3f);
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
