using DailyKartCup.Core;

namespace DailyKartCup.Web.Game;

/// <summary>A recorded lap played back as a see-through kart.</summary>
public sealed class GhostPlayback(string label)
{
    List<GhostSample>? samples;

    public string Label { get; private set; } = label;
    public bool HasLap => samples is { Count: > 1 };

    public void SetLap(List<GhostSample> lap, string? label = null)
    {
        samples = lap;
        if (label != null) Label = label;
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
