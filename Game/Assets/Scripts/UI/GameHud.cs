using System.Linq;
using DailyKartCup.Core;
using DailyKartCup.Kart;
using DailyKartCup.Online;
using DailyKartCup.Race;
using UnityEngine;

namespace DailyKartCup.UI
{
    /// <summary>
    /// All on-screen UI, drawn with Unity's immediate-mode GUI (OnGUI).
    ///
    /// IMGUI isn't pretty, but it needs no prefabs, canvases or scene setup, so the
    /// whole game can be built from code while we focus on gameplay. Swapping this
    /// for UI Toolkit later only touches this file, because it only *reads* from
    /// RaceManager and OnlineService.
    /// </summary>
    public class GameHud : MonoBehaviour
    {
        const float ReferenceHeight = 1080f;

        RaceManager race;
        OnlineService online;
        Minimap minimap;
        Texture2D white;

        string nameInput = "";
        string toast;
        float toastUntil;
        int boardTab; // 0 = global, 1.. = groups

        GUIStyle label, big, huge, small, panel, button, header, textField;

        public void Setup(RaceManager raceManager, OnlineService onlineService)
        {
            race = raceManager;
            online = onlineService;
            minimap = new Minimap(race.Daily.Track);
            white = Texture2D.whiteTexture;
            nameInput = LocalSave.PlayerName;
        }

        void OnGUI()
        {
            if (race == null) return;
            EnsureStyles();

            // Scale everything as if the screen were 1080 pixels tall.
            float s = Screen.height / ReferenceHeight;
            GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1f));
            float width = Screen.width / s;

            DrawDayInfo();
            DrawTimer(width);
            DrawMinimap(width);
            DrawOnlineBadge(width);
            DrawHints();

            if (race.State == RaceState.Countdown) DrawCountdown(width);
            if (race.State == RaceState.Finished) DrawResults(width);

            bool askingName = online.Status == OnlineStatus.NeedsName;
            KartInput.TypingInUi = askingName;
            if (askingName) DrawNameEntry(width);

