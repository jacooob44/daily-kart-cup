using System.Collections.Generic;
using DailyKartCup.Core;
using UnityEngine;

namespace DailyKartCup.World
{
    /// <summary>
    /// Turns a Track (pure data) into things you can see and crash into:
    /// grass, a road surface, red/white barriers with colliders, a chequered
    /// start line, and some trees. Everything is built from code at startup,
    /// so a new daily track needs no hand-made level.
    /// </summary>
    public static class TrackBuilder
    {
        static readonly Color Grass = new Color(0.36f, 0.62f, 0.3f);
        static readonly Color Asphalt = new Color(0.27f, 0.28f, 0.3f);
        static readonly Color BarrierRed = new Color(0.85f, 0.15f, 0.15f);
        static readonly Color BarrierWhite = new Color(0.95f, 0.95f, 0.95f);
        static readonly Color Trunk = new Color(0.45f, 0.3f, 0.18f);
        static readonly Color Leaves = new Color(0.2f, 0.48f, 0.25f);
        static readonly Color LeavesLight = new Color(0.33f, 0.58f, 0.28f);

        const float BarrierHeight = 0.9f;
        const float BarrierThickness = 0.6f;

        public static GameObject Build(Track track)
        {
            var root = new GameObject("Track");

            BuildGround(track, root.transform);
            BuildRoad(track, root.transform);
            BuildBarrier(track, root.transform, side: -1f);
            BuildBarrier(track, root.transform, side: +1f);
            BuildStartLine(track, root.transform);
            var trees = BuildTrees(track, root.transform);

            // Merge all those static trees into a few big meshes = far fewer draw calls.
            StaticBatchingUtility.Combine(trees);
            return root;
        }

        public static Vector3 ToWorld(Vec2 p, float y = 0f) => new Vector3(p.X, y, p.Z);

        static void BuildGround(Track track, Transform parent)
        {
            GetBounds(track, out Vec2 min, out Vec2 max);
            var ground = MaterialFactory.Primitive(PrimitiveType.Cube, Grass, keepCollider: true);
            ground.name = "Ground";
            ground.transform.SetParent(parent);
            ground.transform.position = new Vector3((min.X + max.X) * 0.5f, -0.5f, (min.Z + max.Z) * 0.5f);
            ground.transform.localScale = new Vector3(max.X - min.X + 200f, 1f, max.Z - min.Z + 200f);
            ground.isStatic = true;
        }

        static void BuildRoad(Track track, Transform parent)
        {
            int n = track.Count;
            var vertices = new Vector3[n * 2];
            var uvs = new Vector2[n * 2];
            var triangles = new int[n * 6];

            for (int i = 0; i < n; i++)
            {
                Vec2 right = track.Direction(i).Right * track.HalfWidth;
                vertices[i * 2] = ToWorld(track.Points[i] - right, 0.02f);     // left edge
                vertices[i * 2 + 1] = ToWorld(track.Points[i] + right, 0.02f); // right edge
                float v = i * track.Spacing / track.Width;
                uvs[i * 2] = new Vector2(0f, v);
                uvs[i * 2 + 1] = new Vector2(1f, v);

                // Two triangles per slice. Clockwise seen from above = facing up in Unity.
                int l0 = i * 2, r0 = i * 2 + 1, l1 = ((i + 1) % n) * 2, r1 = l1 + 1;
                int t = i * 6;
                triangles[t] = l0; triangles[t + 1] = l1; triangles[t + 2] = r0;
                triangles[t + 3] = r0; triangles[t + 4] = l1; triangles[t + 5] = r1;
            }

            var mesh = new Mesh { name = "Road", vertices = vertices, uv = uvs, triangles = triangles };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            var road = new GameObject("Road");
            road.transform.SetParent(parent);
            road.AddComponent<MeshFilter>().sharedMesh = mesh;
            road.AddComponent<MeshRenderer>().sharedMaterial = MaterialFactory.Get(Asphalt);
            road.isStatic = true;
        }

        /// <summary>
        /// A continuous wall along one side of the road. Continuous (not separate blocks)
        /// so there are no gaps to slip through on the outside of corners.
        /// Alternating red and white sections use two sub-meshes with two materials.
        /// </summary>
        static void BuildBarrier(Track track, Transform parent, float side)
        {
            int n = track.Count;
            var vertices = new List<Vector3>(n * 12);
            var red = new List<int>(n * 18);
            var white = new List<int>(n * 18);

            float inner = track.HalfWidth + Track.BarrierMargin;
            float outer = inner + BarrierThickness;

            for (int i = 0; i < n; i++)
            {
                int j = i + 1;
                Vec2 ri = track.Direction(i).Right * side, rj = track.Direction(j).Right * side;
                Vector3 innerA = ToWorld(track.Point(i) + ri * inner), innerB = ToWorld(track.Point(j) + rj * inner);
                Vector3 outerA = ToWorld(track.Point(i) + ri * outer), outerB = ToWorld(track.Point(j) + rj * outer);
                Vector3 up = Vector3.up * BarrierHeight;

                var list = (i / 2) % 2 == 0 ? red : white; // 4 m sections
                AddQuad(vertices, list, innerA, innerB, innerB + up, innerA + up); // face towards the road
                AddQuad(vertices, list, innerA + up, innerB + up, outerB + up, outerA + up); // top
                AddQuad(vertices, list, outerA, outerB, outerB + up, outerA + up); // back
            }

            var mesh = new Mesh { name = side < 0 ? "Barrier Left" : "Barrier Right" };
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(vertices);
            mesh.subMeshCount = 2;
            mesh.SetTriangles(red, 0);
            mesh.SetTriangles(white, 1);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            var wall = new GameObject(mesh.name);
            wall.transform.SetParent(parent);
            wall.AddComponent<MeshFilter>().sharedMesh = mesh;
            wall.AddComponent<MeshRenderer>().sharedMaterials = new[] { MaterialFactory.Get(BarrierRed), MaterialFactory.Get(BarrierWhite) };
            wall.AddComponent<MeshCollider>().sharedMesh = mesh;
            wall.isStatic = true;
        }

