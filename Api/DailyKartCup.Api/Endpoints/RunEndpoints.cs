using DailyKartCup.Api.Data;
using DailyKartCup.Api.Services;
using DailyKartCup.Core;
using Microsoft.EntityFrameworkCore;

namespace DailyKartCup.Api.Endpoints;

public record SubmitRunRequest(string? Date, string? Ghost);

public record SubmitRunResponse(
    bool Accepted, string Reason, int Frames, int BestFrames, bool Improved,
    int Rank, int TotalPlayers, float TopPercent, int Streak, long RunId);

public record GhostResponse(long RunId, string PlayerName, int Frames, string Ghost);

public static class RunEndpoints
{
    /// <summary>Base64 of the longest lap we accept (GhostCodec.MaxSamples), plus some room.</summary>
    const int MaxGhostBase64Length = (5 + GhostCodec.MaxSamples * 6) * 4 / 3 + 16;

    public static void MapRunEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/runs", Submit).AddEndpointFilter<RequirePlayer>().RequireRateLimiting(RateLimits.Writes);
        app.MapGet("/api/runs/{id:long}/ghost", GetGhost);
    }

    /// <summary>
    /// Submit a lap. The server ignores any time the game might claim: it decodes the
    /// recorded positions, checks them against today's track and kart with the shared
    /// LapValidator, and counts the frames itself.
    /// </summary>
    static async Task<IResult> Submit(SubmitRunRequest request, HttpContext http, GameDb db, DailyChallenges days)
    {
        var player = RequirePlayer.Get(http);

        if (!DailyChallenges.TryParseDay(request.Date, out DateOnly day))
            return ApiErrors.BadRequest("Date must look like 2026-12-31.");
        if (!days.IsOpenForSubmissions(day))
            return ApiErrors.Rejected("That day's challenge is closed.");
        if (string.IsNullOrEmpty(request.Ghost) || request.Ghost.Length > MaxGhostBase64Length)
            return ApiErrors.BadRequest("Missing or oversized lap recording.");

        List<GhostSample> samples;
        byte[] ghostBytes;
        try
        {
            ghostBytes = Convert.FromBase64String(request.Ghost);
            samples = GhostCodec.Decode(ghostBytes);
        }
        catch (FormatException)
        {
            return ApiErrors.BadRequest("Lap recording is unreadable.");
        }

        var daily = days.For(day);
        var check = LapValidator.Validate(daily.Track, daily.Kart, samples);
        if (!check.IsValid) return ApiErrors.Rejected("Lap rejected: " + check.Reason);

        var run = await db.Runs.FirstOrDefaultAsync(r => r.PlayerId == player.Id && r.Day == day);
        bool improved = run is null || check.Frames < run.Frames;
        if (run is null)
        {
            run = new Run { PlayerId = player.Id, Day = day };
            db.Runs.Add(run);
        }
        run.Attempts++;
        if (improved)
        {
            run.Frames = check.Frames;
            run.Splits = string.Join(",", check.SplitFrames);
            run.Ghost = ghostBytes;
            run.SubmittedUtc = days.UtcNow;
        }
        await db.SaveChangesAsync();

        var dayRuns = db.Runs.Where(r => r.Day == day);
        int total = await dayRuns.CountAsync();
        int better = await dayRuns.CountAsync(r =>
            r.Frames < run.Frames || (r.Frames == run.Frames && r.SubmittedUtc < run.SubmittedUtc));
        int rank = better + 1;

        var played = await db.Runs.Where(r => r.PlayerId == player.Id).Select(r => r.Day).ToListAsync();

        return Results.Ok(new SubmitRunResponse(
            Accepted: true,
            Reason: "ok",
            Frames: check.Frames,
            BestFrames: run.Frames,
            Improved: improved,
            Rank: rank,
            TotalPlayers: total,
            TopPercent: 100f * rank / total,
            Streak: Streaks.Calculate(played, days.Today),
            RunId: run.Id));
    }

    /// <summary>Download someone's best lap to race against as a ghost.</summary>
    static async Task<IResult> GetGhost(long id, GameDb db)
    {
        var run = await db.Runs
            .Where(r => r.Id == id)
            .Select(r => new { r.Id, r.Player.Name, r.Frames, r.Ghost })
            .FirstOrDefaultAsync();

        return run is null
            ? ApiErrors.NotFound("No such lap.")
            : Results.Ok(new GhostResponse(run.Id, run.Name, run.Frames, Convert.ToBase64String(run.Ghost)));
    }
}
