using System;

namespace Killcraft.Duels
{
    // How the two games' damage meets in a duel. ULTRAKILL's V1 has 100 health and Minecraft's Steve
    // 20 hearts-halves (and armour), and ULTRAKILL counts weapon damage in revolver shots. No Unity.
    internal static class DuelRules
    {
        // Minecraft damage to V1's health: scale is V1 health per point. One hit never takes more than
        // cap, so a mace falling from the sky hurts terribly without deleting a full-health V1.
        public static int ToV1(float minecraftDamage, float scale, float cap)
        {
            if (minecraftDamage <= 0f || scale <= 0f)
            {
                return 0;
            }
            return (int)Math.Max(1, Math.Round(Math.Min(minecraftDamage * scale, cap)));
        }

        // ULTRAKILL weapon damage to what Minecraft is sent, in V1-health points (SkyCraft divides by 5).
        public static float ToSteve(float ultrakillDamage, float scale) => Math.Max(0f, ultrakillDamage * scale);

        // V1 heals off Steve's blood: all of it up close, none past far, a straight line between.
        public static int Heal(float ultrakillDamage, float perDamage, float distance, float near, float far, bool blocked)
        {
            if (blocked || ultrakillDamage <= 0f || distance >= far)
            {
                return 0;
            }
            float k = distance <= near || far <= near ? 1f : (far - distance) / (far - near);
            return (int)Math.Round(ultrakillDamage * perDamage * k);
        }

        // A hit from the front is stopped by a raised shield (Minecraft's own rule: within 90 degrees of
        // where the player looks). look and push are flat directions; push goes from the attacker.
        public static bool ShieldBlocks(bool raised, float lookX, float lookZ, float pushX, float pushZ) =>
            raised && lookX * pushX + lookZ * pushZ < 0f;
    }

    // Minecraft ignores hits for half a second after one lands, and ULTRAKILL's guns hit far more often:
    // what lands meanwhile is saved up and goes in as one hit when that half second is over, so a nailgun
    // isn't worth a tenth of itself.
    internal sealed class HurtBucket
    {
        public const float Cooldown = 0.5f;

        private float waiting, until;
        private HitInfo last;

        public void Add(in HitInfo h)
        {
            waiting += h.Damage;
            HitFlags flags = h.Flags | (waiting > h.Damage ? last.Flags : HitFlags.None);
            last = h;
            last.Flags = flags;
        }

        public void Clear()
        {
            waiting = 0f;
            until = 0f;
            last = default;
        }

        public bool Take(float now, out HitInfo h)
        {
            h = last;
            if (waiting <= 0f || now < until)
            {
                return false;
            }
            h.Damage = waiting;
            waiting = 0f;
            until = now + Cooldown;
            return true;
        }
    }

    // The other fighter a moment ago, smooth: states come 30 times a second over the internet, unevenly.
    // Shown Delay behind, moved between the two states around that time, or carried on along its speed
    // for a moment when the next one is late.
    internal sealed class Smoother
    {
        public const float Delay = 0.08f, MaxAhead = 0.15f, Jump = 6f;
        private const int Kept = 32;

        private readonly (float At, FighterState S)[] states = new (float, FighterState)[Kept];
        private int count;

        public bool Any => count > 0;
        public FighterState Latest => count > 0 ? states[count - 1].S : default;

        public void Clear() => count = 0;

        // (Unreliable packets: one older than the newest is dropped.)
        public void Add(float now, in FighterState s)
        {
            if (count > 0 && unchecked((int)(s.Tick - states[count - 1].S.Tick)) <= 0)
            {
                return;
            }
            if (count == Kept)
            {
                Array.Copy(states, 1, states, 0, --count);
            }
            states[count++] = (now, s);
        }

        public FighterState At(float now)
        {
            if (count == 0)
            {
                return default;
            }
            float t = now - Delay;
            (float At, FighterState S) newest = states[count - 1];
            if (t >= newest.At)
            {
                FighterState ahead = newest.S;
                float dt = Math.Min(t - newest.At, MaxAhead);
                ahead.Feet = Along(ahead.Feet, ahead.Velocity, dt);
                return ahead;
            }
            for (int i = count - 1; i > 0; i--)
            {
                (float At, FighterState S) a = states[i - 1], b = states[i];
                if (t < a.At)
                {
                    continue;
                }
                FighterState s = b.S;
                // (A pearl, a respawn: it's there at once, not sliding through the arena.)
                float dx = b.S.Feet.X - a.S.Feet.X, dy = b.S.Feet.Y - a.S.Feet.Y, dz = b.S.Feet.Z - a.S.Feet.Z;
                if (dx * dx + dy * dy + dz * dz > Jump * Jump)
                {
                    return s;
                }
                float k = b.At - a.At > 1e-5f ? (t - a.At) / (b.At - a.At) : 1f;
                s.Feet = new Vec3(a.S.Feet.X + dx * k, a.S.Feet.Y + dy * k, a.S.Feet.Z + dz * k);
                s.Yaw = a.S.Yaw + DeltaAngle(a.S.Yaw, b.S.Yaw) * k;
                s.Pitch = a.S.Pitch + (b.S.Pitch - a.S.Pitch) * k;
                return s;
            }
            return states[0].S;
        }

        private static Vec3 Along(Vec3 p, Vec3 v, float dt) => new Vec3(p.X + v.X * dt, p.Y + v.Y * dt, p.Z + v.Z * dt);

        private static float DeltaAngle(float a, float b)
        {
            float d = (b - a) % 360f;
            return d > 180f ? d - 360f : d < -180f ? d + 360f : d;
        }
    }
}
