namespace DailyKartCup.Api.Services;

public static class Streaks
{
    /// <summary>
    /// How many days in a row the player has set a time, counting back from today.
    /// If they haven't raced yet today, the streak from yesterday still counts
    /// (it isn't broken until the day is over).
    /// </summary>
    public static int Calculate(IEnumerable<DateOnly> daysPlayed, DateOnly today)
    {
        var days = new HashSet<DateOnly>(daysPlayed);
        DateOnly day = days.Contains(today) ? today : today.AddDays(-1);

        int streak = 0;
        while (days.Contains(day))
        {
            streak++;
            day = day.AddDays(-1);
        }
        return streak;
    }
}
