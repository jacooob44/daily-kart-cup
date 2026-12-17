using DailyKartCup.Core;
using DailyKartCup.Kart;

namespace DailyKartCup.Web.Game;

public enum RaceState
{
    Countdown,
    Racing,
    Finished,
}

/// <summary>How a sector compares, like the colours on an F1 timing screen.</summary>
public enum SectorRating
{
    /// <summary>No earlier time to compare with.</summary>
    None,
    /// <summary>Your fastest ever time through this sector today (purple).</summary>
    Best,
    /// <summary>Faster than in your personal-best lap (green).</summary>
    Faster,
    /// <summary>Slower than in your personal-best lap (yellow).</summary>
    Slower,
}

/// <summary>
/// One attempt at today's lap: countdown, recording, checkpoints, finish, personal best
/// and ghosts. Pure C#, no browser code: the page calls <see cref="Step"/> 60 times a
/// second and draws whatever state this class is in.
/// </summary>
public sealed class RaceSession
{
    const int FirstCountdownSteps = (int)(2.4f * DailyChallenge.StepsPerSecond);
    const int RestartCountdownSteps = (int)(1.2f * DailyChallenge.StepsPerSecond);

    readonly LocalStore store;
    readonly List<GhostSample> recording = new(4096);
    readonly LapProgress progress;
    LapTracker tracker;
    int countdownSteps;

    public DailyChallenge Daily { get; }
    public KartBody Kart { get; }

    public RaceState State { get; private set; } = RaceState.Countdown;
    public float CountdownLeft => countdownSteps * DailyChallenge.StepSeconds;
    public int Attempts { get; private set; }

    /// <summary>Steps since GO: the race clock.</summary>
    public int Frame => State == RaceState.Countdown ? 0 : Math.Max(0, tracker.Frame);
    public int SplitsReached => tracker.SplitsReached;
    public int CheckpointCount => Daily.Track.Gates.Length;

    public int BestFrames { get; private set; }
    public int[] BestSplits { get; private set; } = [];

    /// <summary>
    /// Your fastest time through each sector today, from any lap. Added up they make your
    /// "ideal lap": what you could do if you strung your best bits together.
    /// </summary>
    public int[] BestSectors { get; private set; } = [];
    public int IdealFrames => BestSectors.Length == CheckpointCount && BestSectors.All(f => f > 0) ? BestSectors.Sum() : 0;

    /// <summary>Sector times of the lap being driven (or just finished), and how each compares.</summary>
    public int[] SectorFrames { get; } 
    public SectorRating[] SectorRatings { get; }

    /// <summary>Metres round the lap (for the live gap to the ghosts).</summary>
    public float ProgressMetres => progress.Metres;
    public int LastFrames { get; private set; }
    public bool LastWasPersonalBest { get; private set; }

    /// <summary>
    /// Track limits, like F1: once all four wheels go past the white line, this lap doesn't
    /// count. You can keep driving, but the time isn't saved or sent to the leaderboard.
    /// </summary>
    public bool LapInvalid { get; private set; }

    /// <summary>Race frame when the lap became invalid (for the warning flash).</summary>
    public int InvalidAtFrame { get; private set; }

    /// <summary>Latest checkpoint compared with your best: negative = faster.</summary>
    public float LastSplitDeltaSeconds { get; private set; }
    /// <summary>Which sector was just completed (0-based) and how it went.</summary>
    public int LastSectorIndex { get; private set; } = -1;
    public bool HasSplitDelta { get; private set; }
    /// <summary>Race frame when the split was shown (to fade it out after a while).</summary>
    public int LastSplitFrame { get; private set; } = -1000;

    public bool ShowGhosts { get; private set; }
    public GhostPlayback PersonalBestGhost { get; }
    public GhostPlayback FriendGhost { get; }

    /// <summary>Bronze, silver and gold times for today, set by a robot driving the real physics.</summary>
    public Medals Medals { get; }

    /// <summary>Watches every corner: braking point, target speed, and how you did.</summary>
    public CornerCoach Coach { get; }

    /// <summary>The verdict for every corner of the lap being driven (or just finished).</summary>
    public List<CornerResult> CornerResults { get; } = new();

