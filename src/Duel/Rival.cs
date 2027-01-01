using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Killcraft.Duels
{
    // The other player in this game: an ULTRAKILL "enemy" that doesn't think, moved to where the other
    // player is. Being an enemy is what makes everything work on it: V1's guns, coins, nails, fists and
    // explosions find it and hit it (DuelPatches takes the damage and sends it over), and Minecraft gets
    // its stand-in for it (Combat), so Steve's mace, sword and arrows do too.
    //
    // What it looks like comes from the games themselves. V1 is ULTRAKILL's own third-person V1, loaded
    // from the game's files. Steve is drawn by the Minecraft running behind this game: a mannequin with
    // the other player's skin (mcmod's Duel), which comes along with Minecraft's other entities.
    internal static class Rival
    {
        private const string BodyPrefab = "Assets/Prefabs/Enemies/V2.prefab";  // only its EnemyIdentifier is kept
        private const string V1Prefab = "Assets/Prefabs/Player/PlatformerController.prefab";
        private const float Height = 3.5f;

        private static EnemyIdentifier eid;
        private static GameObject root, marker;
        private static bool isV1, failed;
        private static Look v1;

        // When Minecraft last said its mannequin is there (mcmod's Duel).
        public static float MannequinAt = -100f;

        public static bool Is(EnemyIdentifier e) => e != null && e == eid;

        public static EnemyIdentifier Identifier => eid;

        public static Vector3 Feet { get; private set; }

        public static Vector3 Chest => Feet + Vector3.up * (Height * 0.6f);

        public static void Show(bool asV1)
        {
            if (root != null && isV1 == asV1)
            {
                return;
            }
            Remove();
            if (failed)
            {
                return;
            }
            isV1 = asV1;
            try
            {
                MakeBody();
            }
            catch (Exception e)
            {
                failed = true;
                Plugin.Log.LogError($"duel: couldn't make the other player ({e.GetBaseException().Message}): it can't be hit");
                Plugin.Log.LogDebug(e);
                Remove();
                return;
            }
            if (asV1)
            {
                v1 = Look.Load(root.transform);
            }
        }

        public static void Remove()
        {
            if (root != null)
            {
                Object.Destroy(root);
            }
            root = marker = null;
            eid = null;
            v1 = null;
        }

        // A new match tries again, whatever went wrong in the last one.
        public static void Reset()
        {
            Remove();
            failed = false;
            MannequinAt = -100f;
        }

        public static void Place(in FighterState s, bool visible)
        {
            if (root == null)
            {
                return;
            }
            Vector3 feet = DuelArena.FromWire(s.Feet);
            if (!isV1)
            {
                feet = WhereDrawn(feet);
            }
            Feet = feet;
            root.transform.SetPositionAndRotation(feet, Quaternion.Euler(0f, s.Yaw, 0f));
            if (root.activeSelf != visible)
            {
                root.SetActive(visible);
            }
            if (!visible)
            {
                return;
            }
            eid.health = 100f;  // (the real one is the other player's own)
            eid.dead = false;
            Track();
            v1?.Drive(s);
            // Nothing to see it by (the model didn't load, Minecraft isn't there): a plain marker.
            bool seen = isV1 ? v1 != null : Time.unscaledTime - MannequinAt < 1.5f;
            if (!seen && marker == null)
            {
                marker = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                Object.DestroyImmediate(marker.GetComponent<Collider>());
                marker.transform.SetParent(root.transform, false);
                marker.transform.localPosition = Vector3.up * (Height * 0.5f);
                marker.transform.localScale = new Vector3(1.1f, Height * 0.5f, 1.1f);
                marker.GetComponent<MeshRenderer>().sharedMaterial = DuelArena.Glow(isV1 ? DuelHud.V1Color : DuelHud.SteveColor);
            }
            if (marker != null)
            {
                marker.SetActive(!seen);
            }
        }

        // Minecraft draws its mannequin a moment behind where it's told to be (its server's ticks, then
        // its client's smoothing). What V1 aims at is the drawing, so that's where it can be hit: at the
        // mannequin's shadow, which Minecraft reports like any mob's.
        private static Vector3 WhereDrawn(Vector3 feet)
        {
            if (!Link.ReadWorldEntities(out Link.WorldEntity[] entities, out int count, out _, out _, out _))
            {
                return feet;
            }
            float best = 5f * Coords.U;
            Vector3 at = feet;
            Vector3 own = Duel.MyFeet;
            for (int i = 0; i < count; i++)
            {
                if (entities[i].Kind != 6)
                {
                    continue;
                }
                Vector3 p = Coords.ToUnity(entities[i].X, entities[i].Y, entities[i].Z);
                // (Not Minecraft's own player, who follows V1 about.)
                if ((p - own).sqrMagnitude < 0.5f * 0.5f * Coords.U * Coords.U)
                {
                    continue;
                }
                float d = Vector3.Distance(p, feet);
                if (d < best)
                {
                    best = d;
                    at = p;
                    MannequinAt = Time.unscaledTime;
                }
            }
            return at;
        }

        // ---- the body ------------------------------------------------------------------------------------

        private static void MakeBody()
        {
            GameObject prefab = AssetHelper.LoadPrefab(BodyPrefab);
            if (prefab == null)
            {
                throw new InvalidOperationException("no " + BodyPrefab);
            }
            // (Made switched off, so none of it wakes up before everything but the identifier is gone.)
            var holder = new GameObject("UltraCraft duel holder");
            holder.SetActive(false);
            GameObject copy = Object.Instantiate(prefab, holder.transform);
            eid = copy.GetComponentInChildren<EnemyIdentifier>(true);
            if (eid == null)
            {
                Object.Destroy(holder);
                throw new InvalidOperationException("no EnemyIdentifier in " + BodyPrefab);
            }
            root = eid.gameObject;
            Collider limb = root.GetComponentsInChildren<EnemyIdentifierIdentifier>(true).Select(l => l.GetComponent<Collider>()).FirstOrDefault(c => c != null && !c.isTrigger);
            int layer = limb != null ? limb.gameObject.layer : 10;

            root.transform.SetParent(holder.transform, false);
            for (int i = root.transform.childCount - 1; i >= 0; i--)
            {
                Object.DestroyImmediate(root.transform.GetChild(i).gameObject);
            }
            // (Its own collider stays: ULTRAKILL's explosions count an enemy once by it.)
            Strip(root, c => c is Transform || c is EnemyIdentifier || c is Rigidbody || (c is CapsuleCollider && c.gameObject == root));
            root.name = isV1 ? "UltraCraft duel: V1" : "UltraCraft duel: Steve";
            root.transform.localScale = Vector3.one;
            Rigidbody rb = root.GetComponent<Rigidbody>();
            if (rb == null)
            {
                rb = root.AddComponent<Rigidbody>();
            }
            rb.isKinematic = true;
            rb.useGravity = false;

            CapsuleCollider whole = root.GetComponent<CapsuleCollider>();
            if (whole == null)
            {
                whole = root.AddComponent<CapsuleCollider>();
            }
            whole.isTrigger = true;  // (it's moved by the other game: it mustn't shove V1 about)
            whole.direction = 1;
            whole.radius = 0.75f;
            whole.height = Height;
            whole.center = Vector3.up * (Height * 0.5f);

            var body = Limb("body", "Body", layer).AddComponent<CapsuleCollider>();
            body.radius = 0.75f;
            body.height = 2.9f;
            body.center = Vector3.up * 1.45f;
            var head = Limb("head", "Head", layer).AddComponent<SphereCollider>();
            head.radius = 0.55f;
            head.transform.localPosition = Vector3.up * 3.15f;
            eid.weakPoint = head.gameObject;  // (coins go for it)

            root.transform.SetParent(null, false);
            Object.Destroy(holder);
            root.SetActive(true);
        }

        private static GameObject Limb(string name, string tag, int layer)
        {
            var go = new GameObject(name) { layer = layer };
            try
            {
                go.tag = tag;
            }
            catch (UnityException)
            {
                // (no such tag in this version: no headshots)
            }
            go.transform.SetParent(root.transform, false);
            go.AddComponent<EnemyIdentifierIdentifier>().eid = eid;
            return go;
        }

        internal static void Strip(GameObject of, Func<Component, bool> keep)
        {
            // (Scripts first, then what they needed; again for what something else still held on to.)
            for (int pass = 0; pass < 4; pass++)
            {
                bool removed = false;
                foreach (Component c in of.GetComponentsInChildren<Component>(true).OrderBy(c => c is MonoBehaviour ? 0 : 1))
                {
                    if (c == null || keep(c))
                    {
                        continue;
                    }
                    Object.DestroyImmediate(c);
                    removed |= c == null;
                }
                if (!removed)
                {
                    return;
                }
            }
        }

        private static readonly System.Reflection.MethodInfo addEnemy = AccessTools.Method(typeof(EnemyTracker), "AddEnemy");
        private static float trackCheck;

        // ULTRAKILL's list of enemies is what coins, homing and Combat look through: it stays on it.
        private static void Track()
        {
            if ((trackCheck -= Time.unscaledDeltaTime) > 0f || addEnemy == null || !(MonoSingleton.GetInstance(typeof(EnemyTracker)) is EnemyTracker tracker))
            {
                return;
            }
            trackCheck = 1f;
            try
            {
                if (!tracker.GetCurrentEnemies().Contains(eid))
                {
                    addEnemy.Invoke(tracker, new object[] { eid });
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"duel: tracking the other player: {e.GetBaseException().Message}");
            }
        }

        // ---- V1, as ULTRAKILL has it ---------------------------------------------------------------------

        // Only what's seen of the game's third-person V1: its skinned body and its Animator.
        private sealed class Look
        {
            private Animator animator;
            private Transform model;
            private bool wasDashing, wasAirborne;
            private readonly HashSet<string> bools = new HashSet<string>();

            public static Look Load(Transform under)
            {
                try
                {
                    GameObject prefab = AssetHelper.LoadPrefab(V1Prefab);
                    Animator source = null;
                    int bones = 9;
                    foreach (Animator a in prefab != null ? prefab.GetComponentsInChildren<Animator>(true) : Array.Empty<Animator>())
                    {
                        foreach (SkinnedMeshRenderer s in a.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                        {
                            if (s.sharedMesh != null && s.bones.Length > bones)
                            {
                                bones = s.bones.Length;
                                source = a;
                            }
                        }
                    }
                    if (source == null)
                    {
                        throw new InvalidOperationException("no animated body in " + V1Prefab);
                    }
                    var holder = new GameObject("UltraCraft duel look");
                    holder.SetActive(false);
                    holder.transform.SetParent(under, false);
                    GameObject copy = Object.Instantiate(source.gameObject, holder.transform);
                    Strip(copy, c => c is Transform || c is Animator || c is SkinnedMeshRenderer);
                    foreach (SkinnedMeshRenderer s in copy.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    {
                        s.enabled = s.sharedMesh != null && s.bones.Length >= 10;
                        s.updateWhenOffscreen = true;
                        s.gameObject.layer = 0;
                    }
                    var look = new Look { model = copy.transform, animator = copy.GetComponent<Animator>() };
                    look.animator.applyRootMotion = false;
                    look.animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                    look.animator.updateMode = AnimatorUpdateMode.Normal;
                    look.animator.fireEvents = false;
                    look.animator.logWarnings = false;
                    copy.SetActive(true);
                    copy.transform.localPosition = Vector3.zero;
                    copy.transform.localRotation = Quaternion.identity;
                    holder.SetActive(true);
                    look.Fit(under);
                    foreach (AnimatorControllerParameter p in look.animator.parameters)
                    {
                        if (p.type == AnimatorControllerParameterType.Bool)
                        {
                            look.bools.Add(p.name);
                        }
                    }
                    return look;
                }
                catch (Exception e)
                {
                    Plugin.Log.LogWarning($"duel: ULTRAKILL's V1 model didn't load ({e.GetBaseException().Message}): a marker stands in");
                    return null;
                }
            }

            // V1's height, feet on the ground and facing forward, whatever size the level it's from has it.
            private void Fit(Transform under)
            {
                animator.Update(0f);
                Transform head = Find("spine.006", "head"), footL = Find("foot.L"), footR = Find("foot.R"), toeL = Find("toe.L"), toeR = Find("toe.R");
                if (head == null || footL == null || footR == null)
                {
                    return;
                }
                float floor = Mathf.Min(footL.position.y, footR.position.y);
                float tall = (head.position.y - floor) * 1.18f;  // (the bones go from the ankles to the neck)
                if (tall > 0.01f)
                {
                    model.localScale *= Height * 0.94f / tall;
                }
                if (toeL != null && toeR != null)
                {
                    Vector3 toes = toeL.position + toeR.position - footL.position - footR.position;
                    toes.y = 0f;
                    if (toes.sqrMagnitude > 1e-6f)
                    {
                        float turn = Mathf.Round(Vector3.SignedAngle(toes, under.forward, Vector3.up) / 90f) * 90f;
                        model.localRotation = Quaternion.Euler(0f, turn, 0f);
                    }
                }
                float ankles = Mathf.Min(footL.position.y, footR.position.y) - under.position.y;
                model.localPosition = Vector3.up * (0.25f - ankles);
            }

            private Transform Find(params string[] names) =>
                model.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => names.Any(n => string.Equals(t.name, n, StringComparison.OrdinalIgnoreCase)));

            private void Set(string name, bool on)
            {
                if (bools.Contains(name))
                {
                    animator.SetBool(name, on);
                }
            }

            // As ULTRAKILL's own third-person movement drives it.
            public void Drive(in FighterState s)
            {
                bool airborne = (s.Flags & FighterFlags.Grounded) == 0, sliding = (s.Flags & FighterFlags.Sliding) != 0, dashing = (s.Flags & FighterFlags.Dashing) != 0;
                Set("Running", s.Velocity.X * s.Velocity.X + s.Velocity.Z * s.Velocity.Z > 1f);
                Set("InAir", airborne && !sliding);
                Set("Sliding", sliding);
                if (dashing && !wasDashing)
                {
                    Play("Dash");
                }
                else if (airborne && !wasAirborne && s.Velocity.Y > 1f)
                {
                    Play("Jump");
                }
                wasDashing = dashing;
                wasAirborne = airborne;
            }

            private void Play(string state)
            {
                int hash = Animator.StringToHash(state);
                if (animator.HasState(0, hash))
                {
                    animator.Play(hash, 0, 0f);
                }
            }
        }
    }
}
