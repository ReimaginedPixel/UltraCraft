using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Killcraft.Duels;

internal static class Program
{
    private static int failed, passed;

    private static void Check(bool ok, string what)
    {
        if (ok)
        {
            passed++;
            return;
        }
        failed++;
        Console.WriteLine("  FAIL  " + what);
    }

    private static int Main()
    {
        Wire();
        Match();
        Rules();
        Smooth();
        Layout();
        Direct();
        Console.WriteLine($"{passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    private static void Wire()
    {
        var w = new WireWriter();
        var s = new FighterState
        {
            Tick = 4000000000, Feet = new Vec3(2000.5f, 200f, -3f), Velocity = new Vec3(1, -2, 3), Yaw = 271f, Pitch = -12f,
            Flags = FighterFlags.Blocking | FighterFlags.Grounded, Health = 0.75f, Item = 1189,
        };
        DuelWire.Write(w, s);
        var r = new WireReader(w.Buffer, w.Length);
        Check(r.Type == Msg.State && DuelWire.Read(r, out FighterState t) && t.Equals(s), "a fighter's state comes back the same");
        for (int cut = 0; cut < w.Length; cut++)
        {
            Check(!DuelWire.Read(new WireReader(w.Buffer, cut), out FighterState _), $"a state cut off at {cut} bytes is refused");
        }
        s.Feet.X = float.NaN;
        DuelWire.Write(w, s);
        Check(!DuelWire.Read(new WireReader(w.Buffer, w.Length), out FighterState _), "a position that isn't a number is refused");

        var h = new HitInfo { Id = 7, Damage = 12.5f, Push = new Vec3(0, 1, 0), Flags = HitFlags.Critical };
        DuelWire.Write(w, h);
        Check(DuelWire.Read(new WireReader(w.Buffer, w.Length), out HitInfo h2) && h2.Equals(h), "a hit comes back the same");
        h.Damage = -5f;
        DuelWire.Write(w, h);
        Check(!DuelWire.Read(new WireReader(w.Buffer, w.Length), out HitInfo _), "a hit that heals is refused");

        var things = Enumerable.Range(0, 60).Select(i => new FlyingThing { Kind = (byte)i, At = new Vec3(i, 0, 0) }).ToArray();
        DuelWire.Write(w, things, things.Length);
        var back = new FlyingThing[DuelWire.MaxFlying];
        Check(DuelWire.Read(new WireReader(w.Buffer, w.Length), back) == DuelWire.MaxFlying && back[23].At.X == 23f, "only so many projectiles are sent");
        Check(w.Length < 1200, $"a full list of projectiles fits one packet ({w.Length} bytes)");

        var m = new DuelMatch(true, 5, false).Publish();
        DuelWire.Write(w, m);
        Check(DuelWire.Read(new WireReader(w.Buffer, w.Length), out MatchState m2) && m2.Equals(m), "the match comes back the same");

        w.Start(Msg.Hello);
        w.Text("<color=red>Bad\nName</color> that goes on and on");
        string name = new WireReader(w.Buffer, w.Length).Text();
        Check(!name.Contains('<') && !name.Contains('\n') && name.Length <= 24, $"names are cleaned ('{name}')");

        var random = new Random(1);
        for (int i = 0; i < 20000; i++)
        {
            var junk = new byte[random.Next(0, 80)];
            random.NextBytes(junk);
            if (junk.Length > 2)
            {
                junk[0] = DuelWire.Magic;
            }
            var j = new WireReader(junk, junk.Length);
            DuelWire.Read(j, out FighterState _);
            DuelWire.Read(new WireReader(junk, junk.Length), out MatchState _);
            DuelWire.Read(new WireReader(junk, junk.Length), back);
            new WireReader(junk, junk.Length).Text();
        }
        Check(true, "junk never throws");
    }

    private static void Run(DuelMatch m, float seconds)
    {
        for (float t = 0; t < seconds; t += 1f / 60f)
        {
            m.Tick(1f / 60f);
        }
    }

    private static DuelMatch Fighting(int firstTo, bool swapEachRound = false)
    {
        var m = new DuelMatch(true, firstTo, swapEachRound);
        m.Ready(true, true);
        m.Ready(false, true);
        m.Arrived(true);
        m.Arrived(false);
        Run(m, DuelMatch.CountdownSeconds + 0.1f);
        return m;
    }

    private static void Match()
    {
        var m = new DuelMatch(true, 3, false);
        m.Ready(true, true);
        Check(m.State.Phase == Phase.Lobby, "one player ready isn't enough");
        m.Swap();
        Check(!m.State.HostIsV1 && !m.State.HostReady, "swapping sides takes ready back");
        m.Swap();
        m.Ready(true, true);
        m.Ready(false, true);
        Check(m.State.Phase == Phase.Loading, "both ready: to the arena");
        m.Swap();
        Check(m.State.HostIsV1, "no swapping during a match");
        m.Arrived(true);
        m.Arrived(true);
        Check(m.State.Phase == Phase.Loading, "waits for both to be there");
        m.Arrived(false);
        Check(m.State.Phase == Phase.Countdown && m.State.Round == 1, "both there: round 1");
        m.Died(true);
        Run(m, DuelMatch.CountdownSeconds + 0.1f);
        Check(m.State.Phase == Phase.Fight, "the countdown ends, and dying in it doesn't count");
        m.Died(false);
        Run(m, 0.1f);
        Check(m.State.Phase == Phase.Fight, "a moment for a trade");
        Run(m, 0.3f);
        Check(m.State.Phase == Phase.RoundOver && m.State.HostScore == 1 && m.State.LastWinner == Winner.Host, "the one still standing scores");

        m = Fighting(2);
        m.Died(true);
        m.Died(false);
        Run(m, 0.05f);
        Check(m.State.LastWinner == Winner.Draw && m.State.HostScore == 0 && m.State.GuestScore == 0, "both dying is a draw");
        for (int i = 0; i < 2; i++)
        {
            Run(m, DuelMatch.RoundOverSeconds + DuelMatch.CountdownSeconds + 0.2f);
            m.Died(true);
            Run(m, 0.4f);
        }
        Run(m, DuelMatch.RoundOverSeconds + 0.1f);
        Check(m.State.Phase == Phase.MatchOver && m.State.GuestScore == 2, "first to 2 ends the match");
        m.Swap();
        m.Ready(true, true);
        m.Ready(false, true);
        Check(m.State.Phase == Phase.Loading && !m.State.HostIsV1 && m.State.GuestScore == 0, "a rematch, sides swapped, from 0");
        m.PeerLeft();
        Check(m.State.Phase == Phase.Lobby, "the other one leaving ends it");

        m = Fighting(5, swapEachRound: true);
        m.Died(false);
        Run(m, 0.4f + DuelMatch.RoundOverSeconds + 0.1f);
        Check(m.State.Phase == Phase.Countdown && !m.State.HostIsV1, "sides swap each round when asked to");
    }

    private static void Rules()
    {
        Check(DuelRules.ToV1(10f, 3.5f, 90f) == 35, "a sword hit");
        Check(DuelRules.ToV1(60f, 3.5f, 90f) == 90, "a huge mace smash stops at the cap");
        Check(DuelRules.ToV1(0.01f, 3.5f, 90f) == 1 && DuelRules.ToV1(0f, 3.5f, 90f) == 0, "small hits count, none doesn't");
        Check(DuelRules.Heal(3f, 10f, 2f, 6f, 14f, false) == 30, "point blank heals in full");
        Check(DuelRules.Heal(3f, 10f, 10f, 6f, 14f, false) == 15, "halfway out heals half");
        Check(DuelRules.Heal(3f, 10f, 14f, 6f, 14f, false) == 0 && DuelRules.Heal(3f, 10f, 2f, 6f, 14f, true) == 0, "far off or blocked heals nothing");
        Check(DuelRules.ShieldBlocks(true, 0, 1, 0, -1) && !DuelRules.ShieldBlocks(true, 0, 1, 0, 1) && !DuelRules.ShieldBlocks(false, 0, 1, 0, -1), "a shield blocks from the front only");

        var b = new HurtBucket();
        float total = 0f;
        int hits = 0;
        for (float t = 0f; t < 3f; t += 0.05f)
        {
            if (t < 2f)
            {
                b.Add(new HitInfo { Damage = 1f });
            }
            if (b.Take(t, out HitInfo h))
            {
                total += h.Damage;
                hits++;
            }
        }
        Check(Math.Abs(total - 40f) < 0.01f || Math.Abs(total - 41f) < 0.01f, $"no nail is lost to Minecraft's half second ({total})");
        Check(hits <= 6, $"and never two hits within it ({hits})");
    }

    private static void Smooth()
    {
        var s = new Smoother();
        for (uint i = 0; i < 10; i++)
        {
            s.Add(i * 0.033f, new FighterState { Tick = i, Feet = new Vec3(i, 0, 0), Velocity = new Vec3(30, 0, 0), Yaw = i % 2 == 0 ? 359f : 1f });
        }
        float x = s.At(0.033f * 5.5f + Smoother.Delay).Feet.X;
        Check(Math.Abs(x - 5.5f) < 0.01f, $"between two states ({x})");
        float yaw = s.At(0.033f * 4.5f + Smoother.Delay).Yaw;
        Check(Math.Abs(((yaw % 360f) + 360f) % 360f) < 0.1f || Math.Abs(yaw - 360f) < 0.1f, $"turning past north takes the short way ({yaw})");
        float ahead = s.At(100f).Feet.X;
        Check(Math.Abs(ahead - (9f + 30f * Smoother.MaxAhead)) < 0.01f, $"carries on only for a moment ({ahead})");
        s.Add(1f, new FighterState { Tick = 3 });
        Check(s.Latest.Tick == 9, "late packets are dropped");
        s.Add(1f, new FighterState { Tick = 10, Feet = new Vec3(500, 0, 0) });
        Check(s.At(0.9f + Smoother.Delay).Feet.X == 500f, "a teleport doesn't slide");
    }

    private static void Layout()
    {
        var solid = new HashSet<(int, int, int)>();
        foreach (DuelLayout.Piece p in DuelLayout.Half)
        {
            Check(p.Out0 >= 0 && p.Out1 > p.Out0 && p.Y1 > p.Y0 && p.Z1 > p.Z0, "every piece has a size, on its own half");
            Check((p.Out1 - p.Out0) * (p.Y1 - p.Y0) * (p.Z1 - p.Z0) <= 32768, "every piece is one /fill");
            for (int o = p.Out0; o < p.Out1; o++)
            {
                for (int y = p.Y0; y < p.Y1; y++)
                {
                    for (int z = p.Z0; z < p.Z1; z++)
                    {
                        solid.Add((o, y, z));
                    }
                }
            }
        }
        bool Standable(int o, int y, int z) => solid.Contains((o, y - 1, z)) && !solid.Contains((o, y, z)) && !solid.Contains((o, y + 1, z));
        Check(Standable(DuelLayout.SpawnOut, 0, DuelLayout.SpawnZ), "the spawn is on the floor, in the open");
        // Everywhere Minecraft's player can walk and jump (one block up) from the spawn.
        var seen = new HashSet<(int, int, int)> { (DuelLayout.SpawnOut, 0, DuelLayout.SpawnZ) };
        var queue = new Queue<(int, int, int)>(seen);
        while (queue.Count > 0)
        {
            var (o, y, z) = queue.Dequeue();
            foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                for (int up = 1; up >= -8; up--)
                {
                    var n = (o + dx, y + up, z + dz);
                    if (Standable(n.Item1, n.Item2, n.Item3))
                    {
                        if (seen.Add(n))
                        {
                            queue.Enqueue(n);
                        }
                        break;
                    }
                }
            }
        }
        Check(seen.Contains((20, 6, -12)), "the tower can be climbed without tricks");
        Check(seen.Contains((20, 6, 12)), "so can the balcony");
        Check(seen.Contains((0, 0, 5)), "and the middle line reached");
        string f = DuelLayout.ArenaFunction();
        Check(f.Split('\n').Where(l => l.StartsWith("fill ")).All(l => l.Split(' ').Length == 8), "every fill has its two corners and a block");
        Check(!f.Contains("~-0") && !f.Contains("  "), "no odd coordinates");
        int clear = DuelLayout.HalfLength * (DuelLayout.WallHeight + 7) * DuelLayout.HalfWidth * 2;
        Check(clear <= 32768, $"the clearing fill is within Minecraft's limit ({clear})");
    }

    private static void Direct()
    {
        TcpDuelLink.ParseAddress(" 192.168.1.5:4000 ", out string host, out int port);
        Check(host == "192.168.1.5" && port == 4000, "an address with a port");
        TcpDuelLink.ParseAddress("192.168.1.5", out host, out port);
        Check(host == "192.168.1.5" && port == TcpDuelLink.DefaultPort, "and without");

        const int testPort = 27991;
        TcpDuelLink a = TcpDuelLink.Host(testPort), b = TcpDuelLink.Join("127.0.0.1:" + testPort);
        Check(Until(() => a.Connected && b.Connected), $"two sides connect ({a.Status} / {b.Status})");
        var w = new WireWriter();
        for (int i = 0; i < 500; i++)
        {
            DuelWire.Write(w, new HitInfo { Id = (uint)i, Damage = i });
            a.Send(w.Buffer, w.Length, true);
        }
        int next = 0;
        bool inOrder = true;
        Until(() =>
        {
            while (b.Receive(out byte[] data))
            {
                inOrder &= DuelWire.Read(new WireReader(data, data.Length), out HitInfo h) && h.Id == next;
                next++;
            }
            return next == 500;
        });
        Check(inOrder && next == 500, $"everything arrives in order ({next})");
        w.Start(Msg.Bye);
        b.Send(w.Buffer, w.Length, true);
        b.Dispose();
        Check(Until(() => a.Closed), "one leaving closes the other");
        Check(a.Receive(out byte[] bye) && new WireReader(bye, bye.Length).Type == Msg.Bye, "after its goodbye arrived");
        a.Dispose();

        TcpDuelLink nobody = TcpDuelLink.Join("127.0.0.1:1");
        Check(Until(() => nobody.Closed), "nobody there: closed, not stuck");
        nobody.Dispose();
        TcpDuelLink waiting = TcpDuelLink.Host(testPort + 1);
        waiting.Dispose();
        TcpDuelLink again = TcpDuelLink.Host(testPort + 1);
        Check(!again.Closed, "hosting again on the same port works");
        again.Dispose();
    }

    private static bool Until(Func<bool> done)
    {
        for (int i = 0; i < 300; i++)
        {
            if (done())
            {
                return true;
            }
            Thread.Sleep(10);
        }
        return done();
    }
}
