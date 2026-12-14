using UnityEngine;

namespace DailyKartCup.World
{
    /// <summary>Builds a simple low-poly kart out of cubes and cylinders. Used for the player and the ghosts.</summary>
    public static class KartVisual
    {
        public static readonly Color PlayerColor = new Color(1f, 0.55f, 0.1f);
        public static readonly Color PersonalBestGhostColor = new Color(0.45f, 0.75f, 1f);
        public static readonly Color FriendGhostColor = new Color(0.75f, 0.45f, 1f);

        static readonly Color Dark = new Color(0.12f, 0.12f, 0.13f);
        static readonly Color Helmet = new Color(0.95f, 0.95f, 0.95f);

        public static void Build(Transform parent, Color bodyColor)
        {
            Part(parent, PrimitiveType.Cube, "Chassis", new Vector3(0f, -0.05f, 0f), new Vector3(1.15f, 0.18f, 1.9f), bodyColor);
            Part(parent, PrimitiveType.Cube, "Nose", new Vector3(0f, 0.02f, 0.95f), new Vector3(1.0f, 0.22f, 0.35f), bodyColor);
            Part(parent, PrimitiveType.Cube, "Seat", new Vector3(0f, 0.2f, -0.35f), new Vector3(0.55f, 0.45f, 0.45f), Dark);
            Part(parent, PrimitiveType.Sphere, "Helmet", new Vector3(0f, 0.62f, -0.25f), new Vector3(0.42f, 0.42f, 0.42f), Helmet);
            Part(parent, PrimitiveType.Cube, "Bumper", new Vector3(0f, -0.05f, -1.0f), new Vector3(1.2f, 0.2f, 0.15f), Dark);

            // Wheels: cylinders lying on their side.
            var wheelScale = new Vector3(0.42f, 0.12f, 0.42f);
            foreach (var x in new[] { -0.62f, 0.62f })
            foreach (var z in new[] { -0.65f, 0.65f })
            {
                var wheel = Part(parent, PrimitiveType.Cylinder, "Wheel", new Vector3(x, -0.08f, z), wheelScale, Dark);
                wheel.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
            }
        }

        static GameObject Part(Transform parent, PrimitiveType type, string name, Vector3 position, Vector3 scale, Color color)
        {
            var part = MaterialFactory.Primitive(type, color, keepCollider: false);
            part.name = name;
            part.transform.SetParent(parent, false);
            part.transform.localPosition = position;
            part.transform.localScale = scale;
            return part;
        }
    }
}
