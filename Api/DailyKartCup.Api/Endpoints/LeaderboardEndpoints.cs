using DailyKartCup.Api.Data;
using DailyKartCup.Api.Services;

namespace DailyKartCup.Api.Endpoints;

public static class LeaderboardEndpoints
{
    public static void MapLeaderboardEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/leaderboard", Global);
    }

    /// <summary>Today's (or another day's) ranking for everyone. Signing in is optional; if you do, "me" is filled in.</summary>
    static async Task<IResult> Global(string? date, int? limit, HttpContext http, GameDb db, DailyChallenges days)
    {
        DateOnly day = days.Today;
        if (date is not null && !DailyChallenges.TryParseDay(date, out day))
            return ApiErrors.BadRequest("Date must look like 2026-12-31.");

        var me = await RequirePlayer.FindAsync(http, db);
        int take = Math.Clamp(limit ?? 20, 1, 100);
        return Results.Ok(await Leaderboards.BuildAsync(db.Runs.Where(r => r.Day == day), day, me?.Id, take));
    }
}
