using DailyKartCup.Core;
using DailyKartCup.Kart;
using DailyKartCup.Web.Game;
using DailyKartCup.Web.Online;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;

namespace DailyKartCup.Web.Components;

/// <summary>
/// The whole game screen. The 3D view is drawn by wwwroot/js/game.js (three.js); this
/// component runs the race in C# and draws the HUD and menus on top as normal HTML.
///
/// Each animation frame, JavaScript calls <see cref="Tick"/> with the time that passed
/// and the buttons held. We run as many fixed 1/60 s physics steps as fit in that time
/// and send back where everything should be drawn. Fixed steps mean the kart drives
/// the same at 30, 60 or 144 fps; smoothing between steps keeps the picture fluid.
///
/// game.js calls Tick through <see cref="GameInterop"/> ([JSExport]), which passes plain
/// numbers straight across. The older [JSInvokable] route turns every call into JSON text
/// and back, which is fine for button clicks but wasteful 60+ times a second.
/// </summary>
public partial class GameScreen : IAsyncDisposable
{
    [Inject] IJSRuntime JS { get; set; } = default!;
    [Inject] NavigationManager Navigation { get; set; } = default!;
    [Inject] LocalStore Store { get; set; } = default!;
    [Inject] internal OnlineService Online { get; set; } = default!;

    DailyChallenge daily = default!;
    RaceSession race = default!;
    IJSObjectReference? module;
    DotNetObjectReference<GameScreen>? self;

    double accumulator;
    object? lastHud;
    float alpha;
    long friendGhostRunId;
    bool submittedOnce;

    // UI state
    string nameInput = "";
    internal string groupNameInput = "";
    internal string boardTab = "world";
    bool showBoard;
    string? toast;
    DateTime toastUntil;

    protected override void OnInitialized()
    {
        daily = DailyChallenge.ForDate(DateTime.UtcNow);
        race = new RaceSession(daily, Store);
        race.LapFinished += OnLapFinished;
        Online.Changed += OnOnlineChanged;
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender) return;

        self = DotNetObjectReference.Create(this);
        GameInterop.Current = this;
        module = await JS.InvokeAsync<IJSObjectReference>("import", "./js/game.js");
        var track = daily.Track;
        await module.InvokeVoidAsync("start", self, new
        {
            points = track.Points.SelectMany(p => new[] { p.X, p.Z }).ToArray(),
            halfWidth = track.HalfWidth,
            barrierMargin = Track.BarrierMargin,
            gates = track.Gates.Select(g => g.PointIndex).ToArray(),
            corners = Scenery.Corners(track),
            kerbWidth = KartBody.KerbWidth,
            trees = Scenery.Trees(track),
        });

