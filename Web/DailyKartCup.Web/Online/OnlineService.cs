using System.Net;
using System.Net.Http.Json;
using DailyKartCup.Web.Game;

namespace DailyKartCup.Web.Online;

public enum OnlineStatus
{
    Connecting,
    /// <summary>Server is up, but we don't have a player yet: ask for a name.</summary>
    NeedsName,
    Ready,
    /// <summary>No server (or the player chose offline). The game still works, just no leaderboards.</summary>
    Offline,
}

/// <summary>
/// Everything online: who you are, submitting laps, leaderboards, friend groups and
/// downloading friends' ghosts. The rest of the game only talks to this class.
///
/// Friends work by invite link: a group has a short code, and opening the game with
/// ?group=CODE in the address joins it. No passwords or e-mails needed.
/// </summary>
public sealed class OnlineService
{
    public const string TokenHeader = "X-Player-Token";

    readonly HttpClient http;
    readonly LocalStore store;
    string dateKey = "";
    string? pendingInviteCode;

    public OnlineStatus Status { get; private set; } = OnlineStatus.Connecting;
    public string? LastError { get; private set; }
    public bool Busy { get; private set; }
    public int Streak { get; private set; }
    public List<GroupInfo> Groups { get; } = [];
    public LeaderboardResponse? GlobalBoard { get; private set; }
    public Dictionary<string, LeaderboardResponse> GroupBoards { get; } = [];
    public SubmitRunResponse? LastSubmit { get; private set; }
    public bool Submitting { get; private set; }
    public string PlayerName => store.PlayerName;

    /// <summary>Something changed that the screen should show.</summary>
    public event Action? Changed;

    public OnlineService(HttpClient http, LocalStore store)
    {
        this.http = http;
        this.store = store;
        // Free servers sleep when nobody plays; waking one up takes up to a minute.
        http.Timeout = TimeSpan.FromSeconds(75);
    }

    public async Task StartAsync(string todayKey, string? inviteCode)
    {
        dateKey = todayKey;
        pendingInviteCode = inviteCode;
        Status = OnlineStatus.Connecting;
        Notify();

        if (store.IsRegistered)
        {
            await LoadMeAsync();
            return;
        }

        // Is the server there at all? Decides between "pick a name" and "offline".
        var health = await SendAsync<object>(HttpMethod.Get, "/health");
        Status = health.Ok
            ? (store.ChoseOffline && pendingInviteCode == null ? OnlineStatus.Offline : OnlineStatus.NeedsName)
            : OnlineStatus.Offline;
        Notify();
    }

    // ---------- Player ----------

    public async Task RegisterAsync(string name)
    {
        Busy = true;
        Notify();
        var result = await SendAsync<RegisterResponse>(HttpMethod.Post, "/api/players", new RegisterRequest(name));
        Busy = false;
        if (result.Ok)
        {
            store.Token = result.Value!.Token;
            store.PlayerName = result.Value.Name;
            store.ChoseOffline = false;
            await LoadMeAsync();
        }
        else
        {
            LastError = result.Error;
            Notify();
        }
    }

    public void PlayOffline()
    {
        store.ChoseOffline = true;
        Status = OnlineStatus.Offline;
        Notify();
    }

    /// <summary>From offline mode back to the name screen (if the server is reachable).</summary>
    public Task GoOnlineAsync()
    {
        store.ChoseOffline = false;
        return StartAsync(dateKey, pendingInviteCode);
    }

    async Task LoadMeAsync()
    {
        var result = await SendAsync<MeResponse>(HttpMethod.Get, "/api/me");
        if (result.Ok)
        {
            var me = result.Value!;
            store.PlayerName = me.Name;
            Streak = me.Streak;
            Groups.Clear();
            Groups.AddRange(me.Groups ?? []);
            Status = OnlineStatus.Ready;
            LastError = null;
            Notify();

            if (pendingInviteCode != null)
            {
                string code = pendingInviteCode;
                pendingInviteCode = null;
                await JoinGroupAsync(code);
            }
            await RefreshLeaderboardsAsync();
        }
        else if (result.Status == HttpStatusCode.Unauthorized)
        {
            // The server doesn't know this token (e.g. the database was reset). Start fresh.
            store.Token = "";
            Status = OnlineStatus.NeedsName;
            Notify();
        }
        else
        {
            Status = OnlineStatus.Offline;
            LastError = result.Error;
            Notify();
        }
    }

