using DailyKartCup.Api.Services;

namespace DailyKartCup.Api.Endpoints;

public record KartDto(string Name, int SpeedStars, int AccelerationStars, int GripStars, int BrakingStars,
    float MaxSpeed, float Acceleration, float Grip, float TurnSpeed, float CornerGrip, float BrakeDeceleration);

public record TrackDto(string Name, float Width, float Length, float[][] Points, int[] GateIndices);

public record DailyDto(string Date, int DayNumber, int Seed, KartDto Kart, TrackDto Track);

public static class DailyEndpoints
{
    public static void MapDailyEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/daily", Get);
    }

    /// <summary>
    /// Today's track and kart as data. The game doesn't need this (it builds the
    /// track itself from the date), but tools do, like tools/track_preview.py.
    /// Future days are hidden so nobody can practise tomorrow's track.
    /// </summary>
    static IResult Get(string? date, DailyChallenges days)
    {
        DateOnly day = days.Today;
        if (date is not null && !DailyChallenges.TryParseDay(date, out day))
            return ApiErrors.BadRequest("Date must look like 2026-12-31.");
        if (day > days.Today) return ApiErrors.NotFound("No peeking at future tracks!");

        var d = days.For(day);
        var k = d.Kart;
        return Results.Ok(new DailyDto(
            d.DateKey, d.DayNumber, d.Seed,
            new KartDto(d.KartName, d.Ratings.Speed, d.Ratings.Acceleration, d.Ratings.Grip, d.Ratings.Braking,
                k.MaxSpeed, k.Acceleration, k.Grip, k.TurnSpeed, k.CornerGrip, k.BrakeDeceleration),
            new TrackDto(d.TrackName, d.Track.Width, d.Track.Length,
                d.Track.Points.Select(p => new[] { p.X, p.Z }).ToArray(),
                d.Track.Gates.Select(g => g.PointIndex).ToArray())));
    }
}