        await Online.StartAsync(daily.DateKey, ReadInviteCode());
    }

    // Filled in every frame and handed to JavaScript. Reusing one array means no garbage per frame.
    readonly double[] frameOut = new double[24];

    /// <summary>
    /// Fallback for browsers where the fast route isn't available (see game.js).
    /// Same as <see cref="Tick"/>, but goes through JSON.
    /// </summary>
    [JSInvokable("Tick")]
    public double[] TickJson(double dt, float throttle, float steer, bool restart, bool toggleGhosts) =>
        Tick(dt, throttle, steer, restart, toggleGhosts);

    /// <summary>Called by game.js every animation frame. Returns what to draw (see game.js for the layout).</summary>
    internal double[] Tick(double dt, float throttle, float steer, bool restart, bool toggleGhosts)
    {
        if (restart) race.Restart();
        if (toggleGhosts) race.ToggleGhosts();

        var input = new KartInputFrame { Throttle = throttle, Steer = steer };

        // Hold everything while the "pick a name" box is open.
        if (Online.Status == OnlineStatus.NeedsName) dt = 0;

        // Fixed steps. Cap the backlog so a stalled tab doesn't fast-forward the race.
        accumulator = Math.Min(accumulator + dt, 0.25);
        while (accumulator >= DailyChallenge.StepSeconds)
        {
            race.Step(input);
            accumulator -= DailyChallenge.StepSeconds;
        }
        alpha = (float)(accumulator / DailyChallenge.StepSeconds);

        // Smooth between the last two physics steps.
        Vec2 position = Vec2.Lerp(race.PreviousPosition, race.Kart.Position, alpha);
        float yaw = Angles.Lerp(race.PreviousYaw, race.Kart.Motion.Yaw, alpha);
        var motion = race.Kart.Motion;

        double ghostFrame = race.State switch
        {
            RaceState.Racing => race.Frame + alpha,
            RaceState.Finished => race.LastFrames,
            _ => 0,
        };
        bool showPb = race.PersonalBestGhost.TryGetPose(ghostFrame, out float px, out float pz, out float pyaw) && race.ShowGhosts;
        bool showFriend = race.FriendGhost.TryGetPose(ghostFrame, out float fx, out float fz, out float fyaw) && race.ShowGhosts;

        // Live gaps: when did the ghosts reach the spot where you are now?
        float? gapToBest = race.State == RaceState.Racing ? race.PersonalBestGhost.GapSeconds(race.ProgressMetres, race.Frame) : null;
        float? gapToRival = race.State == RaceState.Racing ? race.FriendGhost.GapSeconds(race.ProgressMetres, race.Frame) : null;

        if (toast != null && DateTime.UtcNow > toastUntil) toast = null;

        // Only redraw the HTML HUD when something on it changes. The timer and speed change
        // every frame, so game.js writes those two numbers itself; that keeps each frame cheap.
        var hud = (race.State, CountdownText, race.SplitsReached, ShowSplit, race.ShowGhosts,
                   race.LapInvalid, ShowInvalidWarning, race.BestFrames, toast, race.FriendGhost.Label);
        if (!hud.Equals(lastHud))
        {
            lastHud = hud;
            StateHasChanged();
        }

        double[] o = frameOut;
        o[0] = position.X; o[1] = position.Z; o[2] = yaw;              // kart
        o[3] = race.Kart.SpeedKmh;
        o[4] = motion.Steer;                                             // steering wheel -1..1 (front wheels, body roll)
        o[5] = motion.AtGripLimit ? 1 : 0;                               // tyres at the limit (sliding wide): squeal smoke
        o[6] = race.Kart.LastImpactSpeed;
        o[7] = showPb ? 1 : 0; o[8] = px; o[9] = pz; o[10] = pyaw;      // personal best ghost
        o[11] = showFriend ? 1 : 0; o[12] = fx; o[13] = fz; o[14] = fyaw; // friend ghost
        o[15] = (int)race.State;
        o[16] = race.State == RaceState.Countdown ? 1 : 0;              // snap camera
        o[17] = race.State == RaceState.Finished ? race.LastFrames : race.Frame; // timer
        o[18] = race.Kart.BeyondTrackLimits ? 1 : 0;                    // off the track right now
        o[19] = motion.LateralSpeed;                                     // sliding sideways (m/s): skid marks, smoke
        o[20] = race.Kart.InRunOff ? 1 : 0;                              // on grass/gravel: dust
        o[21] = gapToBest ?? double.NaN;                                 // live gap to your best (s), NaN = none
        o[22] = gapToRival ?? double.NaN;                                // live gap to the rival ghost (s)
        o[23] = daily.Kart.MaxSpeed * 3.6;                               // top speed (km/h), for speed effects
        return o;
    }

    // ---------- Race events ----------

    void OnLapFinished(string ghost, bool personalBest)
    {
        // Upload new bests, and the first lap of a visit if the server doesn't have one yet.
        // Laps deleted for track limits are never uploaded.
        if (Online.Status != OnlineStatus.Ready || race.LapInvalid) return;
        if (!personalBest && submittedOnce) return;
        submittedOnce = true;
        string toSend = personalBest ? ghost : race.StoredBestGhost() ?? ghost;
        _ = Online.SubmitLapAsync(toSend);
    }

    void OnOnlineChanged()
    {
        _ = PickFriendGhostAsync();
        InvokeAsync(StateHasChanged);
    }

    /// <summary>
    /// Whose ghost to race: preferably a friend who is a little faster than you,
    /// otherwise the player just ahead of you on the world board.
    /// </summary>
    async Task PickFriendGhostAsync()
    {
        var candidates = Online.GroupBoards.Values
            .SelectMany(b => b.Entries ?? [])
            .Where(e => !e.IsMe && e.RunId > 0)
            .ToList();
        if (candidates.Count == 0)
            candidates = (Online.GlobalBoard?.Entries ?? []).Where(e => !e.IsMe && e.RunId > 0).ToList();
        if (candidates.Count == 0) return;

        LeaderboardEntry? pick = race.BestFrames > 0
            ? candidates.Where(e => e.Frames < race.BestFrames).OrderByDescending(e => e.Frames).FirstOrDefault()
            : null;
        pick ??= candidates.OrderBy(e => e.Frames).First();

        if (pick.RunId == friendGhostRunId) return;
        friendGhostRunId = pick.RunId;

        var ghost = await Online.FetchGhostAsync(pick.RunId);
        if (ghost != null && ghost.Ghost.Length > 0)
            race.SetRival(GhostCodec.FromBase64(ghost.Ghost), ghost.PlayerName, ghost.Frames);
    }

    // ---------- Buttons ----------

    bool NameIsValid => nameInput.Trim().Length is >= 2 and <= 16;

    async Task SubmitName()
    {
        if (NameIsValid && !Online.Busy) await Online.RegisterAsync(nameInput.Trim());
    }

    async Task NameKeyDown(KeyboardEventArgs e)
    {
        if (e.Key == "Enter") await SubmitName();
    }

    internal async Task CreateGroup()
    {
        string name = groupNameInput.Trim();
        if (name.Length < 2) return;
        var group = await Online.CreateGroupAsync(name);
        if (group != null)
        {
            groupNameInput = "";
            boardTab = group.Code;
            await CopyInvite(group.Code);
        }
    }

    internal async Task CopyInvite(string code)
    {
        await CopyText(InviteLink(code));
        ShowToast("Invite link copied! Send it to your friends.");
    }

    async Task CopyResult()
    {
        string text = $"Daily Kart Cup #{daily.DayNumber} 🏁 {DailyChallenge.FormatTime(race.BestFrames)}";
        if (Online.LastSubmit is { } s) text += $" · #{s.Rank} of {s.TotalPlayers}";
        text += $"\n{BaseUrl()}";
        await CopyText(text);
        ShowToast("Result copied!");
    }

    async Task CopyText(string text)
    {
        if (module != null) await module.InvokeVoidAsync("copyText", text);
    }

    void ShowToast(string message)
    {
        toast = message;
        toastUntil = DateTime.UtcNow.AddSeconds(3);
    }

    string BaseUrl() => Navigation.BaseUri.TrimEnd('/');
    string InviteLink(string code) => $"{BaseUrl()}/?group={code}";

    /// <summary>Read ?group=ABC123 from the page address.</summary>
    string? ReadInviteCode()
    {
        var uri = new Uri(Navigation.Uri);
        foreach (string part in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] kv = part.Split('=', 2);
            if (kv.Length == 2 && kv[0] == "group" && kv[1].Length > 0) return Uri.UnescapeDataString(kv[1]).ToUpperInvariant();
        }
        return null;
    }

    // ---------- HUD helpers ----------

    static string Stars(int n) => new string('★', n) + new string('☆', 5 - n);

    static readonly string[] MedalNames = ["", "Bronze", "Silver", "Gold"];
    static readonly string[] MedalIcons = ["", "🥉", "🥈", "🥇"];

    /// <summary>The next medal to aim for, and how far away it is, e.g. "Gold: 0.412 s to go".</summary>
    string? NextMedalText()
    {
        int medal = race.Medals.MedalFor(race.BestFrames);
        if (medal == 3) return null;
        int target = medal switch { 2 => race.Medals.GoldFrames, 1 => race.Medals.SilverFrames, _ => race.Medals.BronzeFrames };
        return $"{MedalIcons[medal + 1]} {MedalNames[medal + 1]} is {DailyChallenge.FormatTime(target)}: " +
               $"{DailyChallenge.FramesToSeconds(race.BestFrames - target):0.000} s to go";
    }

    string Timer => DailyChallenge.FormatTime(race.State == RaceState.Finished ? race.LastFrames : race.Frame);

    /// <summary>Flash the warning for a few seconds after the lap is invalidated.</summary>
    bool ShowInvalidWarning => race.LapInvalid && race.State == RaceState.Racing &&
                               race.Frame - race.InvalidAtFrame < 3 * DailyChallenge.StepsPerSecond;

    bool ShowSplit => race.State == RaceState.Racing && race.LastSectorIndex >= 0 &&
                      race.Frame - race.LastSplitFrame < 3 * DailyChallenge.StepsPerSecond;

    static string RatingClass(SectorRating r) => r switch
    {
        SectorRating.Best => "purple",
        SectorRating.Faster => "faster",
        SectorRating.Slower => "slower",
        _ => "",
    };

    static string Gap(float seconds) => (seconds <= 0 ? "-" : "+") + Math.Abs(seconds).ToString("0.000");

    static string Sector(int frames) => frames > 0 ? DailyChallenge.FramesToSeconds(frames).ToString("0.000") : "-";

    /// <summary>3-2-1 before the first lap, "Ready" before a restart, then "GO!" for a moment.</summary>
    string? CountdownText
    {
        get
        {
            if (race.State == RaceState.Racing) return race.Frame < 40 ? "GO!" : null;
            if (race.State != RaceState.Countdown) return null;
            if (race.Attempts > 0) return "Ready";
            float t = race.CountdownLeft;
            return t > 1.6f ? "3" : t > 0.8f ? "2" : "1";
        }
    }

    internal LeaderboardResponse? CurrentBoard =>
        boardTab == "world" ? Online.GlobalBoard : Online.GroupBoards.GetValueOrDefault(boardTab);

    public async ValueTask DisposeAsync()
    {
        if (GameInterop.Current == this) GameInterop.Current = null;
        Online.Changed -= OnOnlineChanged;
        if (module != null)
        {
            try
            {
                await module.InvokeVoidAsync("stop");
                await module.DisposeAsync();
            }
            catch (JSDisconnectedException) { }
        }
        self?.Dispose();
    }
}
