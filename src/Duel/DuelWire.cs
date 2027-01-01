using System;
using System.Text;

namespace Killcraft.Duels
{
    // What the two games say to each other in a duel (V1 against Steve). Plain bytes, no Unity: the
    // tests read and write it outside the game. Everything read is checked (lengths, finite numbers):
    // the other side is a friend, but a broken or older version mustn't break this one.
    internal enum Msg : byte
    {
        Hello = 1,      // name, Minecraft player's id, version: the first thing each side says
        Match = 2,      // the host's match state
        Ask = 3,        // the guest asks the host for something (Ask*)
        State = 4,      // where a fighter is, 30 times a second
        Hit = 5,        // the shooter's game hit the other fighter
        HitResult = 6,  // what that hit did (V1 heals from it)
        Died = 7,       // the sender's fighter died
        Shot = 8,       // a beam from a to b, to be drawn
        Blast = 9,      // an explosion, to be drawn
        Flying = 10,    // the sender's projectiles in the air, 20 times a second
        Bye = 11,
    }

    internal enum AskKind : byte
    {
        Ready = 1, NotReady = 2, Swap = 3, Arrived = 4,
        Here = 5,  // nothing: only that the guest is still there
    }

    [Flags]
    internal enum FighterFlags : byte
    {
        None = 0, Grounded = 1, Sliding = 2, Dashing = 4, Sneaking = 8, Blocking = 16, Gliding = 32, Dead = 64,
        Attacking = 128,
    }

    [Flags]
    internal enum HitFlags : byte
    {
        None = 0, Projectile = 1, Explosion = 2, Critical = 4, Fire = 8, Blocked = 16,
    }

    // (Places are in blocks from the arena's middle, not in a game's own units: each side has its own
    // UnitsPerBlock setting. The axes are Unity's.)
    internal struct Vec3
    {
        public float X, Y, Z;

        public Vec3(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }
    }

    internal struct FighterState
    {
        public uint Tick;
        public Vec3 Feet, Velocity;
        public float Yaw, Pitch;     // degrees, ULTRAKILL's (pitch: up is positive)
        public FighterFlags Flags;
        public float Health;         // 0..1 (over 1: absorption, overheal)
        public int Item;             // Steve: the held item's number in Minecraft's registry (-1: unknown)
    }

    internal struct HitInfo
    {
        public uint Id;
        public float Damage;         // V1 hitting: ULTRAKILL damage (a revolver shot is 1). Steve hitting: Minecraft damage
        public Vec3 Push;            // direction times strength
        public HitFlags Flags;
    }

    internal struct FlyingThing
    {
        public byte Kind;
        public Vec3 At, Direction;
    }

    internal sealed class WireWriter
    {
        private byte[] buffer = new byte[256];

        public int Length { get; private set; }
        public byte[] Buffer => buffer;

        public WireWriter Start(Msg type)
        {
            Length = 0;
            Byte(DuelWire.Magic);
            Byte(DuelWire.Version);
            Byte((byte)type);
            return this;
        }

        private void Room(int n)
        {
            if (Length + n > buffer.Length)
            {
                Array.Resize(ref buffer, Math.Max(buffer.Length * 2, Length + n));
            }
        }

        public void Byte(byte v)
        {
            Room(1);
            buffer[Length++] = v;
        }

        public void Bool(bool v) => Byte(v ? (byte)1 : (byte)0);

        public void Int(int v)
        {
            Room(4);
            for (int i = 0; i < 4; i++)
            {
                buffer[Length++] = (byte)(v >> (8 * i));
            }
        }

        public void UInt(uint v) => Int(unchecked((int)v));

        public void Float(float v) => Int(BitConverter.SingleToInt32Bits(v));

        public void Vec(Vec3 v)
        {
            Float(v.X);
            Float(v.Y);
            Float(v.Z);
        }

        public void Bytes(byte[] v)
        {
            if (v.Length > 255)
            {
                throw new ArgumentException("too long for one field", nameof(v));
            }
            Byte((byte)v.Length);
            Room(v.Length);
            Array.Copy(v, 0, buffer, Length, v.Length);
            Length += v.Length;
        }

        public void Text(string s) => Bytes(Encoding.UTF8.GetBytes(DuelWire.CleanName(s)));
    }

    // Reads stop being Ok at the first thing that isn't there or isn't a sane number; from then on
    // everything reads as zero, and the message is dropped.
    internal sealed class WireReader
    {
        private readonly byte[] data;
        private readonly int length;
        private int at;

        public bool Ok { get; private set; } = true;
        public Msg Type { get; }
        public byte TheirVersion { get; }

        public WireReader(byte[] data, int length)
        {
            this.data = data ?? Array.Empty<byte>();
            this.length = Math.Min(length, this.data.Length);
            if (Byte() != DuelWire.Magic)
            {
                Ok = false;
                return;
            }
            TheirVersion = Byte();
            Type = (Msg)Byte();
        }

        private bool Need(int n)
        {
            if (!Ok || n < 0 || at + n > length)
            {
                Ok = false;
                return false;
            }
            return true;
        }

