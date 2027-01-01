using System.Collections.Generic;
using UnityEngine;

namespace Killcraft.Duels
{
    // What the other player fires, as seen here: beams as lines, projectiles as small glowing shapes on
    // their way, explosions as ULTRAKILL's own (harmless: whether they hit is the shooter's to say).
    internal static class DuelFx
    {
        // What flies (FlyingThing.Kind).
        public const byte Explosive = 1, Cannonball = 2, Projectile = 3, Nail = 4, Coin = 5, Arrow = 10, Trident = 11;

        private sealed class Tracer
        {
            public LineRenderer Line;
            public float Until, Width;
        }

        private const float TracerSeconds = 0.18f;
        private static readonly List<Tracer> tracers = new List<Tracer>();
        private static readonly List<GameObject> shapes = new List<GameObject>();
        private static readonly Dictionary<byte, Material> materials = new Dictionary<byte, Material>();
        private static readonly FlyingThing[] flying = new FlyingThing[DuelWire.MaxFlying];
        private static int flyingCount;
        private static float flyingAt;
        private static GameObject root;
        private static Material line;

        private static Transform Root
        {
            get
            {
                if (root == null)
                {
                    root = new GameObject("UltraCraft duel effects");
                }
                return root.transform;
            }
        }

        public static void Shot(Vector3 a, Vector3 b, float width)
        {
            if (line == null)
            {
                line = new Material(WorldRender.FindShader("Sprites/Default", "UI/Default", "Unlit/Color"));
            }
            Tracer t = tracers.Find(x => x.Line != null && !x.Line.enabled);
            if (t == null)
            {
                if (tracers.Count >= 64)
                {
                    return;
                }
                var go = new GameObject("tracer");
                go.transform.SetParent(Root, false);
                t = new Tracer { Line = go.AddComponent<LineRenderer>() };
                t.Line.sharedMaterial = line;
                t.Line.positionCount = 2;
                t.Line.useWorldSpace = true;
                tracers.Add(t);
            }
            t.Line.SetPosition(0, a);
            t.Line.SetPosition(1, b);
            t.Width = Mathf.Clamp(width, 0.08f, 1.2f);
            t.Until = Time.time + TracerSeconds;
            t.Line.enabled = true;
        }

        private static readonly HashSet<Explosion> drawn = new HashSet<Explosion>();

        // One of the explosions drawn here for the other player: not to be told back to them.
        public static bool IsDrawn(Explosion e) => drawn.Contains(e);

        public static void Blast(Vector3 at, float radius)
        {
            var refs = MonoSingleton.GetInstance(typeof(DefaultReferenceManager)) as DefaultReferenceManager;
            if (refs == null || refs.explosion == null)
            {
                return;
            }
            drawn.RemoveWhere(e => e == null);
            GameObject go = Object.Instantiate(refs.explosion, at, Quaternion.identity);
            Explosion[] parts = go.GetComponentsInChildren<Explosion>();
            float biggest = 0.01f;
            foreach (Explosion x in parts)
            {
                biggest = Mathf.Max(biggest, x.maxSize);
            }
            float k = Mathf.Clamp(radius, 1f, 40f) / biggest;
            foreach (Explosion x in parts)
            {
                x.maxSize *= k;
                x.speed = (x.speed == 0f ? 1f : x.speed) * k;
                x.harmless = true;
                drawn.Add(x);
                Destruction.FromMinecraft(x);  // (nor does it break or hurt anything in Minecraft)
            }
        }

        public static void Flying(WireReader r)
        {
            flyingCount = DuelWire.Read(r, flying);
            flyingAt = Time.time;
        }

        private static void Shape(byte kind, out PrimitiveType shape, out Vector3 size, out Color color)
        {
            shape = kind == Explosive || kind == Arrow || kind == Trident || kind == Nail ? PrimitiveType.Cube : PrimitiveType.Sphere;
            switch (kind)
            {
                case Explosive: size = new Vector3(0.5f, 0.5f, 1.6f); color = new Color(1f, 0.5f, 0.1f); break;
                case Cannonball: size = Vector3.one * 1.4f; color = new Color(0.35f, 0.35f, 0.4f); break;
                case Nail: size = new Vector3(0.12f, 0.12f, 0.9f); color = new Color(0.8f, 0.85f, 0.9f); break;
                case Coin: size = Vector3.one * 0.35f; color = new Color(1f, 0.85f, 0.2f); break;
                case Arrow: size = new Vector3(0.12f, 0.12f, 1.4f); color = new Color(0.85f, 0.8f, 0.7f); break;
                case Trident: size = new Vector3(0.2f, 0.2f, 2.4f); color = new Color(0.3f, 0.8f, 0.75f); break;
                default: size = Vector3.one * 0.6f; color = new Color(1f, 0.3f, 0.2f); break;
            }
        }

