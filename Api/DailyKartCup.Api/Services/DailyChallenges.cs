using System.Collections.Concurrent;
using DailyKartCup.Core;

namespace DailyKartCup.Api.Services;

/// <summary>
/// Hands out the DailyChallenge (track + kart) for a date and knows what "today" is.
///
/// Uses TimeProvider instead of DateTime.UtcNow so tests can pretend it's any day.
/// Challenges are cached because generating a track takes a few milliseconds and
/// every lap submission needs one.
/// </summary>
public class DailyChallenges(TimeProvider time)
{
    /// <summary>Laps finished just before midnight UTC can still be submitted for a short while.</summary>
    public static readonly TimeSpan MidnightGrace = TimeSpan.FromMinutes(5);

    readonly ConcurrentDictionary<DateOnly, DailyChallenge> cache = new();

    public DateTime UtcNow => time.GetUtcNow().UtcDateTime;
    public DateOnly Today => DateOnly.FromDateTime(UtcNow);

    public DailyChallenge For(DateOnly day) =>
        cache.GetOrAdd(day, d => DailyChallenge.ForDate(d.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc)));

    /// <summary>Can a lap for this day still be submitted right now?</summary>
    public bool IsOpenForSubmissions(DateOnly day)
    {
        if (day == Today) return true;
        return day == Today.AddDays(-1) && UtcNow.TimeOfDay < MidnightGrace;
    }

    public static bool TryParseDay(string? text, out DateOnly day) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", out day);
}