    // ---------- Laps ----------

    public async Task SubmitLapAsync(string ghostBase64)
    {
        if (Status != OnlineStatus.Ready) return;
        Submitting = true;
        Notify();
        var result = await SendAsync<SubmitRunResponse>(HttpMethod.Post, "/api/runs", new SubmitRunRequest(dateKey, ghostBase64));
        Submitting = false;
        if (result.Ok)
        {
            LastSubmit = result.Value;
            Streak = result.Value!.Streak;
            await RefreshLeaderboardsAsync();
        }
        else
        {
            LastError = "Lap not submitted: " + result.Error;
        }
        Notify();
    }

    public async Task<GhostResponse?> FetchGhostAsync(long runId)
    {
        var result = await SendAsync<GhostResponse>(HttpMethod.Get, $"/api/runs/{runId}/ghost");
        return result.Value;
    }

    // ---------- Leaderboards ----------

    public async Task RefreshLeaderboardsAsync()
    {
        if (Status != OnlineStatus.Ready) return;

        var global = await SendAsync<LeaderboardResponse>(HttpMethod.Get, $"/api/leaderboard?date={dateKey}&limit=10");
        if (global.Ok) GlobalBoard = global.Value;

        foreach (var group in Groups.ToList())
        {
            var board = await SendAsync<LeaderboardResponse>(HttpMethod.Get, $"/api/groups/{group.Code}/leaderboard?date={dateKey}");
            if (board.Ok) GroupBoards[group.Code] = board.Value!;
        }
        Notify();
    }

    // ---------- Friend groups ----------

    public async Task<GroupInfo?> CreateGroupAsync(string name)
    {
        Busy = true;
        Notify();
        var result = await SendAsync<GroupInfo>(HttpMethod.Post, "/api/groups", new CreateGroupRequest(name));
        Busy = false;
        if (!result.Ok)
        {
            LastError = result.Error;
            Notify();
            return null;
        }
        AddOrReplaceGroup(result.Value!);
        await RefreshLeaderboardsAsync();
        return result.Value;
    }

    public async Task JoinGroupAsync(string code)
    {
        var result = await SendAsync<GroupInfo>(HttpMethod.Post, $"/api/groups/{Uri.EscapeDataString(code)}/join");
        if (result.Ok) AddOrReplaceGroup(result.Value!);
        else LastError = "Couldn't join group: " + result.Error;
        Notify();
    }

    void AddOrReplaceGroup(GroupInfo group)
    {
        Groups.RemoveAll(g => g.Code == group.Code);
        Groups.Insert(0, group);
        Notify();
    }

    void Notify() => Changed?.Invoke();

    // ---------- HTTP ----------

    readonly record struct Result<T>(bool Ok, T? Value, HttpStatusCode Status, string? Error);

    async Task<Result<T>> SendAsync<T>(HttpMethod method, string path, object? body = null)
    {
        try
        {
            using var request = new HttpRequestMessage(method, path.TrimStart('/'));
            if (body != null) request.Content = JsonContent.Create(body);
            if (store.Token.Length > 0) request.Headers.Add(TokenHeader, store.Token);

            using var response = await http.SendAsync(request);
            if (response.IsSuccessStatusCode)
            {
                T? value = typeof(T) == typeof(object) ? default : await response.Content.ReadFromJsonAsync<T>();
                return new Result<T>(true, value, response.StatusCode, null);
            }

            string message = $"Server error {(int)response.StatusCode}.";
            try
            {
                var error = await response.Content.ReadFromJsonAsync<ErrorResponse>();
                if (!string.IsNullOrEmpty(error?.Error)) message = error.Error;
            }
            catch (Exception)
            {
                // Not JSON: keep the generic message.
            }
            return new Result<T>(false, default, response.StatusCode, message);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return new Result<T>(false, default, 0, "Can't reach the server.");
        }
    }
}
