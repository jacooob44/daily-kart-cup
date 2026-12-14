using System.Collections.Generic;
using UnityEngine;

namespace DailyKartCup.World
{
    /// <summary>
    /// Hands out one shared material per colour.
    ///
    /// Two reasons: (1) renderer.material makes a hidden copy per object, which
    /// stops Unity from batching draws together (slow in a browser); sharing
    /// materials keeps draw calls low. (2) We copy Unity's own default material,
    /// so this works in both the Built-in and URP render pipelines without
    /// hard-coding a shader name.
    /// </summary>
    public static class MaterialFactory
    {
        static Material template;
        static readonly Dictionary<Color32, Material> cache = new Dictionary<Color32, Material>();

        public static Material Get(Color color)
        {
            Color32 key = color;
            if (cache.TryGetValue(key, out var existing) && existing != null) return existing;

            if (template == null)
            {
                var probe = GameObject.CreatePrimitive(PrimitiveType.Cube);
                template = probe.GetComponent<Renderer>().sharedMaterial;
                Object.Destroy(probe);
            }

            var material = new Material(template) { color = color, name = $"Color {ColorUtility.ToHtmlStringRGB(color)}" };
            cache[key] = material;
            return material;
        }

        /// <summary>Make a primitive with a shared colour material, optionally without a collider.</summary>
        public static GameObject Primitive(PrimitiveType type, Color color, bool keepCollider)
        {
            var go = GameObject.CreatePrimitive(type);
            go.GetComponent<Renderer>().sharedMaterial = Get(color);
            if (!keepCollider) Object.Destroy(go.GetComponent<Collider>());
            return go;
        }
    }
}
