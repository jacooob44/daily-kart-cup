using System.Collections.Generic;
using System.Linq;
using DailyKartCup.Core;
using DailyKartCup.Kart;
using DailyKartCup.Online;
using DailyKartCup.World;
using UnityEngine;

namespace DailyKartCup.Race
{
    public enum RaceState
    {
        Countdown,
        Racing,
        Finished,
    }

    /// <summary>
    /// Runs one attempt at today's lap: countdown, recording, checkpoints,
    /// finish, personal best, ghosts and submitting to the server.
    ///
    /// Runs after KartController each physics step (DefaultExecutionOrder), so it
    /// records the same positions the server will later check.
    /// </summary>
    [DefaultExecutionOrder(100)]
    public class RaceManager : MonoBehaviour
    {
        const float FirstCountdown = 2.4f;
        const float RestartCountdown = 1.2f;

        public DailyChallenge Daily { get; private set; }
        public KartController Kart { get; private set; }
        public OnlineService Online { get; private set; }

        public RaceState State { get; private set; } = RaceState.Countdown;
        public float CountdownLeft { get; private set; }
        public int Attempts { get; private set; }

        /// <summary>Frames since GO (the race clock).</summary>
        public int Frame => tracker != null && State != RaceState.Countdown ? Mathf.Max(0, tracker.Frame) : 0;
        public int SplitsReached => tracker?.SplitsReached ?? 0;
        public int CheckpointCount => Daily.Track.Gates.Length;

        public int BestFrames { get; private set; }
        public int[] BestSplits { get; private set; } = new int[0];
        public int LastFrames { get; private set; }
        public bool LastWasPersonalBest { get; private set; }

        /// <summary>Most recent checkpoint compared with your best: negative = faster.</summary>
        public float LastSplitDeltaSeconds { get; private set; }
        public bool HasSplitDelta { get; private set; }
        public float LastSplitTime { get; private set; } = -100f;

        public bool ShowGhosts { get; private set; }
        public GhostPlayer PersonalBestGhost { get; private set; }
        public GhostPlayer FriendGhost { get; private set; }

        readonly List<GhostSample> recording = new List<GhostSample>(4096);
        LapTracker tracker;
        long friendGhostRunId;

        public void Setup(DailyChallenge daily, KartController kart, OnlineService online)
        {
            Daily = daily;
            Kart = kart;
            Online = online;
            ShowGhosts = LocalSave.ShowGhosts;

            PersonalBestGhost = GhostPlayer.Create("Your best", KartVisual.PersonalBestGhostColor);
            FriendGhost = GhostPlayer.Create("Friend", KartVisual.FriendGhostColor);

            LocalSave.ForgetOtherDays(daily.DateKey);
            if (LocalSave.TryGetBest(daily.DateKey, out int frames, out int[] splits, out string ghost))
            {
                BestFrames = frames;
                BestSplits = splits;
                if (!string.IsNullOrEmpty(ghost)) PersonalBestGhost.SetLap(GhostCodec.FromBase64(ghost));
            }

            Online.LeaderboardsChanged += PickFriendGhost;
            BeginCountdown(FirstCountdown);
        }

        void Update()
        {
            if (Kart == null) return;

            if (Kart.Input.RestartPressed) Restart();
            if (Kart.Input.ToggleGhostsPressed)
            {
                ShowGhosts = !ShowGhosts;
                LocalSave.ShowGhosts = ShowGhosts;
            }

            // Ghosts move every rendered frame, smoothly between physics steps.
            float ghostFrame = 0f;
            if (State == RaceState.Racing)
                ghostFrame = Frame + (Time.time - Time.fixedTime) / Time.fixedDeltaTime;
            else if (State == RaceState.Finished)
                ghostFrame = LastFrames;

            PersonalBestGhost.ShowAt(ghostFrame, ShowGhosts);
            FriendGhost.ShowAt(ghostFrame, ShowGhosts);
        }

        void FixedUpdate()
        {
            if (Kart == null) return;

            switch (State)
            {
                case RaceState.Countdown:
                    CountdownLeft -= Time.fixedDeltaTime;
                    if (CountdownLeft <= 0f) Go();
                    break;

                case RaceState.Racing:
                    RecordStep();
                    break;
            }
        }

        void BeginCountdown(float seconds)
        {
            State = RaceState.Countdown;
            CountdownLeft = seconds;
            Kart.Frozen = true;
            Kart.AcceptInput = true;
            HasSplitDelta = false;
        }

        void Go()
        {
            State = RaceState.Racing;
            Kart.Frozen = false;
            tracker = new LapTracker(Daily.Track);
            recording.Clear();
            Attempts++;
            RecordStep(); // frame 0 = standing on the start line
        }

        void RecordStep()
        {
            Vector3 p = Kart.Body.position;
            // Rounded exactly like the upload, so our finish frame matches the server's.
            var sample = GhostCodec.Round(new GhostSample(p.x, p.z, Kart.Body.rotation.eulerAngles.y));
            recording.Add(sample);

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
            HasSplitDelta = true;
            LastSplitTime = Time.time;
        }

        void Finish()
        {
            State = RaceState.Finished;
            Kart.AcceptInput = false; // roll to a stop
            LastFrames = tracker.FinishFrame;
            LastWasPersonalBest = BestFrames == 0 || LastFrames < BestFrames;

            string ghost = GhostCodec.ToBase64(recording);
            bool notOnServerYet = Online.LastSubmit == null;

            if (LastWasPersonalBest)
            {
                BestFrames = LastFrames;
                BestSplits = (int[])tracker.SplitFrames.Clone();
                LocalSave.SaveBest(Daily.DateKey, BestFrames, BestSplits, ghost);
                PersonalBestGhost.SetLap(new List<GhostSample>(recording));
            }

            if (Online.Status == OnlineStatus.Ready && (LastWasPersonalBest || notOnServerYet))
            {
                // If this lap isn't our best, upload the stored best instead.
                string toSend = LastWasPersonalBest ? ghost : StoredBestGhost() ?? ghost;
                Online.SubmitLap(toSend, null);
            }
        }

        string StoredBestGhost() =>
            LocalSave.TryGetBest(Daily.DateKey, out _, out _, out string g) && !string.IsNullOrEmpty(g) ? g : null;

        public void Restart()
        {
            Kart.Restart();
            BeginCountdown(RestartCountdown);
        }

        /// <summary>
        /// Choose whose ghost to race: preferably a friend who is a little faster than you,
        /// otherwise the player just ahead of you on the global board.
        /// </summary>
        void PickFriendGhost()
        {
            var candidates = Online.GroupBoards.Values
                .Where(b => b.entries != null)
                .SelectMany(b => b.entries)
                .Where(e => !e.isMe && e.runId > 0)
                .ToList();

            if (candidates.Count == 0 && Online.GlobalBoard?.entries != null)
                candidates = Online.GlobalBoard.entries.Where(e => !e.isMe && e.runId > 0).ToList();

            if (candidates.Count == 0) return;

            // The closest rival who is faster than you, or the fastest one if nobody is.
            LeaderboardEntry pick = BestFrames > 0
                ? candidates.Where(e => e.frames < BestFrames).OrderByDescending(e => e.frames).FirstOrDefault()
                : null;
            pick = pick ?? candidates.OrderBy(e => e.frames).First();

            if (pick.runId == friendGhostRunId) return;
            friendGhostRunId = pick.runId;

            Online.FetchGhost(pick.runId, response =>
            {
                if (string.IsNullOrEmpty(response.ghost)) return;
                FriendGhost.SetLap(GhostCodec.FromBase64(response.ghost), response.playerName);
            });
        }
    }
}