    /// <summary>Race frame when the latest corner verdict came in (to fade it out).</summary>
    public int LastCornerFrame { get; private set; } = -1000;

    /// <summary>True while the rival ghost is the gold robot (nobody to race yet).</summary>
    public bool RivalIsGold { get; private set; }

    /// <summary>Pose before the latest step, so the picture can be smoothed between steps.</summary>
    public Vec2 PreviousPosition { get; private set; }
    public float PreviousYaw { get; private set; }

    /// <summary>Raised when a lap is finished, with the recording to upload.</summary>
    public event Action<string, bool>? LapFinished;

    public RaceSession(DailyChallenge daily, LocalStore store)
    {
        Daily = daily;
        this.store = store;
        Kart = new KartBody(daily.Track);
        tracker = new LapTracker(daily.Track);
        progress = new LapProgress(daily.Track);
        PersonalBestGhost = new GhostPlayback("Your best", daily.Track);
        FriendGhost = new GhostPlayback("Rival", daily.Track);
        Medals = new Medals(daily.Track, daily.Kart);
        Coach = new CornerCoach(daily.Track, daily.Kart);
        UseGoldAsRival();
        SectorFrames = new int[CheckpointCount];
        SectorRatings = new SectorRating[CheckpointCount];
        ShowGhosts = store.ShowGhosts;

        store.ForgetOtherDays(daily.DateKey);
        if (store.TryGetBest(daily.DateKey, out int frames, out int[] splits, out string ghost))
        {
            BestFrames = frames;
            BestSplits = splits;
            if (ghost.Length > 0) PersonalBestGhost.SetLap(GhostCodec.FromBase64(ghost), frames: frames);
        }
        BestSectors = store.GetBestSectors(daily.DateKey, CheckpointCount);
        if (BestSectors.Length != CheckpointCount && BestSplits.Length == CheckpointCount)
            BestSectors = SectorsFromSplits(BestSplits);

        BeginCountdown(FirstCountdownSteps);
    }

    /// <summary>One physics step (1/60 s).</summary>
    public void Step(KartInputFrame input)
    {
        PreviousPosition = Kart.Position;
        PreviousYaw = Kart.Motion.Yaw;

        switch (State)
        {
            case RaceState.Countdown:
                if (--countdownSteps <= 0) Go();
                break;

            case RaceState.Racing:
                Kart.Step(input, Daily.Kart, DailyChallenge.StepSeconds);
                RecordStep();
                break;

            case RaceState.Finished:
                // Roll to a stop with no input.
                Kart.Step(default, Daily.Kart, DailyChallenge.StepSeconds);
                break;
        }
    }

    public void Restart()
    {
        Kart.Reset();
        PreviousPosition = Kart.Position;
        PreviousYaw = Kart.Motion.Yaw;
        BeginCountdown(RestartCountdownSteps);
    }

    /// <summary>Race the gold robot until a real player's ghost turns up.</summary>
    public void UseGoldAsRival()
    {
        FriendGhost.SetLap(Medals.GoldLap, "Gold", Medals.GoldFrames);
        RivalIsGold = true;
    }

    public void SetRival(List<GhostSample> lap, string name, int frames)
    {
        FriendGhost.SetLap(lap, name, frames);
        RivalIsGold = false;
    }

    public void ToggleGhosts()
    {
        ShowGhosts = !ShowGhosts;
        store.ShowGhosts = ShowGhosts;
    }

    /// <summary>The best lap stored on this device, for re-uploading if needed.</summary>
    public string? StoredBestGhost() =>
        store.TryGetBest(Daily.DateKey, out _, out _, out string g) && g.Length > 0 ? g : null;

    void BeginCountdown(int steps)
    {
        State = RaceState.Countdown;
        countdownSteps = steps;
        LastSplitFrame = -1000;
    }

    void Go()
    {
        State = RaceState.Racing;
        LapInvalid = false;
        tracker = new LapTracker(Daily.Track);
        progress.Reset();
        Coach.Reset();
        CornerResults.Clear();
        LastCornerFrame = -1000;
        Array.Clear(SectorFrames);
        Array.Clear(SectorRatings);
        LastSectorIndex = -1;
        recording.Clear();
        Attempts++;
        RecordStep(); // frame 0 = standing on the start line
    }