        public static void Frame()
        {
            MoveBlood();
            foreach (Tracer t in tracers)
            {
                if (t.Line == null || !t.Line.enabled)
                {
                    continue;
                }
                float left = (t.Until - Time.time) / TracerSeconds;
                if (left <= 0f)
                {
                    t.Line.enabled = false;
                    continue;
                }
                t.Line.widthMultiplier = t.Width * left;
                t.Line.startColor = t.Line.endColor = new Color(1f, 0.9f, 0.55f, left);
            }
            int shown = Time.time - flyingAt < 0.3f ? flyingCount : 0;
            while (shapes.Count < shown)
            {
                shapes.Add(new GameObject("flying", typeof(MeshFilter), typeof(MeshRenderer)));
                shapes[shapes.Count - 1].transform.SetParent(Root, false);
            }
            for (int i = 0; i < shapes.Count; i++)
            {
                GameObject go = shapes[i];
                if (go == null)
                {
                    continue;
                }
                go.SetActive(i < shown);
                if (i >= shown)
                {
                    continue;
                }
                ref FlyingThing f = ref flying[i];
                Shape(f.Kind, out PrimitiveType shape, out Vector3 size, out Color color);
                if (!materials.TryGetValue(f.Kind, out Material m) || m == null)
                {
                    materials[f.Kind] = m = new Material(WorldRender.FindShader("Unlit/Color", "Sprites/Default", "UI/Default")) { color = color };
                }
                go.GetComponent<MeshFilter>().sharedMesh = PrimitiveMesh(shape);
                go.GetComponent<MeshRenderer>().sharedMaterial = m;
                // (Its speed, or for one that's stuck only a hint of which way it points.)
                Vector3 along = DuelArena.DirFromWire(f.Direction);
                // (Carried on along its way until the next list: 20 a second would stutter.)
                go.transform.position = DuelArena.FromWire(f.At) + along * Mathf.Min(Time.time - flyingAt, 0.1f);
                if (along.sqrMagnitude > 1e-8f)
                {
                    go.transform.rotation = Quaternion.LookRotation(along.normalized);
                }
                go.transform.localScale = size;
            }
        }

        private static readonly Dictionary<PrimitiveType, Mesh> meshes = new Dictionary<PrimitiveType, Mesh>();

        private static Mesh PrimitiveMesh(PrimitiveType type)
        {
            if (!meshes.TryGetValue(type, out Mesh mesh) || mesh == null)
            {
                GameObject go = GameObject.CreatePrimitive(type);
                meshes[type] = mesh = go.GetComponent<MeshFilter>().sharedMesh;
                Object.DestroyImmediate(go);
            }
            return mesh;
        }

        // ---- blood: a burst of small red cubes -----------------------------------------------------------

        private sealed class Drop
        {
            public GameObject Go;
            public Vector3 Velocity;
            public float Until;
        }

        private static readonly List<Drop> drops = new List<Drop>();
        private static Material red;

        // towards: where some of it flies (V1 heals off it), or the same place for a plain burst.
        public static void Blood(Vector3 at, Vector3 towards, int count)
        {
            if (red == null)
            {
                red = new Material(WorldRender.FindShader("Unlit/Color", "Sprites/Default", "UI/Default")) { color = new Color(0.75f, 0.02f, 0.02f) };
            }
            for (int i = 0; i < count; i++)
            {
                Drop d = drops.Find(x => x.Go != null && !x.Go.activeSelf);
                if (d == null)
                {
                    if (drops.Count >= 96)
                    {
                        return;
                    }
                    var go = new GameObject("blood", typeof(MeshFilter), typeof(MeshRenderer));
                    go.transform.SetParent(Root, false);
                    go.GetComponent<MeshFilter>().sharedMesh = PrimitiveMesh(PrimitiveType.Cube);
                    go.GetComponent<MeshRenderer>().sharedMaterial = red;
                    drops.Add(d = new Drop { Go = go });
                }
                d.Go.transform.position = at;
                d.Go.transform.localScale = Vector3.one * Random.Range(0.1f, 0.28f);
                d.Velocity = Random.insideUnitSphere * 9f + Vector3.up * 4f + (towards - at) * 1.6f;
                d.Until = Time.time + Random.Range(0.35f, 0.7f);
                d.Go.SetActive(true);
            }
        }

        private static void MoveBlood()
        {
            foreach (Drop d in drops)
            {
                if (d.Go == null || !d.Go.activeSelf)
                {
                    continue;
                }
                if (Time.time > d.Until)
                {
                    d.Go.SetActive(false);
                    continue;
                }
                d.Velocity += Vector3.down * (30f * Time.deltaTime);
                d.Go.transform.position += d.Velocity * Time.deltaTime;
            }
        }

        public static void Clear()
        {
            if (root != null)
            {
                Object.Destroy(root);
            }
            root = null;
            tracers.Clear();
            shapes.Clear();
            drops.Clear();
            drawn.Clear();
            flyingCount = 0;
        }
    }
}
