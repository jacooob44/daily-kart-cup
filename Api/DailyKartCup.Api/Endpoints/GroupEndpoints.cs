using System.Security.Cryptography;
using DailyKartCup.Api.Data;
using DailyKartCup.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace DailyKartCup.Api.Endpoints;

public record CreateGroupRequest(string? Name);

/// <summary>
/// Friend groups. Creating one gives a 6-character code; anyone with the code
/// (usually via an invite link) can join. No friend requests, no accounts.
/// </summary>
public static class GroupEndpoints
{
    // No 0/O or 1/I/L, so codes are easy to read out loud.
    const string CodeAlphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
    const int CodeLength = 6;
    const int MaxGroupsPerPlayer = 20;
    const int MaxMembersPerGroup = 200;

    public static void MapGroupEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/groups", Create).AddEndpointFilter<RequirePlayer>().RequireRateLimiting(RateLimits.Writes);
        app.MapPost("/api/groups/{code}/join", Join).AddEndpointFilter<RequirePlayer>().RequireRateLimiting(RateLimits.Writes);
        app.MapGet("/api/groups/{code}/leaderboard", Leaderboard);
    }

    static async Task<IResult> Create(CreateGroupRequest request, HttpContext http, GameDb db, DailyChallenges days)
    {
        var player = RequirePlayer.Get(http);
        string name = (request.Name ?? "").Trim();
        if (name.Length is < 2 or > 32) return ApiErrors.BadRequest("Group names are 2-32 characters.");
        if (await db.GroupMembers.CountAsync(m => m.PlayerId == player.Id) >= MaxGroupsPerPlayer)
            return ApiErrors.BadRequest($"You can be in at most {MaxGroupsPerPlayer} groups.");

        string code;
        do code = NewCode(); while (await db.Groups.AnyAsync(g => g.Code == code));

        var group = new Group { Id = Guid.NewGuid(), Code = code, Name = name, OwnerId = player.Id, CreatedUtc = days.UtcNow };
        group.Members.Add(new GroupMember { PlayerId = player.Id, JoinedUtc = days.UtcNow });
        db.Groups.Add(group);
        await db.SaveChangesAsync();

        return Results.Ok(new GroupDto(code, name, 1));
    }

    static async Task<IResult> Join(string code, HttpContext http, GameDb db, DailyChallenges days)
    {
        var player = RequirePlayer.Get(http);
        code = code.Trim().ToUpperInvariant();

        var group = await db.Groups.Include(g => g.Members).FirstOrDefaultAsync(g => g.Code == code);
        if (group is null) return ApiErrors.NotFound("No group with that code.");

        if (group.Members.All(m => m.PlayerId != player.Id))
        {
            if (group.Members.Count >= MaxMembersPerGroup) return ApiErrors.BadRequest("That group is full.");
            if (await db.GroupMembers.CountAsync(m => m.PlayerId == player.Id) >= MaxGroupsPerPlayer)
                return ApiErrors.BadRequest($"You can be in at most {MaxGroupsPerPlayer} groups.");

            group.Members.Add(new GroupMember { PlayerId = player.Id, JoinedUtc = days.UtcNow });
            await db.SaveChangesAsync();
        }

        return Results.Ok(new GroupDto(group.Code, group.Name, group.Members.Count));
    }

    static async Task<IResult> Leaderboard(string code, string? date, HttpContext http, GameDb db, DailyChallenges days)
    {
        DateOnly day = days.Today;
        if (date is not null && !DailyChallenges.TryParseDay(date, out day))
            return ApiErrors.BadRequest("Date must look like 2026-12-31.");

        code = code.Trim().ToUpperInvariant();
        var group = await db.Groups
            .Where(g => g.Code == code)
            .Select(g => new { g.Id, g.Code, g.Name, Members = g.Members.Count })
            .FirstOrDefaultAsync();
        if (group is null) return ApiErrors.NotFound("No group with that code.");

        var me = await RequirePlayer.FindAsync(http, db);
        var memberIds = db.GroupMembers.Where(m => m.GroupId == group.Id).Select(m => m.PlayerId);
        var runs = db.Runs.Where(r => r.Day == day && memberIds.Contains(r.PlayerId));

        return Results.Ok(await Leaderboards.BuildAsync(runs, day, me?.Id, MaxMembersPerGroup,
            new GroupDto(group.Code, group.Name, group.Members)));
    }

    static string NewCode() =>
        new(Enumerable.Range(0, CodeLength).Select(_ => CodeAlphabet[RandomNumberGenerator.GetInt32(CodeAlphabet.Length)]).ToArray());
}
