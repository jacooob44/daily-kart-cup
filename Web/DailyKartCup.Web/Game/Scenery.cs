using DailyKartCup.Core;

namespace DailyKartCup.Web.Game;

/// <summary>
/// Where the trees go. Picked from the track's seed, so everyone sees the same scenery
/// on the same day, and kept well away from the road so they never block the view.
/// </summary>
public static class Scenery
{
    /// <summary>Flat list for JavaScript: x, z, size, colour variant (0 or 1) per tree.</summary>
    public static float[] Trees(Track track)
    {
        Bounds(track, out Vec2 min, out Vec2 max);
        var rng = new DeterministicRandom((ulong)(uint)track.Seed ^ 0xC0FFEEUL);
        float clearance = track.HalfWidth + 7f;
        var trees = new List<float>();
        for (int attempt = 0; attempt < 900 && trees.Count < 220 * 4; attempt++)
        {
            var p = new Vec2(rng.Range(min.X - 80f, max.X + 80f), rng.Range(min.Z - 80f, max.Z + 80f));
            float size = rng.Range(0.8f, 1.6f);
            float variant = rng.Range(0f, 1f) > 0.5f ? 1f : 0f;
            if (track.DistanceToCenterline(p) < clearance) continue;
            trees.AddRange([p.X, p.Z, size, variant]);
        }
        return trees.ToArray();
    }

    /// <summary>
    /// For each track point: +1 in a right-hand corner, -1 in a left-hander, 0 on a straight.
    /// game.js puts kerbs on corners and gravel traps on their outside, like a real circuit.
    /// </summary>
    public static float[] Corners(Track track)
    {
        const float CornerRadius = 60f;  // tighter than this gets kerbs
        const int Spread = 4;            // start kerbs a little before the corner and end a little after
        int n = track.Count;
        float[] radii = TrackGenerator.CornerRadii(track.Points, track.Spacing);
        var raw = new float[n];
        for (int i = 0; i < n; i++)
        {
            if (radii[i] > CornerRadius) continue;
            // Which way does the road bend? Cross product of the direction before and after.
            float cross = Vec2.Cross(track.Direction(i - 3), track.Direction(i + 3));
            raw[i] = cross < 0f ? 1f : -1f;
        }

        var corners = new float[n];
        for (int i = 0; i < n; i++)
            for (int k = -Spread; k <= Spread; k++)
                if (raw[track.Wrap(i + k)] != 0f) { corners[i] = raw[track.Wrap(i + k)]; break; }
        return corners;
    }

    public static void Bounds(Track track, out Vec2 min, out Vec2 max)
    {
        min = new Vec2(float.MaxValue, float.MaxValue);
        max = new Vec2(float.MinValue, float.MinValue);
        foreach (var p in track.Points)
        {
            min = new Vec2(Math.Min(min.X, p.X), Math.Min(min.Z, p.Z));
            max = new Vec2(Math.Max(max.X, p.X), Math.Max(max.Z, p.Z));
        }
    }
}