    void RecordStep()
    {
        // Rounded exactly like the upload, so our finish frame matches the server's.
        var sample = GhostCodec.Round(new GhostSample(Kart.Position.X, Kart.Position.Z, Kart.Motion.Yaw));
        recording.Add(sample);
        progress.Step(sample.Position);

        int verdicts = Coach.ResultCount;
        Coach.Step(progress.Metres, Kart.Motion.ForwardSpeed, Kart.BeyondTrackLimits);
        if (Coach.ResultCount != verdicts && Coach.LastResult is { } result)
        {
            CornerResults.Add(result);
            LastCornerFrame = tracker.Frame;
        }

        if (!LapInvalid && Kart.BeyondTrackLimits)
        {
            LapInvalid = true;
            InvalidAtFrame = tracker.Frame + 1;
        }

        switch (tracker.Step(sample.Position))
        {
            case LapEvent.Checkpoint:
                ShowSplitDelta(tracker.SplitsReached - 1);
                break;
            case LapEvent.Finished:
                ShowSplitDelta(tracker.SplitsReached - 1);
                Finish();
                break;
        }

        // Way too long (stuck or wandering): start again rather than record forever.
        if (State == RaceState.Racing && recording.Count >= GhostCodec.MaxSamples) Restart();
    }

    void ShowSplitDelta(int index)
    {
        if (index < 0 || index >= CheckpointCount) return;

        // This sector's time, and how it compares (F1 colours).
        int sector = tracker.SplitFrames[index] - (index > 0 ? tracker.SplitFrames[index - 1] : 0);
        SectorFrames[index] = sector;
        int bestEver = index < BestSectors.Length ? BestSectors[index] : 0;
        int inPb = BestSplits.Length == CheckpointCount ? SectorsFromSplits(BestSplits)[index] : 0;
        SectorRatings[index] = LapInvalid ? SectorRating.None
            : bestEver == 0 || sector < bestEver ? SectorRating.Best
            : inPb > 0 && sector < inPb ? SectorRating.Faster
            : SectorRating.Slower;
        LastSectorIndex = index;

        HasSplitDelta = index < BestSplits.Length;
        if (HasSplitDelta) LastSplitDeltaSeconds = DailyChallenge.FramesToSeconds(tracker.SplitFrames[index] - BestSplits[index]);
        LastSplitFrame = tracker.Frame;
    }

    static int[] SectorsFromSplits(int[] splits)
    {
        var sectors = new int[splits.Length];
        for (int i = 0; i < splits.Length; i++) sectors[i] = splits[i] - (i > 0 ? splits[i - 1] : 0);
        return sectors;
    }

    void Finish()
    {
        State = RaceState.Finished;
        LastFrames = tracker.FinishFrame;
        if (LapInvalid)
        {
            // Deleted for track limits: nothing is saved or uploaded.
            LastWasPersonalBest = false;
            return;
        }
        LastWasPersonalBest = BestFrames == 0 || LastFrames < BestFrames;

        // Remember the fastest time through each sector, from any valid lap.
        var best = BestSectors.Length == CheckpointCount ? (int[])BestSectors.Clone() : new int[CheckpointCount];
        for (int i = 0; i < CheckpointCount; i++)
            if (best[i] == 0 || SectorFrames[i] < best[i]) best[i] = SectorFrames[i];
        BestSectors = best;
        store.SaveBestSectors(Daily.DateKey, BestSectors);

        string ghost = GhostCodec.ToBase64(recording);
        if (LastWasPersonalBest)
        {
            BestFrames = LastFrames;
            BestSplits = (int[])tracker.SplitFrames.Clone();
            store.SaveBest(Daily.DateKey, BestFrames, BestSplits, ghost);
            PersonalBestGhost.SetLap([.. recording], frames: LastFrames);
        }
        LapFinished?.Invoke(ghost, LastWasPersonalBest);
    }
}
