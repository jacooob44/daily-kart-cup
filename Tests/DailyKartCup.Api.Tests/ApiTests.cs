using System.Net;
using System.Net.Http.Json;
using DailyKartCup.Core;
using Xunit;

namespace DailyKartCup.Api.Tests;

public class ApiTests : IDisposable
{
    readonly ApiFactory api = new();

    public void Dispose() => api.Dispose();

    record SubmitBody(bool Accepted, int Frames, int BestFrames, bool Improved, int Rank, int TotalPlayers, float TopPercent, int Streak, long RunId);
    record Entry(int Rank, string PlayerName, int Frames, long RunId, bool IsMe);
    record Group(string Code, string Name, int MemberCount);
    record Board(string Date, int TotalPlayers, List<Entry> Entries, Entry? Me, Group? Group);
    record Me(Guid PlayerId, string Name, int Streak, List<Group> Groups);
    record ErrorBody(string Error);
    record GhostBody(long RunId, string PlayerName, int Frames, string Ghost);

    Task<HttpResponseMessage> Submit(HttpClient client, string ghost, string? date = null) =>
        client.PostAsJsonAsync("/api/runs", new { date = date ?? api.Today, ghost });

    [Fact]
    public async Task Health_IsOk()
    {
        var response = await api.CreateClient().GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Root_ServesTheBrowserGame()
    {
        var response = await api.CreateClient().GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("blazor.webassembly.js", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task UnknownApiAddress_IsAJson404_NotTheGamePage()
    {
        var response = await api.CreateClient().GetAsync("/api/does-not-exist");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<ErrorBody>();
        Assert.False(string.IsNullOrEmpty(body!.Error));
    }

    [Theory]
    [InlineData("")]
    [InlineData("x")]
    [InlineData("this name is far too long")]
    [InlineData("<script>")]
    public async Task Register_RejectsBadNames(string name)
    {
        var response = await api.CreateClient().PostAsJsonAsync("/api/players", new { name });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Me_NeedsAValidToken()
    {
        var client = api.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/me")).StatusCode);

        client.DefaultRequestHeaders.Add("X-Player-Token", $"{Guid.NewGuid():N}.made-up-secret");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/me")).StatusCode);
    }

    [Fact]
    public async Task LegalLap_IsAcceptedAndTimedByTheServer()
    {
        var (client, _) = await api.RegisterAsync("Jacob");
        var response = await Submit(client, api.LegalLap(18f));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<SubmitBody>();
        Assert.True(body!.Accepted);
        Assert.True(body.Improved);
        Assert.Equal(1, body.Rank);
        Assert.Equal(1, body.Streak);
        float expectedSeconds = api.TodayChallenge.Track.Length / 18f;
        Assert.InRange(DailyChallenge.FramesToSeconds(body.Frames), expectedSeconds - 1f, expectedSeconds + 1f);
    }

    [Fact]
    public async Task SlowerLap_DoesNotReplaceBest()
    {
        var (client, _) = await api.RegisterAsync("Jacob");
        var fast = await (await Submit(client, api.LegalLap(20f))).Content.ReadFromJsonAsync<SubmitBody>();
        var slow = await (await Submit(client, api.LegalLap(12f))).Content.ReadFromJsonAsync<SubmitBody>();

        Assert.False(slow!.Improved);
        Assert.Equal(fast!.Frames, slow.BestFrames);
    }

    [Fact]
    public async Task SpeedHackedLap_IsRejected()
    {
        var (client, _) = await api.RegisterAsync("Cheater");
        var response = await Submit(client, api.LegalLap(80f));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ErrorBody>();
        Assert.Contains("too fast", error!.Error);
    }

    [Fact]
    public async Task Garbage_IsRejected()
    {
        var (client, _) = await api.RegisterAsync("Jacob");
        Assert.Equal(HttpStatusCode.BadRequest, (await Submit(client, "not base64!!")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Submit(client, Convert.ToBase64String(new byte[] { 1, 2, 3 }))).StatusCode);
    }

    [Fact]
    public async Task OldDays_AreClosed()
    {
        var (client, _) = await api.RegisterAsync("Jacob");
        api.Clock.Advance(TimeSpan.FromDays(1));
        var response = await Submit(client, api.LegalLap(18f), DailyChallenge.ToDateKey(DailyChallenge.FirstDay));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
    }

    [Fact]
    public async Task Leaderboard_RanksFastestFirst_AndShowsMe()
    {
        var (slowClient, _) = await api.RegisterAsync("Slowpoke");
        var (fastClient, _) = await api.RegisterAsync("Speedy");
        await Submit(slowClient, api.LegalLap(12f));
        await Submit(fastClient, api.LegalLap(20f));

        var board = await slowClient.GetFromJsonAsync<Board>($"/api/leaderboard?date={api.Today}");
        Assert.Equal(2, board!.TotalPlayers);
        Assert.Equal(new[] { "Speedy", "Slowpoke" }, board.Entries.Select(e => e.PlayerName));
        Assert.True(board.Entries[1].IsMe);
        Assert.Equal(2, board.Me!.Rank);
    }

    [Fact]
    public async Task Groups_InviteCodeFlow()
    {
        var (owner, _) = await api.RegisterAsync("Owner");
        var (friend, _) = await api.RegisterAsync("Friend");
        var (stranger, _) = await api.RegisterAsync("Stranger");

        var group = await (await owner.PostAsJsonAsync("/api/groups", new { name = "Kart Club" })).Content.ReadFromJsonAsync<Group>();
        Assert.Equal(6, group!.Code.Length);

        var joined = await (await friend.PostAsync($"/api/groups/{group.Code.ToLowerInvariant()}/join", null)).Content.ReadFromJsonAsync<Group>();
        Assert.Equal(2, joined!.MemberCount);

        await Submit(owner, api.LegalLap(15f));
        await Submit(friend, api.LegalLap(19f));
        await Submit(stranger, api.LegalLap(21f));

        var board = await owner.GetFromJsonAsync<Board>($"/api/groups/{group.Code}/leaderboard");
        Assert.Equal(new[] { "Friend", "Owner" }, board!.Entries.Select(e => e.PlayerName));

        var me = await friend.GetFromJsonAsync<Me>("/api/me");
        Assert.Equal("Kart Club", Assert.Single(me!.Groups).Name);
    }

    [Fact]
    public async Task UnknownGroup_Is404()
    {
        var (client, _) = await api.RegisterAsync("Jacob");
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync("/api/groups/ZZZZZZ/join", null)).StatusCode);
    }

    [Fact]
    public async Task Streak_CountsConsecutiveDays()
    {
        var (client, _) = await api.RegisterAsync("Daily");
        SubmitBody? last = null;
        for (int day = 0; day < 3; day++)
        {
            last = await (await Submit(client, api.LegalLap(18f))).Content.ReadFromJsonAsync<SubmitBody>();
            api.Clock.Advance(TimeSpan.FromDays(1));
        }
        Assert.Equal(3, last!.Streak);

        // Skipping a day breaks it.
        api.Clock.Advance(TimeSpan.FromDays(1));
        var me = await client.GetFromJsonAsync<Me>("/api/me");
        Assert.Equal(0, me!.Streak);
    }

    [Fact]
    public async Task Ghost_CanBeDownloaded()
    {
        var (client, _) = await api.RegisterAsync("Ghosty");
        var submitted = await (await Submit(client, api.LegalLap(18f))).Content.ReadFromJsonAsync<SubmitBody>();

        var ghost = await api.CreateClient().GetFromJsonAsync<GhostBody>($"/api/runs/{submitted!.RunId}/ghost");
        Assert.Equal("Ghosty", ghost!.PlayerName);
        Assert.Equal(submitted.Frames, GhostCodec.FromBase64(ghost.Ghost).Count - 1);
    }

    [Fact]
    public async Task Daily_HidesFutureTracks()
    {
        var client = api.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/daily")).StatusCode);
        string tomorrow = DailyChallenge.ToDateKey(DailyChallenge.FirstDay.AddDays(1));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/daily?date={tomorrow}")).StatusCode);
    }
}
