using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Killcraft.Duels
{
    // V1's half of the arena (DuelLayout), built in ULTRAKILL's sandbox out of materials the game has
    // loaded, plus what can't be seen: walls above the walls, a lid, and a floor under Minecraft's half
    // (whose blocks come from Minecraft, a moment later). Minecraft gets ULTRAKILL's half as collision
    // like any level (Collision), and ULTRAKILL gets Minecraft's blocks like any build (WorldRender).
    internal static class DuelArena
    {
        public const string Scene = "uk_construct";

        private static GameObject root;
        private static readonly List<Object> made = new List<Object>();

        public static bool Exists => root != null;

        public static Vector3 Center => new Vector3(DuelLayout.CenterX, DuelLayout.CenterY, DuelLayout.CenterZ) * Coords.U;

        // Where a fighter starts (its feet), and which way it looks: at the other half.
        public static void Spawn(bool v1, out Vector3 feet, out float yaw)
        {
            float u = Coords.U;
            // (Each behind the cover on its own half: nobody's first shot is free.)
            feet = Center + new Vector3((v1 ? -1f : 1f) * (DuelLayout.SpawnOut + 0.5f), 0f, -(DuelLayout.SpawnZ + 0.5f)) * u;
            yaw = v1 ? 90f : -90f;
        }

        // A place in the arena as the two games tell each other: in blocks from its middle.
        public static Vec3 ToWire(Vector3 world) => DirToWire(world - Center);

        public static Vec3 DirToWire(Vector3 v) => new Vec3(v.x / Coords.U, v.y / Coords.U, v.z / Coords.U);

        public static Vector3 FromWire(Vec3 p) => Center + DirFromWire(p);

        public static Vector3 DirFromWire(Vec3 v) => new Vector3(v.X, v.Y, v.Z) * Coords.U;

        public static bool Inside(Vector3 p)
        {
            Vector3 d = (p - Center) / Coords.U;
            return Mathf.Abs(d.x) < DuelLayout.HalfLength + 2 && Mathf.Abs(d.z) < DuelLayout.HalfWidth + 2 && d.y > -4f && d.y < DuelLayout.Lid + 2;
        }

        public static void Build()
        {
            if (root != null)
            {
                return;
            }
            float u = Coords.U;
            root = new GameObject("UltraCraft duel arena");
            root.transform.position = Center;
            var materials = new Dictionary<DuelLayout.Part, Material>();
            foreach (DuelLayout.Part part in Enum.GetValues(typeof(DuelLayout.Part)))
            {
                materials[part] = Pick(part);
            }
            foreach (DuelLayout.Piece p in DuelLayout.Half)
            {
                // (Minecraft's z runs the other way: mirrored with it, the halves match across the middle.)
                var min = new Vector3(-p.Out1, p.Y0, -p.Z1) * u;
                var max = new Vector3(-p.Out0, p.Y1, -p.Z0) * u;
                GameObject go = Solid(p.Part.ToString(), min, max, p.Part == DuelLayout.Part.Wall ? "Wall" : "Floor");
                Show(go, max - min, materials[p.Part]);
            }

            const int l = DuelLayout.HalfLength, w = DuelLayout.HalfWidth, h = DuelLayout.WallHeight, lid = DuelLayout.Lid;
            // Unseen: what keeps both in. (Around Minecraft's half from the floor up, its walls included:
            // its blocks may not be there yet.)
            // (A hair under where its floor's top will be: whoever gets there first doesn't end up in it.)
            Solid("under Minecraft's half", new Vector3(0, -3, -w - 1) * u, new Vector3(l + 1, -0.05f, w + 1) * u, "Floor");
            Solid("lid", new Vector3(-l - 1, lid, -w - 1) * u, new Vector3(l + 1, lid + 1, w + 1) * u, "Wall");
            Solid("above V1's end", new Vector3(-l - 1, h, -w - 1) * u, new Vector3(-l, lid, w + 1) * u, "Wall");
            Solid("Steve's end", new Vector3(l + 1, -3, -w - 1) * u, new Vector3(l + 2, lid, w + 1) * u, "Wall");
            Solid("above Steve's end", new Vector3(l, h, -w - 1) * u, new Vector3(l + 1, lid, w + 1) * u, "Wall");
            foreach (float side in new[] { -1f, 1f })
            {
                float inner = side * w, outer = side * (w + 1), far = side * (w + 2);
                Solid("above a side", new Vector3(-l, h, Mathf.Min(inner, outer)) * u, new Vector3(l, lid, Mathf.Max(inner, outer)) * u, "Wall");
                Solid("Steve's side", new Vector3(0, -3, Mathf.Min(outer, far)) * u, new Vector3(l + 1, lid, Mathf.Max(outer, far)) * u, "Wall");
            }

            // V1's half glows red along its walls; the lanterns on Steve's are Minecraft's own.
            Material red = Glow(new Color(1f, 0.12f, 0.08f));
            foreach (float side in new[] { -1f, 1f })
            {
                float z = side * (w - 0.06f);
                Strip(new Vector3(-l, 4f, z - 0.06f) * u, new Vector3(0, 4.25f, z + 0.06f) * u, red);
            }
            Strip(new Vector3(-l, 4f, -w) * u, new Vector3(-l + 0.12f, 4.25f, w) * u, red);
            Strip(new Vector3(-0.06f, 0f, -w) * u, new Vector3(0.06f, 0.03f, w) * u, red);
            foreach (Vector3 at in new[] { new Vector3(-20, 5, -8), new Vector3(-20, 8, 12), new Vector3(-10, 5, 12), new Vector3(-10, 5, -12), new Vector3(-12, 13, 0) })
            {
                var light = new GameObject("light").AddComponent<Light>();
                light.transform.SetParent(root.transform, false);
                light.transform.localPosition = at * u;
                light.type = LightType.Point;
                light.color = new Color(1f, 0.55f, 0.45f);
                light.range = 18f * u;
                light.intensity = 1.4f;
                light.shadows = LightShadows.None;
            }
            Plugin.Log.LogInfo($"duel: arena built at {Center}");
        }

        public static void Remove()
        {
            if (root != null)
            {
                Object.Destroy(root);
                root = null;
            }
            foreach (Object o in made)
            {
                if (o != null)
                {
                    Object.Destroy(o);
                }
            }
            made.Clear();
        }

        // Whether Minecraft's blocks are there: looked for from above, at a few places on its half.
        public static bool MinecraftHalfThere()
        {
            float u = Coords.U;
            foreach (Vector3 at in new[] { new Vector3(3.5f, 2f, 3.5f), new Vector3(15.5f, 2f, 0.5f), new Vector3(22.5f, 2f, -3.5f), new Vector3(9.5f, 2f, 14.5f) })
            {
                if (!Physics.Raycast(Center + at * u, Vector3.down, out RaycastHit hit, 2.5f * u, 1 << 8, QueryTriggerInteraction.Ignore) || !WorldRender.IsOurs(hit.collider))
                {
                    return false;
                }
            }
            return true;
        }

        private static GameObject Solid(string name, Vector3 min, Vector3 max, string tag)
        {
            var go = new GameObject(name) { layer = 8 };
            try
            {
                go.tag = tag;
            }
            catch (UnityException)
            {
                go.tag = "Floor";  // (the one the rest of ULTRA-CRAFT knows is there)
            }
            go.transform.SetParent(root.transform, false);
            go.transform.localPosition = (min + max) * 0.5f;
            go.AddComponent<BoxCollider>().size = max - min;
            return go;
        }

        private static void Strip(Vector3 min, Vector3 max, Material m)
        {
            var go = new GameObject("strip");
            go.transform.SetParent(root.transform, false);
            go.transform.localPosition = (min + max) * 0.5f;
            Show(go, max - min, m);
        }

        private static void Show(GameObject go, Vector3 size, Material m)
        {
            Mesh mesh = Box(size, 2f * Coords.U);
            made.Add(mesh);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = m;
        }

        // A box around its middle whose texture repeats every tile units on every side (stretched over a
        // scaled cube, a long wall's would be a smear).
        private static Mesh Box(Vector3 size, float tile)
        {
            var v = new List<Vector3>();
            var n = new List<Vector3>();
            var uv = new List<Vector2>();
            var c = new List<Color32>();
            var t = new List<int>();
            foreach (Vector3 normal in new[] { Vector3.up, Vector3.down, Vector3.left, Vector3.right, Vector3.forward, Vector3.back })
            {
                Vector3 up = Mathf.Abs(normal.y) > 0.5f ? Vector3.forward : Vector3.up;
                // (This way round each side faces out: Unity shows triangles that are clockwise from where you are.)
                Vector3 right = Vector3.Cross(normal, up);
                float w = Mathf.Abs(Vector3.Dot(right, size)), h = Mathf.Abs(Vector3.Dot(up, size));
                Vector3 middle = Vector3.Scale(normal, size) * 0.5f;
                // (In pieces: ULTRAKILL lights by vertex, and one big quad would take its light from four corners.)
                int nx = Mathf.Clamp(Mathf.CeilToInt(w / tile), 1, 24), ny = Mathf.Clamp(Mathf.CeilToInt(h / tile), 1, 24);
                int first = v.Count;
                for (int y = 0; y <= ny; y++)
                {
                    for (int x = 0; x <= nx; x++)
                    {
                        float a = w * x / nx, b = h * y / ny;
                        v.Add(middle + right * (a - w * 0.5f) + up * (b - h * 0.5f));
                        n.Add(normal);
                        uv.Add(new Vector2(a / tile, b / tile));
                        c.Add(new Color32(255, 255, 255, 255));
                    }
                }
                for (int y = 0; y < ny; y++)
                {
                    for (int x = 0; x < nx; x++)
                    {
                        int i = first + y * (nx + 1) + x;
                        t.AddRange(new[] { i, i + nx + 1, i + 1, i + 1, i + nx + 1, i + nx + 2 });
                    }
                }
            }
            var mesh = new Mesh { name = "duel arena" };
            mesh.SetVertices(v);
            mesh.SetNormals(n);
            mesh.SetUVs(0, uv);
            mesh.SetColors(c);
            mesh.SetTriangles(t, 0);
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }

        // ---- materials: the game's own, whatever of it is loaded ------------------------------------------

        private static string[] Words(DuelLayout.Part part) => part switch
        {
            DuelLayout.Part.Floor => new[] { "floor", "tile", "metal", "concrete", "plate" },
            DuelLayout.Part.Wall => new[] { "wall", "concrete", "panel", "metal", "brick" },
            DuelLayout.Part.Structure => new[] { "metal", "panel", "crate", "concrete", "wall" },
            DuelLayout.Part.Trim => new[] { "trim", "pillar", "pipe", "beam", "metal" },
            _ => new[] { "grate", "platform", "metal", "plate", "floor" },
        };

        private static Material Pick(DuelLayout.Part part)
        {
            string[] words = Words(part);
            Material best = null;
            float bestScore = 0f;
            foreach (Material m in Resources.FindObjectsOfTypeAll<Material>())
            {
                if (m == null || m.shader == null || m.renderQueue > 2450 || !m.HasProperty("_MainTex") || m.mainTexture == null
                    || (m.hideFlags & HideFlags.HideAndDontSave) != 0)
                {
                    continue;
                }
                string name = m.name.ToLowerInvariant(), shader = m.shader.name.ToLowerInvariant();
                if (name.Contains("instance") || name.Contains("minecraft") || shader.Contains("ui/") || shader.Contains("sprite") || shader.Contains("particle")
                    || shader.Contains("sky") || shader.Contains("text"))
                {
                    continue;
                }
                float score = 0f;
                for (int i = 0; i < words.Length; i++)
                {
                    if (name.Contains(words[i]))
                    {
                        score = Mathf.Max(score, 10f - i);
                    }
                }
                // (ULTRAKILL's own environment shader, so its fog and lights apply.)
                score += shader.Contains("ultrakill") || shader.Contains("psx") || shader.Contains("master") ? 3f : 0f;
                if (score > bestScore || (score == bestScore && best != null && string.CompareOrdinal(m.name, best.name) < 0))
                {
                    bestScore = score;
                    best = m;
                }
            }
            Plugin.Log.LogInfo($"duel: {part} is made of {(best != null ? $"'{best.name}' ({best.shader.name})" : "nothing ULTRAKILL has: plain grey")}");
            return best != null ? best : Glow(new Color(0.25f, 0.25f, 0.28f));
        }

        // One plain colour, not lit.
        internal static Material Glow(Color c)
        {
            Shader shader = WorldRender.FindShader("Unlit/Color", "Sprites/Default", "UI/Default");
            var m = new Material(shader) { name = "UltraCraft duel glow", color = c };
            made.Add(m);
            return m;
        }
    }
}