            DrawToast(width);
        }

        // ---------- Always visible ----------

        void DrawDayInfo()
        {
            var d = race.Daily;
            GUI.Box(new Rect(20, 20, 420, 150), GUIContent.none, panel);
            GUI.Label(new Rect(36, 28, 400, 40), $"Daily Kart Cup #{d.DayNumber}", header);
            GUI.Label(new Rect(36, 68, 400, 30), $"{d.TrackName} · {d.Track.Length:0} m", label);
            GUI.Label(new Rect(36, 98, 400, 30), $"Kart: {d.KartName}", label);
            var r = d.Ratings;
            GUI.Label(new Rect(36, 128, 400, 30),
                $"Speed {Stars(r.Speed)}  Accel {Stars(r.Acceleration)}  Grip {Stars(r.Grip)}  Drift {Stars(r.Drift)}", small);
        }

        void DrawTimer(float width)
        {
            int frames = race.State == RaceState.Finished ? race.LastFrames : race.Frame;
            GUI.Label(new Rect(width / 2 - 200, 20, 400, 70), DailyChallenge.FormatTime(frames), huge);

            string sub = race.BestFrames > 0 ? "Best " + DailyChallenge.FormatTime(race.BestFrames) : "No time yet today";
            sub += $"   ·   CP {Mathf.Min(race.SplitsReached, race.CheckpointCount)}/{race.CheckpointCount}";
            GUI.Label(new Rect(width / 2 - 200, 92, 400, 30), sub, Centered(label));

            // Split compared with your best, shown for 2.5 seconds after each checkpoint.
            if (race.HasSplitDelta && Time.time - race.LastSplitTime < 2.5f)
            {
                float delta = race.LastSplitDeltaSeconds;
                var style = Centered(big);
                GUI.color = delta <= 0f ? new Color(0.4f, 1f, 0.4f) : new Color(1f, 0.45f, 0.4f);
                GUI.Label(new Rect(width / 2 - 200, 125, 400, 50), (delta <= 0f ? "-" : "+") + Mathf.Abs(delta).ToString("0.000"), style);
                GUI.color = Color.white;
            }

            GUI.Label(new Rect(width / 2 - 200, 990, 400, 50), $"{race.Kart.SpeedKmh:0} km/h", Centered(big));
        }

        void DrawMinimap(float width)
        {
            float size = minimap.Size;
            var area = new Rect(width - size - 20, 1080 - size - 20, size, size);
            GUI.Box(area, GUIContent.none, panel);
            GUI.DrawTexture(area, minimap.Texture);

            if (race.ShowGhosts)
            {
                DrawDot(area, race.PersonalBestGhost, World.KartVisual.PersonalBestGhostColor);
                DrawDot(area, race.FriendGhost, World.KartVisual.FriendGhostColor);
            }
            Vector3 p = race.Kart.transform.position;
            DrawDot(area, new Vec2(p.x, p.z), World.KartVisual.PlayerColor, 10);
        }

        void DrawDot(Rect area, GhostPlayer ghost, Color color)
        {
            if (ghost == null || !ghost.gameObject.activeSelf) return;
            Vector3 p = ghost.transform.position;
            DrawDot(area, new Vec2(p.x, p.z), color, 8);
        }

        void DrawDot(Rect area, Vec2 world, Color color, float size)
        {
            Vector2 px = minimap.ToPixel(world);
            // Texture y goes up, GUI y goes down.
            var dot = new Rect(area.x + px.x - size / 2, area.y + area.height - px.y - size / 2, size, size);
            GUI.color = color;
            GUI.DrawTexture(dot, white);
            GUI.color = Color.white;
        }

        void DrawOnlineBadge(float width)
        {
            var area = new Rect(width - 320, 20, 300, 80);
            GUI.Box(area, GUIContent.none, panel);
            switch (online.Status)
            {
                case OnlineStatus.Ready:
                    GUI.Label(new Rect(area.x + 14, area.y + 8, 280, 30), LocalSave.PlayerName, label);
                    GUI.Label(new Rect(area.x + 14, area.y + 40, 280, 30),
                        online.Streak > 0 ? $"Streak: {online.Streak} day{(online.Streak == 1 ? "" : "s")}" : "Finish a lap to start a streak", small);
                    break;
                case OnlineStatus.Connecting:
                    // A free server that went to sleep needs up to a minute to wake up.
                    string connecting = Time.realtimeSinceStartup > 6f ? "Waking up the server…" : "Connecting…";
                    GUI.Label(new Rect(area.x + 14, area.y + 22, 280, 30), connecting, label);
                    break;
                case OnlineStatus.NeedsName:
                    GUI.Label(new Rect(area.x + 14, area.y + 22, 280, 30), "Not signed in", label);
                    break;
                case OnlineStatus.Offline:
                    GUI.Label(new Rect(area.x + 14, area.y + 8, 280, 30), "Offline", label);
                    if (GUI.Button(new Rect(area.x + 14, area.y + 40, 160, 32), "Go online", button)) online.GoOnline();
                    break;
            }
        }

        void DrawHints()
        {
            GUI.Label(new Rect(20, 1040, 900, 30),
                "W/S throttle & brake · A/D steer · Space drift · R restart · G ghosts" +
                (race.ShowGhosts ? "" : " (hidden)"), small);
        }

        // ---------- Countdown ----------

        void DrawCountdown(float width)
        {
            int n = Mathf.CeilToInt(race.CountdownLeft / 0.4f);
            string text = n > 3 ? "Ready" : n.ToString();
            GUI.Label(new Rect(width / 2 - 300, 380, 600, 160), text, Centered(huge, 120));
        }

        // ---------- Results ----------

        void DrawResults(float width)
        {
            var area = new Rect(width / 2 - 330, 200, 660, 700);
            GUI.Box(area, GUIContent.none, panel);
            float x = area.x + 30, y = area.y + 20, w = area.width - 60;

            GUI.Label(new Rect(x, y, w, 60), "Finish!  " + DailyChallenge.FormatTime(race.LastFrames), Centered(big, 46));
            y += 64;

            string pbLine = race.LastWasPersonalBest
                ? "New personal best!"
                : $"+{DailyChallenge.FramesToSeconds(race.LastFrames - race.BestFrames):0.000} behind your best ({DailyChallenge.FormatTime(race.BestFrames)})";
            GUI.Label(new Rect(x, y, w, 34), pbLine, Centered(label));
            y += 40;

            string rankLine = RankLine();
            if (rankLine != null)
            {
                GUI.Label(new Rect(x, y, w, 34), rankLine, Centered(label));
                y += 40;
            }

            // Buttons
            float bw = (w - 20) / 3f;
            if (GUI.Button(new Rect(x, y, bw, 46), "Race again (R)", button)) race.Restart();
            if (GUI.Button(new Rect(x + bw + 10, y, bw, 46), "Copy result", button))
            {
                Clipboard.Copy(ShareText());
                ShowToast("Result copied. Paste it to your friends!");
            }
            GUI.enabled = online.Status == OnlineStatus.Ready && !online.Busy;
            if (GUI.Button(new Rect(x + (bw + 10) * 2, y, bw, 46), "Invite friends", button)) Invite();
            GUI.enabled = true;
            y += 62;

            DrawLeaderboard(new Rect(x, y, w, area.yMax - y - 20));
        }

        string RankLine()
        {
            if (online.Status != OnlineStatus.Ready) return online.Status == OnlineStatus.Offline ? "Offline: times are only saved on this device." : null;
            if (online.Busy) return "Submitting…";
            var me = online.GlobalBoard?.me;
            if (me == null || me.rank == 0) return online.LastError;
            int total = Mathf.Max(1, online.GlobalBoard.totalPlayers);
            float top = 100f * me.rank / total;
            return $"#{me.rank} of {total} today · top {Mathf.Max(1, Mathf.CeilToInt(top))}%";
        }

        void DrawLeaderboard(Rect area)
        {
            if (online.Status != OnlineStatus.Ready) return;

            // Tabs: Global + one per friend group.
            string[] tabs = new[] { "Everyone" }.Concat(online.Groups.Select(g => g.name)).ToArray();
            boardTab = Mathf.Clamp(boardTab, 0, tabs.Length - 1);
            boardTab = GUI.Toolbar(new Rect(area.x, area.y, area.width, 36), boardTab, tabs, button);

            LeaderboardResponse board = boardTab == 0
                ? online.GlobalBoard
                : online.GroupBoards.TryGetValue(online.Groups[boardTab - 1].code, out var b) ? b : null;

            float y = area.y + 46;
            if (board?.entries == null || board.entries.Length == 0)
            {
                GUI.Label(new Rect(area.x, y, area.width, 30), board == null ? "Loading…" : "No times yet. Be the first!", label);
                return;
            }

            foreach (var e in board.entries.Take(9))
            {
                DrawRow(new Rect(area.x, y, area.width, 30), e);
                y += 32;
            }
            if (board.me != null && board.me.rank > 0 && !board.entries.Take(9).Any(e => e.isMe))
            {
                GUI.Label(new Rect(area.x, y, area.width, 24), "…", label);
                DrawRow(new Rect(area.x, y + 24, area.width, 30), board.me);
            }

            if (boardTab > 0)
            {
                var group = online.Groups[boardTab - 1];
                GUI.Label(new Rect(area.x, area.yMax - 28, area.width, 28), $"{group.memberCount} members · invite code {group.code}", small);
            }
        }

        void DrawRow(Rect r, LeaderboardEntry e)
        {
            if (e.isMe) GUI.color = new Color(1f, 0.8f, 0.4f);
            GUI.Label(new Rect(r.x, r.y, 60, r.height), "#" + e.rank, label);
            GUI.Label(new Rect(r.x + 70, r.y, r.width - 250, r.height), e.playerName, label);
            GUI.Label(new Rect(r.xMax - 170, r.y, 170, r.height), DailyChallenge.FormatTime(e.frames), label);
            GUI.color = Color.white;
        }

        void Invite()
        {
            if (online.Groups.Count > 0)
            {
                CopyInvite(online.Groups[0]);
                return;
            }
            online.CreateGroup($"{LocalSave.PlayerName}'s crew", CopyInvite);
        }

        void CopyInvite(GroupInfo group)
        {
            Clipboard.Copy($"Race me in Daily Kart Cup! {online.InviteLink(group.code)}");
            ShowToast($"Invite link copied (code {group.code}). Send it to your friends!");
        }

        string ShareText()
        {
            var d = race.Daily;
            string text = $"Daily Kart Cup #{d.DayNumber} · {d.TrackName}\n⏱ {DailyChallenge.FormatTime(race.BestFrames)}";
            var me = online.GlobalBoard?.me;
            if (me != null && me.rank > 0 && online.GlobalBoard.totalPlayers > 0)
                text += $" · top {Mathf.Max(1, Mathf.CeilToInt(100f * me.rank / online.GlobalBoard.totalPlayers))}%";
            if (online.Streak > 1) text += $" · 🔥{online.Streak}";
            text += $"\n{SectorBar()}";
            return text;
        }

        /// <summary>
        /// One square per quarter of the lap (the quarters are equal length): green if
        /// you drove it at least as fast as your average quarter, yellow if slower.
        /// A spoiler-free way to show where your lap was strong.
        /// </summary>
        string SectorBar()
        {
            var splits = race.BestSplits;
            if (splits == null || splits.Length == 0) return "";
            float average = splits[splits.Length - 1] / (float)splits.Length;
            var bar = "";
            int previous = 0;
            foreach (int split in splits)
            {
                int sector = split - previous;
                previous = split;
                bar += sector <= average ? "🟩" : "🟨";
            }
            return bar;
        }

        // ---------- Name entry ----------

        void DrawNameEntry(float width)
        {
            var area = new Rect(width / 2 - 300, 320, 600, 300);
            GUI.Box(area, GUIContent.none, panel);
            GUI.Label(new Rect(area.x + 30, area.y + 20, 540, 50), "Pick a racing name", Centered(big));
            GUI.Label(new Rect(area.x + 30, area.y + 72, 540, 30), "It's shown on the leaderboard. No account or password needed.", Centered(small));

            GUI.SetNextControlName("name");
            nameInput = GUI.TextField(new Rect(area.x + 100, area.y + 115, 400, 46), nameInput ?? "", 16, textField);
            GUI.FocusControl("name");

            bool valid = !string.IsNullOrWhiteSpace(nameInput) && nameInput.Trim().Length >= 2;
            GUI.enabled = valid && !online.Busy;
            bool enter = Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Return;
            if (GUI.Button(new Rect(area.x + 100, area.y + 180, 190, 46), online.Busy ? "…" : "Let's race", button) || (enter && valid))
                online.Register(nameInput.Trim());
            GUI.enabled = true;
            if (GUI.Button(new Rect(area.x + 310, area.y + 180, 190, 46), "Play offline", button)) online.PlayOffline();

            if (!string.IsNullOrEmpty(online.LastError))
                GUI.Label(new Rect(area.x + 30, area.y + 240, 540, 30), online.LastError, Centered(small));
        }

        // ---------- Helpers ----------

        void ShowToast(string message)
        {
            toast = message;
            toastUntil = Time.time + 3f;
        }

        void DrawToast(float width)
        {
            if (toast == null || Time.time > toastUntil) return;
            var r = new Rect(width / 2 - 350, 930, 700, 50);
            GUI.Box(r, GUIContent.none, panel);
            GUI.Label(r, toast, Centered(label));
        }

        static string Stars(int n) => new string('●', n) + new string('○', 5 - n);

        GUIStyle Centered(GUIStyle s, int fontSize = 0)
        {
            var c = new GUIStyle(s) { alignment = TextAnchor.MiddleCenter };
            if (fontSize > 0) c.fontSize = fontSize;
            return c;
        }

        void EnsureStyles()
        {
            if (label != null) return;

            var shadowBg = new Texture2D(1, 1);
            shadowBg.SetPixel(0, 0, new Color(0f, 0f, 0f, 0.55f));
            shadowBg.Apply();

            label = new GUIStyle(GUI.skin.label) { fontSize = 24, normal = { textColor = Color.white } };
            small = new GUIStyle(label) { fontSize = 18 };
            header = new GUIStyle(label) { fontSize = 30, fontStyle = FontStyle.Bold };
            big = new GUIStyle(label) { fontSize = 40, fontStyle = FontStyle.Bold };
            huge = new GUIStyle(label) { fontSize = 64, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            panel = new GUIStyle(GUI.skin.box) { normal = { background = shadowBg } };
            button = new GUIStyle(GUI.skin.button) { fontSize = 22 };
            textField = new GUIStyle(GUI.skin.textField) { fontSize = 28, alignment = TextAnchor.MiddleCenter };
        }
    }
}
