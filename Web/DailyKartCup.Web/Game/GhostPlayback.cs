using DailyKartCup.Core;

namespace DailyKartCup.Web.Game;

/// <summary>A recorded lap played back as a see-through kart.</summary>
public sealed class GhostPlayback(string label, Track track)
{
    List<GhostSample>? samples;

    public string Label { get; private set; } = label;
    public bool HasLap => samples is { Count: > 1 };

    /// <summary>Lap time of the recording, in frames (0 = none).</summary>
    public int Frames { get; private set; }

    /// <summary>When this lap reached each point of the track, for the live gap.</summary>
    public LapTimeline? Timeline { get; private set; }

    public void SetLap(List<GhostSample> lap, string? label = null, int frames = 0)
    {
        samples = lap;
        if (label != null) Label = label;
        Frames = frames > 0 ? frames : lap.Count - 1;
        Timeline = lap.Count > 1 ? LapTimeline.FromPositions(track, lap.Select(s => s.Position).ToList()) : null;
    }

    /// <summary>
    /// Live gap in seconds: how much later (positive) or earlier (negative) you reached
    /// this point than the ghost did. Null if there is no ghost.
    /// </summary>
    public float? GapSeconds(float metres, double frame)
    {
        if (Timeline == null || metres < 5f) return null;
        float ghostFrame = Timeline.FrameAt(metres);
        if (ghostFrame == float.MaxValue) return null;
        return (float)((frame - ghostFrame) * DailyChallenge.StepSeconds);
    }

    /// <summary>Where the ghost is at a (fractional) frame, blending between recorded steps.</summary>
    public bool TryGetPose(double frame, out float x, out float z, out float yaw)
    {
        x = z = yaw = 0f;
        if (samples is not { Count: > 1 }) return false;

        frame = Math.Clamp(frame, 0, samples.Count - 1);
        int i = (int)frame;
        int j = Math.Min(i + 1, samples.Count - 1);
        float t = (float)(frame - i);
        GhostSample a = samples[i], b = samples[j];
        x = a.X + (b.X - a.X) * t;
        z = a.Z + (b.Z - a.Z) * t;
        yaw = Angles.Lerp(a.Yaw, b.Yaw, t);
        return true;
    }
}

public static class Angles
{
    /// <summary>Blend two headings the short way round (359 to 1 degrees goes through 0, not 180).</summary>
    public static float Lerp(float a, float b, float t)
    {
        float delta = ((b - a) % 360f + 540f) % 360f - 180f;
        return a + delta * t;
    }
}
