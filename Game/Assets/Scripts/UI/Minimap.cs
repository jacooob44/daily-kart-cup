using DailyKartCup.Core;
using UnityEngine;

namespace DailyKartCup.UI
{
    /// <summary>
    /// A small top-down map of the track, drawn once into a texture.
    /// The HUD then draws coloured dots for the kart and ghosts on top of it.
    /// </summary>
    public class Minimap
    {
        public Texture2D Texture { get; }
        public int Size { get; }

        readonly Vec2 min;
        readonly float scale;
        const int Padding = 12;

        public Minimap(Track track, int size = 200)
        {
            Size = size;
            World.TrackBuilder.GetBounds(track, out min, out Vec2 max);
            float extent = Mathf.Max(max.X - min.X, max.Z - min.Z);
            scale = (size - Padding * 2) / extent;

            // Centre the shape in the square.
            float offsetX = (extent - (max.X - min.X)) * 0.5f;
            float offsetZ = (extent - (max.Z - min.Z)) * 0.5f;
            min = new Vec2(min.X - offsetX, min.Z - offsetZ);

            Texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear };
            var pixels = new Color32[size * size];
            var clear = new Color32(0, 0, 0, 0);
            for (int i = 0; i < pixels.Length; i++) pixels[i] = clear;

            var road = new Color32(255, 255, 255, 230);
            for (int i = 0; i < track.Count; i++)
            {
                // Several stamps per segment so the line has no holes.
                for (int k = 0; k < 4; k++)
                {
                    Vec2 p = Vec2.Lerp(track.Point(i), track.Point(i + 1), k / 4f);
                    Vector2 px = ToPixel(p);
                    Stamp(pixels, size, (int)px.x, (int)px.y, 3, road);
                }
            }
            Vector2 start = ToPixel(track.StartPosition);
            Stamp(pixels, size, (int)start.x, (int)start.y, 5, new Color32(230, 40, 40, 255));

            Texture.SetPixels32(pixels);
            Texture.Apply();
        }

        /// <summary>World position to pixel position (origin bottom-left, like textures).</summary>
        public Vector2 ToPixel(Vec2 p) => new Vector2(Padding + (p.X - min.X) * scale, Padding + (p.Z - min.Z) * scale);

        static void Stamp(Color32[] pixels, int size, int cx, int cy, int radius, Color32 color)
        {
            for (int y = -radius; y <= radius; y++)
            for (int x = -radius; x <= radius; x++)
            {
                if (x * x + y * y > radius * radius) continue;
                int px = cx + x, py = cy + y;
                if (px < 0 || py < 0 || px >= size || py >= size) continue;
                pixels[py * size + px] = color;
            }
        }
    }
}
