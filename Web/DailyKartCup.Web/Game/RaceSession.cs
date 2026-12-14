using DailyKartCup.Core;
using DailyKartCup.Kart;

namespace DailyKartCup.Web.Game;

public enum RaceState
{
    Countdown,
    Racing,
    Finished,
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
    /// <summary>Race frame when the split was shown (to fade it out after a while).</summary>
    public int LastSplitFrame { get; private set; } = -1000;

    public bool ShowGhosts { get; private set; }
    public GhostPlayback PersonalBestGhost { get; } = new("Your best");
    public GhostPlayback FriendGhost { get; } = new("Friend");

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
        ShowGhosts = store.ShowGhosts;

        store.ForgetOtherDays(daily.DateKey);
        if (store.TryGetBest(daily.DateKey, out int frames, out int[] splits, out string ghost))
        {
            BestFrames = frames;
            BestSplits = splits;
            if (ghost.Length > 0) PersonalBestGhost.SetLap(GhostCodec.FromBase64(ghost));
        }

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
        recording.Clear();
        Attempts++;
        RecordStep(); // frame 0 = standing on the start line
    }

    void RecordStep()
    {
        // Rounded exactly like the upload, so our finish frame matches the server's.
        var sample = GhostCodec.Round(new GhostSample(Kart.Position.X, Kart.Position.Z, Kart.Motion.Yaw));
        recording.Add(sample);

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
        if (index < 0 || index >= BestSplits.Length) return;
        LastSplitDeltaSeconds = DailyChallenge.FramesToSeconds(tracker.SplitFrames[index] - BestSplits[index]);
        LastSplitFrame = tracker.Frame;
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

        string ghost = GhostCodec.ToBase64(recording);
        if (LastWasPersonalBest)
        {
            BestFrames = LastFrames;
            BestSplits = (int[])tracker.SplitFrames.Clone();
            store.SaveBest(Daily.DateKey, BestFrames, BestSplits, ghost);
            PersonalBestGhost.SetLap([.. recording]);
        }
        LapFinished?.Invoke(ghost, LastWasPersonalBest);
    }
}
