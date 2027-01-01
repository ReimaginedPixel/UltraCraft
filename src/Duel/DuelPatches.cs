using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Killcraft.Duels
{
    // The duel's hooks into ULTRAKILL. Each is put in on its own, by hand: one that an ULTRAKILL update
    // broke is missing (and said so in the log) instead of taking all of ULTRA-CRAFT's patches along.
    // None of them does anything outside a duel.
    internal static class DuelPatches
    {
        public static void Apply(Harmony harmony)
        {
            Hook(harmony, typeof(EnemyIdentifier), "DeliverDamage", prefix: nameof(DamageBefore), vital: true);
            Hook(harmony, typeof(EnemyIdentifier), "InstaKill", prefix: nameof(NotTheRival));
            Hook(harmony, typeof(EnemyIdentifier), "Death", prefix: nameof(NotTheRival));
            foreach (string own in new[] { "Awake", "Start", "Update", "FixedUpdate" })
            {
                Hook(harmony, typeof(EnemyIdentifier), own, finalizer: nameof(RivalNeverThrows), optional: true);
            }
            Hook(harmony, typeof(NewMovement), nameof(NewMovement.GetHurt), prefix: nameof(HurtBefore), postfix: nameof(HurtAfter), vital: true);
            Hook(harmony, typeof(RevolverBeam), "Start", postfix: nameof(BeamAfter));
            Hook(harmony, typeof(Explosion), "Start", postfix: nameof(ExplosionAfter));
            Hook(harmony, AccessTools.TypeByName("GameProgressSaver"), "CheckGear", postfix: nameof(EveryGun));
        }

        private static void Hook(Harmony harmony, Type type, string method, string prefix = null, string postfix = null, string finalizer = null,
            bool vital = false, bool optional = false)
        {
            string what = $"{(type != null ? type.Name : "?")}.{method}";
            bool any = false;
            // (Every overload: an update that adds one usually routes the old one through it.)
            foreach (MethodInfo m in type != null ? AccessTools.GetDeclaredMethods(type) : new List<MethodInfo>())
            {
                if (m.Name != method || m.IsGenericMethod || m.IsAbstract)
                {
                    continue;
                }
                try
                {
                    harmony.Patch(m, Own(prefix), Own(postfix), null, Own(finalizer));
                    any = true;
                }
                catch (Exception e)
                {
                    Plugin.Log.LogWarning($"duel: hooking {what}: {e.GetBaseException().Message}");
                }
            }
            if (!any && !optional)
            {
                string text = $"duel: no {what} in this version of ULTRAKILL";
                if (vital)
                {
                    Plugin.Log.LogError(text + ": duels won't work right");
                }
                else
                {
                    Plugin.Log.LogWarning(text);
                }
            }
        }

        private static HarmonyMethod Own(string name) => name == null ? null : new HarmonyMethod(AccessTools.Method(typeof(DuelPatches), name));

        // ---- the other player gets hit -------------------------------------------------------------------

        // (DeliverDamage(target, force, hitPoint, multiplier, tryForExplode, critMultiplier, ...): by place,
        // as their names may change, and the crit only if it's still there.)
        private static bool DamageBefore(EnemyIdentifier __instance, GameObject __0, Vector3 __1, Vector3 __2, float __3, object[] __args)
        {
            if (!Rival.Is(__instance))
            {
                return true;
            }
            Duel.V1Hits(__0, __1, __2, __3, __args.Length > 5 && __args[5] is float crit ? crit : 0f, __instance.hitter);
            return false;
        }

        private static bool NotTheRival(EnemyIdentifier __instance) => !Rival.Is(__instance);

        private static bool said;

        // The other player is an enemy with everything an enemy is made of taken off: what its identifier
        // misses doesn't matter.
        private static Exception RivalNeverThrows(EnemyIdentifier __instance, Exception __exception)
        {
            if (__exception == null || !Rival.Is(__instance))
            {
                return __exception;
            }
            if (!said)
            {
                said = true;
                Plugin.Log.LogInfo($"duel: the other player's identifier misses something (harmless): {__exception.Message}");
            }
            return null;
        }

        // ---- V1 gets hit ---------------------------------------------------------------------------------

        // V1 never really dies in a duel (ULTRAKILL's death restarts the level): a hit that would kill it
        // (or might, as ULTRAKILL's difficulty changes it) is let through with health to spare, and if what
        // it took would have been all of it, V1 lost the round. Dashed through, it took nothing.
        private static void HurtBefore(NewMovement __instance, int __0, out int __state)
        {
            __state = -1;
            if (Duel.InMatch && !Patches.OwnsPlayer && !__instance.dead && __0 * 2 >= __instance.hp)
            {
                __state = __instance.hp;
                __instance.hp += Spare(__0);
            }
        }

        private static int Spare(int damage) => 100 + 4 * Mathf.Max(0, damage);

        private static void HurtAfter(NewMovement __instance, int __0, int __state)
        {
            if (__state < 0)
            {
                return;
            }
            int left = __instance.hp - Spare(__0);
            __instance.hp = Mathf.Max(1, left);
            if (left <= 0)
            {
                Duel.IDied("V1 was killed");
            }
        }

        // ---- what V1 fires, for the other side to see -------------------------------------------------------

        private static void BeamAfter(RevolverBeam __instance)
        {
            if (Duel.InMatch && Duel.IAmV1)
            {
                Duel.Beam(__instance);
            }
        }

        private static void ExplosionAfter(Explosion __instance)
        {
            if (Duel.InMatch && Duel.IAmV1 && !DuelFx.IsDrawn(__instance) && !Destruction.IsFromMinecraft(__instance))
            {
                Duel.Exploded(__instance.transform.position, __instance.maxSize);
            }
        }

        // V1 fights with everything ULTRAKILL has, whatever this save has bought. (Only the answer while a
        // duel is on: nothing is written to the save.)
        private static void EveryGun(ref int __result)
        {
            if (Duel.InMatch && __result < 1)
            {
                __result = 1;
            }
        }
    }
}
