using System;
using System.Globalization;
using DailyKartCup.Kart;

namespace DailyKartCup.Core
{
    /// <summary>1-5 star ratings shown to the player for the kart of the day.</summary>
    public struct KartRatings
    {
        public int Speed;
        public int Acceleration;
        public int Grip;
        public int Drift;
    }

    /// <summary>
    /// Everything about one day's challenge: the track, the kart and their names.
    /// Built purely from the date, so the game can make today's track offline and the
    /// server makes exactly the same one to check laps.
    /// Days are counted in UTC so everyone in the world races the same track.
    /// </summary>
    public sealed class DailyChallenge
    {
        /// <summary>Day #1.</summary>
        public static readonly DateTime FirstDay = new DateTime(2026, 12, 14, 0, 0, 0, DateTimeKind.Utc);

        /// <summary>Physics steps per second. Lap times are counted in these steps.</summary>
        public const int StepsPerSecond = 60;
        public const float StepSeconds = 1f / StepsPerSecond;

        public DateTime Date { get; }
        public int DayNumber { get; }
        public int Seed { get; }
        public Track Track { get; }
        public KartTuning Kart { get; }
        public string KartName { get; }
        public string TrackName { get; }
        public KartRatings Ratings { get; }

        public string DateKey => ToDateKey(Date);

        static readonly string[] KartAdjectives =
            { "Zippy", "Turbo", "Rusty", "Lucky", "Grumpy", "Sneaky", "Bouncy", "Mighty", "Sly", "Rapid", "Wobbly", "Feisty" };
        static readonly string[] KartNouns =
            { "Hornet", "Badger", "Comet", "Pickle", "Gecko", "Rocket", "Otter", "Falcon", "Biscuit", "Viper", "Moose", "Sprout" };
        static readonly string[] TrackPrefixes =
            { "Pine", "Gravel", "Harbour", "Copper", "Maple", "Thunder", "Sunny", "Windmill", "Quarry", "Orchard", "Lakeside", "Canyon" };
        static readonly string[] TrackSuffixes =
            { "Ring", "Loop", "Circuit", "Raceway", "Park", "Speedway", "Bends", "Run" };

        DailyChallenge(DateTime date)
        {
            Date = date.Date;
            DayNumber = (int)(Date - FirstDay.Date).TotalDays + 1;
            Seed = (int)DeterministicRandom.HashString("daily-kart-cup/" + DateKey);
            Track = TrackGenerator.Generate(Seed);

            var rng = new DeterministicRandom((ulong)(uint)Seed * 31UL + 7UL);
            KartName = rng.Pick(KartAdjectives) + " " + rng.Pick(KartNouns);
            TrackName = rng.Pick(TrackPrefixes) + " " + rng.Pick(TrackSuffixes);

            // Each value is picked inside a range that is still fun to drive.
            float speed = rng.Range(0f, 1f), accel = rng.Range(0f, 1f), grip = rng.Range(0f, 1f), drift = rng.Range(0f, 1f);
            float cornerGrip = Lerp(15.5f, 18.5f, grip);
            Kart = new KartTuning
            {
                MaxSpeed = Lerp(25f, 29f, speed),
                Acceleration = Lerp(14f, 18f, accel),
                CornerGrip = cornerGrip,
                DriftCornerGrip = cornerGrip * Lerp(1.18f, 1.32f, drift),
                Grip = Lerp(30f, 50f, grip),
                DriftGrip = Lerp(5.5f, 3.8f, drift), // lower drift grip = bigger drift angle
                DriftBoostSpeed = Lerp(2.5f, 3.5f, drift),
                DriftSuperBoostSpeed = Lerp(4.5f, 6.5f, drift),
            };
            Ratings = new KartRatings
            {
                Speed = Stars(speed),
                Acceleration = Stars(accel),
                Grip = Stars(grip),
                Drift = Stars(drift),
            };
        }

        public static DailyChallenge ForDate(DateTime utcDate) => new DailyChallenge(utcDate);

        public static DailyChallenge Today() => ForDate(DateTime.UtcNow);

        public static string ToDateKey(DateTime date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        public static bool TryParseDateKey(string key, out DateTime date) =>
            DateTime.TryParseExact(key, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out date);

        public static float FramesToSeconds(int frames) => frames * StepSeconds;

        /// <summary>Formats a lap as 0:41.350.</summary>
        public static string FormatTime(int frames)
        {
            int ms = (int)Math.Round(frames * 1000.0 / StepsPerSecond);
            return $"{ms / 60000}:{ms / 1000 % 60:00}.{ms % 1000:000}";
        }

        static float Lerp(float a, float b, float t) => a + (b - a) * t;
        static int Stars(float t) => 1 + Math.Min(4, (int)(t * 5f));
    }
}
