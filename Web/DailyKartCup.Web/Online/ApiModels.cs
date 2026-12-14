namespace DailyKartCup.Web.Online;

// Data shapes sent to and from the server as JSON. ASP.NET Core writes camelCase JSON
// and System.Text.Json's web defaults read it into these PascalCase records.

public record RegisterRequest(string Name);
public record RegisterResponse(string PlayerId, string Name, string Token);

public record GroupInfo(string Code, string Name, int MemberCount);
public record MeResponse(string PlayerId, string Name, int Streak, GroupInfo[]? Groups);

public record SubmitRunRequest(string Date, string Ghost);
public record SubmitRunResponse(
    bool Accepted, string Reason, int Frames, int BestFrames, bool Improved,
    int Rank, int TotalPlayers, float TopPercent, int Streak, long RunId);

public record LeaderboardEntry(int Rank, string PlayerName, int Frames, long RunId, bool IsMe);
public record LeaderboardResponse(string Date, int TotalPlayers, LeaderboardEntry[]? Entries, LeaderboardEntry? Me, GroupInfo? Group);

public record CreateGroupRequest(string Name);
public record GhostResponse(long RunId, string PlayerName, int Frames, string Ghost);
public record ErrorResponse(string? Error);
