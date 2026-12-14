namespace DailyKartCup.Api.Data;

/// <summary>Someone who plays. No e-mail or password: they hold a secret token instead.</summary>
public class Player
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";

    /// <summary>SHA-256 of the player's secret. We never store the secret itself.</summary>
    public byte[] TokenHash { get; set; } = Array.Empty<byte>();

    public DateTime CreatedUtc { get; set; }
}

/// <summary>A player's best lap for one day. One row per player per day.</summary>
public class Run
{
    public long Id { get; set; }
    public Guid PlayerId { get; set; }
    public Player Player { get; set; } = null!;
    public DateOnly Day { get; set; }

    /// <summary>Lap time in physics steps (1/60 s), as worked out by the server.</summary>
    public int Frames { get; set; }

    /// <summary>Checkpoint frames, comma separated.</summary>
    public string Splits { get; set; } = "";

    /// <summary>The recorded lap (GhostCodec bytes). Also the proof the lap was real.</summary>
    public byte[] Ghost { get; set; } = Array.Empty<byte>();

    public int Attempts { get; set; }
    public DateTime SubmittedUtc { get; set; }
}

/// <summary>A group of friends, joined with a short invite code.</summary>
public class Group
{
    public Guid Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public Guid OwnerId { get; set; }
    public DateTime CreatedUtc { get; set; }
    public List<GroupMember> Members { get; set; } = new();
}

public class GroupMember
{
    public Guid GroupId { get; set; }
    public Group Group { get; set; } = null!;
    public Guid PlayerId { get; set; }
    public Player Player { get; set; } = null!;
    public DateTime JoinedUtc { get; set; }
}