        public byte Byte() => Need(1) ? data[at++] : (byte)0;

        public bool Bool() => Byte() != 0;

        public int Int()
        {
            if (!Need(4))
            {
                return 0;
            }
            int v = data[at] | (data[at + 1] << 8) | (data[at + 2] << 16) | (data[at + 3] << 24);
            at += 4;
            return v;
        }

        public uint UInt() => unchecked((uint)Int());

        public float Float()
        {
            float v = BitConverter.Int32BitsToSingle(Int());
            if (float.IsNaN(v) || float.IsInfinity(v) || Math.Abs(v) > 1e6f)
            {
                Ok = false;
                return 0f;
            }
            return v;
        }

        public Vec3 Vec() => new Vec3(Float(), Float(), Float());

        public byte[] Bytes()
        {
            int n = Byte();
            if (!Need(n))
            {
                return Array.Empty<byte>();
            }
            var v = new byte[n];
            Array.Copy(data, at, v, 0, n);
            at += n;
            return v;
        }

        public string Text() => DuelWire.CleanName(Encoding.UTF8.GetString(Bytes()));
    }

    internal static class DuelWire
    {
        public const byte Magic = 0xD7;
        public const byte Version = 1;
        public const int MaxFlying = 24;
        private const int MaxName = 24;

        // Names go into Unity rich text: no tags, no control characters, not endless.
        public static string CleanName(string s)
        {
            var b = new StringBuilder();
            foreach (char c in s ?? "")
            {
                if (b.Length >= MaxName)
                {
                    break;
                }
                if (!char.IsControl(c) && c != '<' && c != '>')
                {
                    b.Append(c);
                }
            }
            return b.ToString().Trim();
        }

        public static void Write(WireWriter w, in FighterState s)
        {
            w.Start(Msg.State);
            w.UInt(s.Tick);
            w.Vec(s.Feet);
            w.Vec(s.Velocity);
            w.Float(s.Yaw);
            w.Float(s.Pitch);
            w.Byte((byte)s.Flags);
            w.Float(s.Health);
            w.Int(s.Item);
        }

        public static bool Read(WireReader r, out FighterState s)
        {
            s = new FighterState
            {
                Tick = r.UInt(),
                Feet = r.Vec(),
                Velocity = r.Vec(),
                Yaw = r.Float(),
                Pitch = r.Float(),
                Flags = (FighterFlags)r.Byte(),
                Health = r.Float(),
                Item = r.Int(),
            };
            s.Health = Math.Max(0f, Math.Min(s.Health, 4f));
            return r.Ok;
        }

        public static void Write(WireWriter w, in HitInfo h)
        {
            w.Start(Msg.Hit);
            w.UInt(h.Id);
            w.Float(h.Damage);
            w.Vec(h.Push);
            w.Byte((byte)h.Flags);
        }

        public static bool Read(WireReader r, out HitInfo h)
        {
            h = new HitInfo { Id = r.UInt(), Damage = r.Float(), Push = r.Vec(), Flags = (HitFlags)r.Byte() };
            return r.Ok && h.Damage >= 0f;
        }

        public static void Write(WireWriter w, FlyingThing[] things, int count)
        {
            count = Math.Min(count, MaxFlying);
            w.Start(Msg.Flying);
            w.Byte((byte)count);
            for (int i = 0; i < count; i++)
            {
                w.Byte(things[i].Kind);
                w.Vec(things[i].At);
                w.Vec(things[i].Direction);
            }
        }

        public static int Read(WireReader r, FlyingThing[] things)
        {
            int count = Math.Min((int)r.Byte(), Math.Min(things.Length, MaxFlying));
            for (int i = 0; i < count; i++)
            {
                things[i] = new FlyingThing { Kind = r.Byte(), At = r.Vec(), Direction = r.Vec() };
            }
            return r.Ok ? count : 0;
        }

        public static void Write(WireWriter w, in MatchState m)
        {
            w.Start(Msg.Match);
            w.UInt(m.Seq);
            w.Byte((byte)m.Phase);
            w.Byte(m.Round);
            w.Byte(m.HostScore);
            w.Byte(m.GuestScore);
            w.Byte(m.FirstTo);
            w.Bool(m.HostIsV1);
            w.Bool(m.HostReady);
            w.Bool(m.GuestReady);
            w.Byte((byte)m.LastWinner);
            w.Float(m.PhaseLeft);
        }

        public static bool Read(WireReader r, out MatchState m)
        {
            m = new MatchState
            {
                Seq = r.UInt(),
                Phase = (Phase)r.Byte(),
                Round = r.Byte(),
                HostScore = r.Byte(),
                GuestScore = r.Byte(),
                FirstTo = r.Byte(),
                HostIsV1 = r.Bool(),
                HostReady = r.Bool(),
                GuestReady = r.Bool(),
                LastWinner = (Winner)r.Byte(),
                PhaseLeft = r.Float(),
            };
            return r.Ok && m.Phase <= Phase.MatchOver && m.LastWinner <= Winner.Draw;
        }
    }
}
