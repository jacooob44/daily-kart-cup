using System.Text.RegularExpressions;
using DailyKartCup.Api.Data;
using DailyKartCup.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace DailyKartCup.Api.Endpoints;

public record RegisterRequest(string? Name);
public record RegisterResponse(Guid PlayerId, string Name, string Token);
public record MeResponse(Guid PlayerId, string Name, int Streak, List<GroupDto> Groups);

public static partial class PlayerEndpoints
{
    public static void MapPlayerEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/players", Register).RequireRateLimiting(RateLimits.Writes);
        app.MapGet("/api/me", Me).AddEndpointFilter<RequirePlayer>();
    }

    /// <summary>Create a player. The token in the response is the only way to act as them, so the game keeps it.</summary>
    static async Task<IResult> Register(RegisterRequest request, GameDb db, DailyChallenges days)
    {
        string? name = CleanName(request.Name);
        if (name is null) return ApiErrors.BadRequest("Names are 2-16 letters, numbers, spaces, - or _.");

        var id = Guid.NewGuid();
        var (token, hash) = PlayerTokens.Create(id);
        db.Players.Add(new Player { Id = id, Name = name, TokenHash = hash, CreatedUtc = days.UtcNow });
        await db.SaveChangesAsync();

        return Results.Ok(new RegisterResponse(id, name, token));
    }

    static async Task<IResult> Me(HttpContext http, GameDb db, DailyChallenges days)
    {
        var player = RequirePlayer.Get(http);

        var played = await db.Runs.Where(r => r.PlayerId == player.Id).Select(r => r.Day).ToListAsync();
        var groups = await db.GroupMembers
            .Where(m => m.PlayerId == player.Id)
            .OrderByDescending(m => m.JoinedUtc)
            .Select(m => new GroupDto(m.Group.Code, m.Group.Name, m.Group.Members.Count))
            .ToListAsync();

        return Results.Ok(new MeResponse(player.Id, player.Name, Streaks.Calculate(played, days.Today), groups));
    }

    public static string? CleanName(string? raw)
    {
        if (raw is null) return null;
        string name = MultipleSpaces().Replace(raw.Trim(), " ");
        return name.Length is >= 2 and <= 16 && AllowedName().IsMatch(name) ? name : null;
    }

    [GeneratedRegex(@"^[\p{L}\p{N} _\-]+$")]
    private static partial Regex AllowedName();

    [GeneratedRegex(@"\s+")]
    private static partial Regex MultipleSpaces();
}
