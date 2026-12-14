using System;
using System.Collections.Generic;
using System.Linq;
using DailyKartCup.Race;
using UnityEngine;

namespace DailyKartCup.Online
{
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
    /// Everything online: who you are, submitting laps, leaderboards, friend groups
    /// and downloading friends' ghosts. The rest of the game only talks to this
    /// class, never to the HTTP client directly.
    ///
    /// Friends work by invite link: a group has a short code, and opening the
    /// game with ?group=CODE in the URL joins it. No passwords or e-mails needed.
    /// </summary>
    public class OnlineService : MonoBehaviour
    {
        [Tooltip("Where the ASP.NET Core API runs. The default matches `dotnet run` in Api/.")]
        public string apiBaseUrl = "http://localhost:5080";

        [Tooltip("Public address of the game, used in invite links. Empty = use the page's own address (WebGL).")]
        public string publicGameUrl = "";

        public OnlineStatus Status { get; private set; } = OnlineStatus.Connecting;
        public string LastError { get; private set; }
        public int Streak { get; private set; }
        public List<GroupInfo> Groups { get; } = new List<GroupInfo>();
        public LeaderboardResponse GlobalBoard { get; private set; }
        public Dictionary<string, LeaderboardResponse> GroupBoards { get; } = new Dictionary<string, LeaderboardResponse>();
        public SubmitRunResponse LastSubmit { get; private set; }
        public bool Busy { get; private set; }

        /// <summary>Raised whenever leaderboards change, so the game can pick a friend ghost.</summary>
        public event Action LeaderboardsChanged;

        ApiClient api;
        string dateKey;
        string pendingInviteCode;

        public void Init(string todayKey)
        {
            dateKey = todayKey;
            api = new ApiClient(this, apiBaseUrl) { Token = LocalSave.Token };
            pendingInviteCode = ReadInviteCodeFromUrl();

            if (LocalSave.IsRegistered)
            {
                LoadMe();
            }
            else
            {
                // Is the server there at all? Decides between "enter your name" and "offline".
                api.Get<HealthResponse>("/health",
                    _ => Status = LocalSave.ChoseOffline && pendingInviteCode == null ? OnlineStatus.Offline : OnlineStatus.NeedsName,
                    GoOffline);
            }
        }

        // ---------- Player ----------

        public void Register(string name)
        {
            Busy = true;
            api.Post<RegisterResponse>("/api/players", new RegisterRequest { name = name }, response =>
            {
                Busy = false;
                LocalSave.PlayerId = response.playerId;
                LocalSave.Token = response.token;
                LocalSave.PlayerName = response.name;
                LocalSave.ChoseOffline = false;
                api.Token = response.token;
                LoadMe();
            }, error =>
            {
                Busy = false;
                LastError = error.Message;
            });
        }

        public void PlayOffline()
        {
            LocalSave.ChoseOffline = true;
            Status = OnlineStatus.Offline;
        }

        /// <summary>From offline mode back to the name screen (if the server is reachable).</summary>
        public void GoOnline()
        {
            LocalSave.ChoseOffline = false;
            Status = OnlineStatus.Connecting;
            Init(dateKey);
        }

        void LoadMe()
        {
            api.Get<MeResponse>("/api/me", me =>
            {
                LocalSave.PlayerName = me.name;
                Streak = me.streak;
                Groups.Clear();
                if (me.groups != null) Groups.AddRange(me.groups);
                LocalSave.GroupCodes = Groups.Select(g => g.code).ToList();
                Status = OnlineStatus.Ready;
                LastError = null;

                if (pendingInviteCode != null)
                {
                    JoinGroup(pendingInviteCode);
                    pendingInviteCode = null;
                }
                RefreshLeaderboards();
            }, error =>
            {
                if (error.IsUnauthorized)
                {
                    // The server doesn't know this token (e.g. database was reset). Start fresh.
                    LocalSave.Token = "";
                    api.Token = "";
                    Status = OnlineStatus.NeedsName;
                }
                else
                {
                    GoOffline(error);
                }
            });
        }

        // ---------- Laps ----------

        public void SubmitLap(string ghostBase64, Action<SubmitRunResponse> done)
        {
            if (Status != OnlineStatus.Ready) return;
            Busy = true;
            api.Post<SubmitRunResponse>("/api/runs", new SubmitRunRequest { date = dateKey, ghost = ghostBase64 }, response =>
            {
                Busy = false;
                LastSubmit = response;
                Streak = response.streak;
                done?.Invoke(response);
                RefreshLeaderboards();
            }, error =>
            {
                Busy = false;
                LastError = "Lap not submitted: " + error.Message;
            });
        }

        public void FetchGhost(long runId, Action<GhostResponse> done)
        {
            api.Get<GhostResponse>($"/api/runs/{runId}/ghost", done, error => LastError = error.Message);
        }

        // ---------- Leaderboards ----------

        public void RefreshLeaderboards()
        {
            if (Status != OnlineStatus.Ready) return;

            api.Get<LeaderboardResponse>($"/api/leaderboard?date={dateKey}&limit=10", board =>
            {
                GlobalBoard = board;
                LeaderboardsChanged?.Invoke();
            }, error => LastError = error.Message);

            foreach (var group in Groups)
            {
                string code = group.code;
                api.Get<LeaderboardResponse>($"/api/groups/{code}/leaderboard?date={dateKey}", board =>
                {
                    GroupBoards[code] = board;
                    LeaderboardsChanged?.Invoke();
                }, error => LastError = error.Message);
            }
        }

        // ---------- Friend groups ----------

        public void CreateGroup(string name, Action<GroupInfo> done)
        {
            Busy = true;
            api.Post<GroupInfo>("/api/groups", new CreateGroupRequest { name = name }, group =>
            {
                Busy = false;
                AddOrReplaceGroup(group);
                done?.Invoke(group);
                RefreshLeaderboards();
            }, error =>
            {
                Busy = false;
                LastError = error.Message;
            });
        }

        public void JoinGroup(string code)
        {
            api.Post<GroupInfo>($"/api/groups/{Uri.EscapeDataString(code)}/join", null, group =>
            {
                AddOrReplaceGroup(group);
                RefreshLeaderboards();
            }, error => LastError = "Couldn't join group: " + error.Message);
        }

        public string InviteLink(string code)
        {
            string url = string.IsNullOrEmpty(publicGameUrl) ? Application.absoluteURL : publicGameUrl;
            if (string.IsNullOrEmpty(url)) url = "https://your-game-url.example";
            int query = url.IndexOf('?');
            if (query >= 0) url = url.Substring(0, query);
            return url + "?group=" + code;
        }

        void AddOrReplaceGroup(GroupInfo group)
        {
            Groups.RemoveAll(g => g.code == group.code);
            Groups.Insert(0, group);
            LocalSave.AddGroup(group.code);
        }

        void GoOffline(ApiError error)
        {
            Status = OnlineStatus.Offline;
            LastError = error.Message;
        }

        /// <summary>WebGL: read ?group=ABC123 from the page address.</summary>
        static string ReadInviteCodeFromUrl()
        {
            string url = Application.absoluteURL;
            if (string.IsNullOrEmpty(url)) return null;
            int q = url.IndexOf('?');
            if (q < 0) return null;
            foreach (string part in url.Substring(q + 1).Split('&'))
            {
                string[] kv = part.Split('=');
                if (kv.Length == 2 && kv[0] == "group" && kv[1].Length > 0) return Uri.UnescapeDataString(kv[1]).ToUpperInvariant();
            }
            return null;
        }
    }
}
