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
