using DailyKartCup.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace DailyKartCup.Api.Services;

public record LeaderboardEntryDto(int Rank, string PlayerName, int Frames, long RunId, bool IsMe);

public record GroupDto(string Code, string Name, int MemberCount);

public record LeaderboardDto(string Date, int TotalPlayers, List<LeaderboardEntryDto> Entries, LeaderboardEntryDto? Me, GroupDto? Group);

/// <summary>
/// Builds a day's ranking. Faster lap = better; on a tie, whoever set it first wins.
/// Works for "everyone" and for a friend group (just a smaller set of runs).
/// </summary>
public static class Leaderboards
{
    public static async Task<LeaderboardDto> BuildAsync(IQueryable<Run> runsForDay, DateOnly day, Guid? meId, int limit, GroupDto? group = null)
    {
        int total = await runsForDay.CountAsync();

        var top = await runsForDay
            .OrderBy(r => r.Frames).ThenBy(r => r.SubmittedUtc)
            .Take(limit)
            .Select(r => new { r.Id, r.PlayerId, r.Player.Name, r.Frames })
            .ToListAsync();

        var entries = top
            .Select((r, i) => new LeaderboardEntryDto(i + 1, r.Name, r.Frames, r.Id, r.PlayerId == meId))
            .ToList();

        LeaderboardEntryDto? me = entries.FirstOrDefault(e => e.IsMe);
        if (me is null && meId is not null)
        {
            var mine = await runsForDay.Where(r => r.PlayerId == meId)
                .Select(r => new { r.Id, r.Player.Name, r.Frames, r.SubmittedUtc })
                .FirstOrDefaultAsync();
            if (mine is not null)
            {
                int better = await runsForDay.CountAsync(r =>
                    r.Frames < mine.Frames || (r.Frames == mine.Frames && r.SubmittedUtc < mine.SubmittedUtc));
                me = new LeaderboardEntryDto(better + 1, mine.Name, mine.Frames, mine.Id, true);
            }
        }

        return new LeaderboardDto(day.ToString("yyyy-MM-dd"), total, entries, me, group);
    }
}
