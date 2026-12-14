using System;

namespace DailyKartCup.Online
{
    // Data shapes sent to and from the server, as JSON.
    //
    // Unity's JsonUtility only reads public *fields* (not properties) and the
    // names must match the JSON exactly, which is why these are lowerCamelCase.
    // The server (ASP.NET Core) uses camelCase JSON by default, so they line up.

    [Serializable]
    public class RegisterRequest
    {
        public string name;
    }

    [Serializable]
    public class RegisterResponse
    {
        public string playerId;
        public string name;
        public string token;
    }

    [Serializable]
    public class GroupInfo
    {
        public string code;
        public string name;
        public int memberCount;
    }

    [Serializable]
    public class MeResponse
    {
        public string playerId;
        public string name;
        public int streak;
        public GroupInfo[] groups;
    }

    [Serializable]
    public class SubmitRunRequest
    {
        public string date;
        public string ghost;
    }

    [Serializable]
    public class SubmitRunResponse
    {
        public bool accepted;
        public string reason;
        public int frames;
        public int bestFrames;
        public bool improved;
        public int rank;
        public int totalPlayers;
        public float topPercent;
        public int streak;
        public long runId;
    }

    [Serializable]
    public class LeaderboardEntry
    {
        public int rank;
        public string playerName;
        public int frames;
        public long runId;
        public bool isMe;
    }

    [Serializable]
    public class LeaderboardResponse
    {
        public string date;
        public int totalPlayers;
        public LeaderboardEntry[] entries;
        /// <summary>Your own row, even if you're not in the top list. rank == 0 means you have no time yet.</summary>
        public LeaderboardEntry me;
        /// <summary>Only filled for group leaderboards.</summary>
        public GroupInfo group;
    }

    [Serializable]
    public class CreateGroupRequest
    {
        public string name;
    }

    [Serializable]
    public class GhostResponse
    {
        public long runId;
        public string playerName;
        public int frames;
        public string ghost;
    }

    [Serializable]
    public class HealthResponse
    {
        public string status;
    }

    [Serializable]
    public class ErrorResponse
    {
        public string error;
    }
}