        /// <summary>Adds a quad visible from both sides (so we never have to think about which way it faces).</summary>
        static void AddQuad(List<Vector3> vertices, List<int> triangles, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            int start = vertices.Count;
            vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
            triangles.AddRange(new[] { start, start + 1, start + 2, start, start + 2, start + 3 });
            triangles.AddRange(new[] { start, start + 2, start + 1, start, start + 3, start + 2 });
        }

        static void BuildStartLine(Track track, Transform parent)
        {
            var line = new GameObject("Start Line").transform;
            line.SetParent(parent);
            Vec2 forward = track.Direction(0);
            Vec2 right = forward.Right;
            line.SetPositionAndRotation(ToWorld(track.StartPosition, 0.03f), Quaternion.Euler(0f, forward.YawDegrees, 0f));

            // Chequered pattern: two rows of squares across the road.
            const float square = 0.75f;
            int columns = Mathf.CeilToInt(track.Width / square);
            for (int row = 0; row < 2; row++)
            for (int col = 0; col < columns; col++)
            {
                bool dark = (row + col) % 2 == 0;
                var tile = MaterialFactory.Primitive(PrimitiveType.Cube, dark ? Color.black : Color.white, keepCollider: false);
                tile.transform.SetParent(line, false);
                tile.transform.localPosition = new Vector3(-track.HalfWidth + (col + 0.5f) * square, 0f, (row - 0.5f) * square);
                tile.transform.localScale = new Vector3(square, 0.02f, square);
            }

            // A simple gantry over the line.
            float postX = track.HalfWidth + Track.BarrierMargin + BarrierThickness + 0.4f;
            foreach (float x in new[] { -postX, postX })
            {
                var post = MaterialFactory.Primitive(PrimitiveType.Cube, Color.white, keepCollider: true);
                post.transform.SetParent(line, false);
                post.transform.localPosition = new Vector3(x, 2.5f, 0f);
                post.transform.localScale = new Vector3(0.4f, 5f, 0.4f);
            }
            var beam = MaterialFactory.Primitive(PrimitiveType.Cube, BarrierRed, keepCollider: false);
            beam.transform.SetParent(line, false);
            beam.transform.localPosition = new Vector3(0f, 5f, 0f);
            beam.transform.localScale = new Vector3(postX * 2f + 0.4f, 0.8f, 0.4f);
        }

        static GameObject BuildTrees(Track track, Transform parent)
        {
            var root = new GameObject("Trees");
            root.transform.SetParent(parent);
            GetBounds(track, out Vec2 min, out Vec2 max);

            var rng = new DeterministicRandom((ulong)(uint)track.Seed ^ 0xC0FFEEUL);
            float clearance = track.HalfWidth + 7f;
            int placed = 0;
            for (int attempt = 0; attempt < 600 && placed < 160; attempt++)
            {
                var p = new Vec2(rng.Range(min.X - 60f, max.X + 60f), rng.Range(min.Z - 60f, max.Z + 60f));
                if (track.DistanceToCenterline(p) < clearance) continue;

                float scale = rng.Range(0.8f, 1.6f);
                var tree = new GameObject("Tree").transform;
                tree.SetParent(root.transform);
                tree.position = ToWorld(p);

                var trunk = MaterialFactory.Primitive(PrimitiveType.Cylinder, Trunk, keepCollider: false);
                trunk.transform.SetParent(tree, false);
                trunk.transform.localPosition = new Vector3(0f, 1.2f * scale, 0f);
                trunk.transform.localScale = new Vector3(0.5f, 1.2f, 0.5f) * scale;

                var crown = MaterialFactory.Primitive(PrimitiveType.Sphere, rng.Range(0f, 1f) > 0.5f ? Leaves : LeavesLight, keepCollider: false);
                crown.transform.SetParent(tree, false);
                crown.transform.localPosition = new Vector3(0f, 3.4f * scale, 0f);
                crown.transform.localScale = new Vector3(2.8f, 3.2f, 2.8f) * scale;
                placed++;
            }
            return root;
        }

        public static void GetBounds(Track track, out Vec2 min, out Vec2 max)
        {
            min = new Vec2(float.MaxValue, float.MaxValue);
            max = new Vec2(float.MinValue, float.MinValue);
            foreach (var p in track.Points)
            {
                min = new Vec2(Mathf.Min(min.X, p.X), Mathf.Min(min.Z, p.Z));
                max = new Vec2(Mathf.Max(max.X, p.X), Mathf.Max(max.Z, p.Z));
            }
        }
    }
}
