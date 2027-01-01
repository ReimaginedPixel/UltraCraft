using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Killcraft.Duels
{
    // A duel: V1 against Steve, each in their own ULTRAKILL with their own Minecraft behind it, in one
    // arena (DuelArena). This runs all of it, once a frame from Host:
    //  - the connection and the match (the host's DuelMatch decides, the guest shows what it says);
    //  - getting both into the arena, and at every round's start in place, healed and armed;
    //  - telling the other game where this fighter is and what it hit, and doing what it says back.
    // Everyone owns their own fighter: where it is, its health, and when it died. The shooter's game
    // says what was hit, as it was on the shooter's screen.
    internal static class Duel
    {
        private const float StateEvery = 1f / 30f, FlyingEvery = 1f / 20f, HitEvery = 0.05f, KeepAlive = 0.5f;
        private const float LoadingSeconds = 120f;
        private const uint OrdersId = 0x3FFFFFE0, RivalId = 0x3FFFFFE1;  // (mcmod's Duel has the same)

        private static IDuelLink link;
        private static bool hosting, greeted, heard, overSteam;
        private static DuelMatch match;  // the host's
        private static MatchState state;
        private static float connectedAt, heardAt, saidAt, stateAt, flyingAt, hitAt, now;
        private static uint tick, hitSeq;
        private static byte[] theirId = Array.Empty<byte>();
        private static readonly WireWriter w = new WireWriter();

        // ---- what the rest of ULTRA-CRAFT asks ------------------------------------------------------------

        public static bool Busy => link != null;
        public static bool Together => link != null && heard;
        public static bool InMatch => link != null && state.InArena;
        public static bool Fighting => InMatch && state.Phase == Phase.Fight;
        public static bool Hosting => hosting;
        public static bool IAmV1 => hosting == state.HostIsV1;
        public static MatchState State => state;
        public static bool IAmReady => hosting ? state.HostReady : state.GuestReady;
        public static bool TheyAreReady => hosting ? state.GuestReady : state.HostReady;
        public static int MyScore => hosting ? state.HostScore : state.GuestScore;
        public static int TheirScore => hosting ? state.GuestScore : state.HostScore;
        public static string TheirName { get; private set; } = "";
        // What the menu says under its title: waiting for someone, or why the last duel ended.
        public static string Notice { get; private set; } = "";
        public static bool NoticeIsTrouble { get; private set; }
        // What's still missing while the arena loads.
        public static string LoadingText { get; private set; } = "";
        public static bool CanInviteAgain => overSteam && hosting && !heard;

        public static float MyHealth { get; private set; } = 1f;
        public static float TheirHealth => smoother.Any ? smoother.Latest.Health : 1f;
        public static Vector3 MyFeet { get; private set; }

        // Standing still at the start, and lying dead until the next round.
        public static bool InputHeld => InMatch && (state.Phase == Phase.Loading || state.Phase == Phase.Countdown || dead);

        public static bool IsRival(EnemyIdentifier e) => Rival.Is(e);

        private static string myName;

        public static string MyName
        {
            get
            {
                if (string.IsNullOrEmpty(myName))
                {
                    myName = DuelWire.CleanName(SteamAvailable ? SteamName() : Environment.UserName);
                }
                return string.IsNullOrEmpty(myName) ? "Player" : myName;
            }
        }

        // ---- making a duel --------------------------------------------------------------------------------

        // (In methods of their own, not inlined: without ULTRAKILL's Steamworks library they can't even be
        // prepared, and only they may fail.)
        private static bool steamBroken, listening;

        public static bool SteamAvailable
        {
            get
            {
                if (steamBroken)
                {
                    return false;
                }
                try
                {
                    return SteamValid();
                }
                catch (Exception e)
                {
                    steamBroken = true;
                    Plugin.Log.LogWarning($"duel: no Steam ({e.GetBaseException().Message}): only direct connections");
                    return false;
                }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool SteamValid() => SteamDuelLink.Available;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string SteamName() => SteamDuelLink.MyName;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static IDuelLink SteamHost() => SteamDuelLink.Host();

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SteamInvite() => (link as SteamDuelLink)?.Invite();

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SteamListen() => SteamDuelLink.Listen(accepted =>
        {
            if (link != null)
            {
                Leave("");
            }
            Begin(accepted, false);
            DuelMenu.OpenSoon();
        });

        public static void InviteFriend()
        {
            if (link == null && SteamAvailable)
            {
                Try(SteamHost, true);
                overSteam = link != null;
            }
            else if (CanInviteAgain)
            {
                SteamInvite();
            }
        }

        public static void HostDirect() => Try(() =>
        {
            TcpDuelLink.ParseAddress(Plugin.DuelAddress.Value, out _, out int port);
            return TcpDuelLink.Host(port);
        }, true);

        public static void JoinDirect(string address) => Try(() => TcpDuelLink.Join(address), false);

        private static void Try(Func<IDuelLink> make, bool asHost)
        {
            if (link != null)
            {
                return;
            }
            try
            {
                Begin(make(), asHost);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"duel: {e.GetBaseException()}");
                Say("Couldn't start: " + e.GetBaseException().Message, true);
            }
        }

        private static void Begin(IDuelLink with, bool asHost)
        {
            link = with;
            hosting = asHost;
            greeted = heard = overSteam = false;
            TheirName = "";
            theirId = Array.Empty<byte>();
            match = asHost ? new DuelMatch(true, Plugin.DuelFirstTo.Value, Plugin.DuelSwapEachRound.Value) : null;
            state = match != null ? match.State : new MatchState { HostIsV1 = true, FirstTo = 5 };
            lastPhase = Phase.Lobby;
            lastRound = 0;
            smoother.Clear();
            Say(with.Status, false);
        }

        private static void Say(string text, bool trouble)
        {
            Notice = text ?? "";
            NoticeIsTrouble = trouble && Notice.Length > 0;
        }

        // ---- the lobby's buttons ---------------------------------------------------------------------------

        public static void SetReady(bool on)
        {
            if (match != null)
            {
                match.Ready(true, on);
            }
            else
            {
                Ask(on ? AskKind.Ready : AskKind.NotReady);
            }
        }

        public static void SwapSides()
        {
            if (match != null)
            {
                match.Swap();
            }
            else
            {
                Ask(AskKind.Swap);
            }
        }

        // Out of it, for whatever reason: the other side is told, and this game is as it was before.
        public static void Leave(string why, bool trouble = false)
        {
            if (link == null)
            {
                return;
            }
            bool wasInMatch = state.InArena;
            if (link.Connected)
            {
                w.Start(Msg.Bye);
                Send(true);
            }
            link.Dispose();
            link = null;
            match = null;
            state = default;
            Say(why, trouble);
            Plugin.Log.LogInfo($"duel: over ({(string.IsNullOrEmpty(why) ? "left" : why)})");
            if (wasInMatch)
            {
                Cleanup();
                // (Not when it's over because another level is on its way already.)
                if (SceneHelper.CurrentScene == DuelArena.Scene && SceneHelper.PendingScene == null)
                {
                    SceneHelper.LoadScene("Main Menu");
                }
                menuWanted = trouble;  // (it says why)
            }
        }

        private static bool menuWanted;

        private static void Cleanup()
        {
            Hold(false);
            Rival.Reset();
            DuelFx.Clear();
            DuelArena.Remove();
            bucket.Clear();
            smoother.Clear();
            pending = default;
            dead = arrived = false;
            Combat.OwnedDeath = false;
            if (previousMode >= 0)
            {
                Host.Current?.DuelMode(previousMode);
                previousMode = -1;
            }
        }

        // ---- every frame -----------------------------------------------------------------------------------

        private static Phase lastPhase;
        private static byte lastRound;
        private static int previousMode = -1;
        private static NewMovement v1;
        private static bool minecraftReady;
        private static McState mc;

        // minecraftReady: this player's Minecraft is in its world, and mc is where its player is.
        public static void Frame(Host host, NewMovement nm, bool inGame, bool loading, bool paused, bool minecraft, in McState mcState)
        {
            now = Time.unscaledTime;
            v1 = inGame ? nm : null;
            minecraftReady = minecraft;
            mc = mcState;
            if (!listening && SteamAvailable)
            {
                listening = true;
                try
                {
                    SteamListen();
                }
                catch (Exception e)
                {
                    Plugin.Log.LogWarning($"duel: Steam invites can't be answered: {e.GetBaseException().Message}");
                }
            }
            if (link != null)
            {
                Talk();
            }
            if (link != null && match != null)
            {
                match.Tick(Mathf.Min(Time.unscaledDeltaTime, 0.25f));
                if (match.Changed || now - saidAt > KeepAlive)
                {
                    state = match.Publish();
                    DuelWire.Write(w, state);
                    Send(true);
                    saidAt = now;
                }
                else
                {
                    state = match.State;
                }
            }
            else if (link != null && heard && now - saidAt > KeepAlive)
            {
                Ask(AskKind.Here);
                saidAt = now;
            }
            if (link != null && (state.Phase != lastPhase || state.Round != lastRound))
            {
                lastPhase = state.Phase;
                lastRound = state.Round;
                Entered(host, state.Phase);
            }
            if (InMatch)
            {
                InArena(host, inGame, loading, paused);
            }
            if (menuWanted && !loading && SceneHelper.CurrentScene == "Main Menu")
            {
                menuWanted = false;
                DuelMenu.OpenSoon();
            }
        }

        private static void Send(bool reliable) => link?.Send(w.Buffer, w.Length, reliable);

        private static void Ask(AskKind what)
        {
            w.Start(Msg.Ask);
            w.Byte((byte)what);
            Send(true);
        }

        private static void Talk()
        {
            link.Poll();
            if (link.Connected && !greeted)
            {
                greeted = true;
                connectedAt = heardAt = now;
                w.Start(Msg.Hello);
                w.Text(MyName);
                w.Bytes(McSave.PlayerId());
                Send(true);
            }
            while (link != null && link.Receive(out byte[] data))
            {
                var r = new WireReader(data, data.Length);
                if (!r.Ok)
                {
                    continue;
                }
                if (r.TheirVersion != DuelWire.Version)
                {
                    Leave("You have different versions of ULTRA-CRAFT: both need the same one", true);
                    return;
                }
                heardAt = now;
                Handle(r);
            }
            if (link == null)
            {
                return;
            }
            if (link.Closed)
            {
                Leave(link.Status, true);
                return;
            }
            if (!heard)
            {
                Say(link.Connected ? "Connected, saying hello" : link.Status, false);
                if (greeted && now - connectedAt > 20f)
                {
                    Leave("Your friend's game doesn't answer: do they have this version of ULTRA-CRAFT?", true);
                }
            }
            // (Loading the arena, a game can be quiet for a good while.)
            else if (now - heardAt > (state.Phase == Phase.Loading ? LoadingSeconds : 15f))
            {
                Leave("The connection was lost", true);
            }
        }

        private static void Handle(WireReader r)
        {
            switch (r.Type)
            {
                case Msg.Hello:
                    string name = r.Text();
                    byte[] id = r.Bytes();
                    if (r.Ok && !heard)
                    {
                        TheirName = name.Length > 0 ? name : "Friend";
                        theirId = id.Length == 16 ? id : Array.Empty<byte>();
                        heard = true;
                        Say("", false);
                        DuelMenu.OpenSoon();
                        Plugin.Log.LogInfo($"duel: {TheirName} is here");
                    }
                    break;
                case Msg.Match when match == null:
                    if (DuelWire.Read(r, out MatchState m))
                    {
                        state = m;
                    }
                    break;
                case Msg.Ask when match != null:
                    var what = (AskKind)r.Byte();
                    if (!r.Ok)
                    {
                        break;
                    }
                    switch (what)
                    {
                        case AskKind.Ready: match.Ready(false, true); break;
                        case AskKind.NotReady: match.Ready(false, false); break;
                        case AskKind.Swap: match.Swap(); break;
                        case AskKind.Arrived: match.Arrived(false); break;
                    }
                    break;
                case Msg.State:
                    if (DuelWire.Read(r, out FighterState s))
                    {
                        smoother.Add(now, s);
                    }
                    break;
                case Msg.Hit:
                    if (DuelWire.Read(r, out HitInfo h))
                    {
                        TakeHit(h);
                    }
                    break;
                case Msg.HitResult:
                    uint hit = r.UInt();
                    float damage = r.Float();
                    var flags = (HitFlags)r.Byte();
                    if (r.Ok)
                    {
                        HitLanded(hit, damage, (flags & HitFlags.Blocked) != 0);
                    }
                    break;
                case Msg.Died:
                    match?.Died(false);
                    if (Rival.Identifier != null)
                    {
                        DuelFx.Blood(Rival.Chest, Rival.Chest, 40);
                    }
                    break;
                case Msg.Shot:
                    Vec3 a = r.Vec(), b = r.Vec();
                    float width = r.Float();
                    if (r.Ok && DuelArena.Exists)
                    {
                        DuelFx.Shot(DuelArena.FromWire(a), DuelArena.FromWire(b), width);
                    }
                    break;
                case Msg.Blast:
                    Vec3 at = r.Vec();
                    float radius = r.Float();
                    if (r.Ok && DuelArena.Exists)
                    {
                        DuelFx.Blast(DuelArena.FromWire(at), radius * Coords.U);
                    }
                    break;
                case Msg.Flying:
                    DuelFx.Flying(r);
                    break;
                case Msg.Bye:
                    Leave($"{(TheirName.Length > 0 ? TheirName : "Your friend")} left", true);
                    break;
            }
        }

        // ---- the phases -------------------------------------------------------------------------------------

        private static bool arrived, dead, seenHalf, built;
        private static float loadingSince, readySince, arenaAskAt, placedAt;
        private static int arenaSeq, arenaAsks, kitSeq;

        private static void Entered(Host host, Phase phase)
        {
            switch (phase)
            {
                case Phase.Loading:
                    Plugin.Log.LogInfo($"duel: a match, as {(IAmV1 ? "V1" : "Steve")} against {TheirName}");
                    DuelMenu.Close();
                    Rival.Reset();
                    smoother.Clear();
                    arrived = dead = seenHalf = false;
                    loadingSince = now;
                    readySince = -1f;
                    arenaAskAt = 0f;
                    arenaAsks = 0;
                    if (previousMode < 0)
                    {
                        previousMode = host.Mode;
                    }
                    built = SceneHelper.CurrentScene == DuelArena.Scene && DuelArena.Exists && v1 != null;
                    if (!built)
                    {
                        SceneHelper.LoadScene(DuelArena.Scene);
                    }
                    else
                    {
                        // (A rematch: also gets up a Steve who died in the last round.)
                        host.DuelMode(IAmV1 ? ModeMenu.Ultrakill : ModeMenu.Minecraft);
                        DuelArena.Spawn(IAmV1, out Vector3 feet, out float yaw);
                        host.DuelPlace(v1, feet, yaw);
                    }
                    break;
                case Phase.Countdown:
                    StartRound(host);
                    break;
                case Phase.Fight:
                    Hold(false);
                    break;
                case Phase.MatchOver:
                    Plugin.Log.LogInfo($"duel: match over, {MyScore} : {TheirScore}");
                    DuelMenu.OpenSoon();
                    break;
            }
        }

        // In the arena at last: V1's half and the walls are there, this player's Minecraft built the other
        // half, and (as Steve) Minecraft has the player.
        private static void Loading(Host host, bool inGame, bool loading)
        {
            if (now - loadingSince > LoadingSeconds)
            {
                Leave("The arena didn't load: " + (LoadingText.Length > 0 ? LoadingText.ToLowerInvariant() : "no idea why"), true);
                return;
            }
            if (built && (loading || SceneHelper.CurrentScene != DuelArena.Scene))
            {
                Leave("");  // (quit from the arena while it was waiting)
                return;
            }
            if (arrived)
            {
                LoadingText = $"Waiting for {TheirName}";
                return;
            }
            if (loading || !inGame || SceneHelper.CurrentScene != DuelArena.Scene || !v1.activated)
            {
                LoadingText = "Loading the arena";
                return;
            }
            if (!DuelArena.Exists)
            {
                DuelArena.Build();
                built = true;
                DuelArena.Spawn(IAmV1, out Vector3 feet, out float yaw);
                host.DuelPlace(v1, feet, yaw);
                host.DuelMode(IAmV1 ? ModeMenu.Ultrakill : ModeMenu.Minecraft);
                return;
            }
            if (!minecraftReady)
            {
                LoadingText = "Waiting for Minecraft to start";
                readySince = -1f;
                return;
            }
            Vector3 mcAt = Coords.ToUnity(mc.X, mc.Y, mc.Z);
            bool near = (mcAt - DuelArena.Center).magnitude < 60f * Coords.U;
            seenHalf = DuelArena.MinecraftHalfThere();
            if (near && !seenHalf && now > arenaAskAt)
            {
                // (Its place has to have loaded around Minecraft's player: asked again until it's there.)
                arenaSeq++;
                arenaAsks++;
                arenaAskAt = now + 2f;
                if (arenaAsks > 3 && !ModAnswers && !McCommand.Busy)
                {
                    // An older killcraft-mc.jar knows nothing of duels: the chat does it too.
                    McCommand.Run("execute in minecraft:overworld positioned " + BlockText(Coords.OffsetX + DuelLayout.CenterX) + " " + DuelLayout.CenterY + " "
                        + BlockText(Coords.OffsetZ + DuelLayout.CenterZ) + " run function killcraft:duel/arena");
                }
            }
            bool ready = seenHalf && (IAmV1 || host.Puppet);
            LoadingText = !near ? "Minecraft's player is on its way" : !seenHalf ? "Minecraft is building its half" : "Minecraft is taking over";
            readySince = ready ? (readySince < 0f ? now : readySince) : -1f;
            if (ready && now - readySince > 0.5f)
            {
                arrived = true;
                Plugin.Log.LogInfo($"duel: in the arena after {now - loadingSince:0.0} s");
                if (match != null)
                {
                    match.Arrived(true);
                }
                else
                {
                    Ask(AskKind.Arrived);
                }
            }
        }

        private static string BlockText(double v) => Math.Round(v).ToString(System.Globalization.CultureInfo.InvariantCulture);

        private static void StartRound(Host host)
        {
            dead = false;
            bucket.Clear();
            pending = default;
            placedAt = now;
            if (v1 == null)
            {
                return;
            }
            host.DuelMode(IAmV1 ? ModeMenu.Ultrakill : ModeMenu.Minecraft);
            DuelArena.Spawn(IAmV1, out Vector3 feet, out float yaw);
            host.DuelPlace(v1, feet, yaw);
            if (IAmV1)
            {
                MakeWhole(v1);
            }
            else
            {
                kitSeq++;
                // (Without the mod's part nobody puts the inventory back afterwards: only typed where
                // every session starts with a fresh one anyway.)
                if (!ModAnswers && Plugin.FreshWorld.Value && !McCommand.Busy)
                {
                    McCommand.Run("function killcraft:duel/steve_kit");
                }
                else if (!ModAnswers)
                {
                    Plugin.Log.LogWarning("duel: no kit: this killcraft-mc.jar is older than duels; update it");
                }
            }
            Rival.Show(!IAmV1);
            Hold(true);
        }

        // V1 as new: health, hard damage, stamina and every weapon's charges.
        private static void MakeWhole(NewMovement nm)
        {
            nm.hp = 100;
            foreach (var (field, value) in new[] { ("antiHp", 0f), ("boostCharge", 300f) })
            {
                AccessTools.Field(typeof(NewMovement), field)?.SetValue(nm, value);
            }
            try
            {
                Type charges = AccessTools.TypeByName("WeaponCharges");
                object all = charges != null ? MonoSingleton.GetInstance(charges) : null;
                if (all as Object != null)
                {
                    AccessTools.Method(charges, "MaxCharges")?.Invoke(all, null);
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogDebug($"duel: weapon charges: {e.GetBaseException().Message}");
            }
        }

        private const string HoldKey = "ultracraft-duel-hold";

        // V1 stands still (it may look around); Steve's keys just aren't sent to Minecraft (Host).
        private static void Hold(bool on)
        {
            GameStateManager states = GameStateManager.Instance;
            if (states == null || states.IsStateActive(HoldKey) == on)
            {
                return;
            }
            if (on)
            {
                if (v1 == null)
                {
                    return;
                }
                states.RegisterState(new GameState(HoldKey, v1.gameObject)
                {
                    cursorLock = LockMode.Lock,
                    cameraInputLock = LockMode.Unlock,
                    playerInputLock = LockMode.Lock,
                    priority = 2,
                });
            }
            else
            {
                states.PopState(HoldKey);
            }
        }

        // ---- in the arena -----------------------------------------------------------------------------------

        private static readonly Smoother smoother = new Smoother();
        private static readonly HurtBucket bucket = new HurtBucket();

        private static void InArena(Host host, bool inGame, bool loading, bool paused)
        {
            if (state.Phase == Phase.Loading)
            {
                Loading(host, inGame, loading);
                if (link == null || !DuelArena.Exists || !inGame || loading)
                {
                    return;
                }
            }
            else if (loading || SceneHelper.CurrentScene != DuelArena.Scene)
            {
                Leave("");  // (quit to the menu, or another level)
                return;
            }
            if (v1 == null)
            {
                return;
            }
            // The other game goes on: the pause menu is only a menu here.
            if (paused)
            {
                Time.timeScale = 1f;
            }
            if (state.Phase == Phase.Countdown && Combat.OwnedDeath && now - placedAt > 1f)
            {
                StartRound(host);  // (died before it even began: that doesn't count)
            }
            if (!DuelArena.Inside(v1.transform.position) && now - placedAt > 1f && state.Phase != Phase.Loading)
            {
                // Out of the arena somehow: back to the start.
                placedAt = now;
                DuelArena.Spawn(IAmV1, out Vector3 feet, out float yaw);
                host.DuelPlace(v1, feet, yaw);
                Plugin.Log.LogInfo("duel: out of the arena; put back at the start");
            }

            FighterState me = Me(host);
            MyFeet = DuelArena.FromWire(me.Feet);
            MyHealth = me.Health;
            if (now - stateAt >= StateEvery)
            {
                stateAt = now;
                me.Tick = ++tick;
                DuelWire.Write(w, me);
                Send(false);
            }
            if (now - flyingAt >= FlyingEvery)
            {
                flyingAt = now;
                int count = IAmV1 ? V1sShots() : StevesShots();
                if (count > 0 || sentFlying)
                {
                    DuelWire.Write(w, flying, count);
                    Send(false);
                }
                sentFlying = count > 0;
            }
            FlushHits();
            if (bucket.Take(now, out HitInfo h))
            {
                HurtSteve(h);
            }

            Rival.Show(!IAmV1);
            bool there = smoother.Any && (smoother.Latest.Flags & FighterFlags.Dead) == 0;
            Rival.Place(smoother.At(now), there);
            DuelFx.Frame();
        }

        private static FighterState Me(Host host)
        {
            var s = new FighterState { Item = -1, Health = 1f };
            CameraController cc = v1.cc;
            s.Yaw = Mathf.DeltaAngle(0f, cc.rotationY);
            s.Pitch = cc.rotationX;
            if (IAmV1)
            {
                Vector3 feet = v1.transform.position - Vector3.up * Coords.FeetBelowRoot;
                // (Sliding, V1's collider is lower than its usual feet are under its middle.)
                if (v1.playerCollider != null && v1.playerCollider.enabled)
                {
                    feet.y = v1.playerCollider.bounds.min.y;
                }
                s.Feet = DuelArena.ToWire(feet);
                s.Velocity = DuelArena.DirToWire(v1.rb.velocity);
                s.Health = Mathf.Max(v1.hp, 0) / 100f;
                s.Flags = (v1.gc != null && v1.gc.onGround ? FighterFlags.Grounded : 0) | (v1.sliding ? FighterFlags.Sliding : 0) | (v1.boost ? FighterFlags.Dashing : 0);
            }
            else
            {
                s.Feet = DuelArena.ToWire(Coords.ToUnity(mc.X, mc.Y, mc.Z));
                // (Minecraft's last tick, 20 a second. A teleport isn't speed.)
                double vx = mc.CurX - mc.PrevX, vy = mc.CurY - mc.PrevY, vz = mc.CurZ - mc.PrevZ;
                if (vx * vx + vy * vy + vz * vz < 16)
                {
                    s.Velocity = new Vec3((float)vx * 20f, (float)vy * 20f, (float)-vz * 20f);
                }
                bool modSays = ModAnswers;
                s.Health = modSays ? steveHealth : 1f;
                s.Item = modSays ? steveItem : -1;
                s.Flags = ((mc.Flags & Proto.McOnGround) != 0 ? FighterFlags.Grounded : 0) | ((mc.Flags & Proto.McSneaking) != 0 ? FighterFlags.Sneaking : 0)
                    | (SteveBlocks ? FighterFlags.Blocking : 0) | (modSays && (steveFlags & 2) != 0 ? FighterFlags.Gliding : 0)
                    | (now - InputForward.LastAttackPress < 0.15f ? FighterFlags.Attacking : 0);
            }
            if (dead)
            {
                s.Flags |= FighterFlags.Dead;
                s.Health = 0f;
            }
            return s;
        }

        // ---- what's in the air ------------------------------------------------------------------------------

        private static readonly FlyingThing[] flying = new FlyingThing[DuelWire.MaxFlying];
        private static readonly Dictionary<uint, Vector3> arrowWas = new Dictionary<uint, Vector3>();
        private static readonly List<uint> arrowsNow = new List<uint>();
        private static bool sentFlying;

        private static int V1sShots()
        {
            int n = 0;
            void Each<T>(byte kind) where T : Component
            {
                if (n >= flying.Length)
                {
                    return;
                }
                foreach (T t in Object.FindObjectsOfType<T>())
                {
                    if (n >= flying.Length)
                    {
                        return;
                    }
                    var rb = t.GetComponent<Rigidbody>();
                    Vector3 v = rb != null && !rb.isKinematic ? rb.velocity : Vector3.zero;
                    flying[n++] = new FlyingThing
                    {
                        Kind = kind,
                        At = DuelArena.ToWire(t.transform.position),
                        Direction = DuelArena.DirToWire(v.sqrMagnitude > 0.01f ? v : t.transform.forward * 0.01f),
                    };
                }
            }
            // (What's worth dodging first: there's room for so many.)
            Each<Grenade>(DuelFx.Explosive);
            Each<Cannonball>(DuelFx.Cannonball);
            Each<Projectile>(DuelFx.Projectile);
            Each<Coin>(DuelFx.Coin);
            Each<Nail>(DuelFx.Nail);
            return n;
        }

        private static int StevesShots()
        {
            int n = 0;
            arrowsNow.Clear();
            if (Link.ReadWorldEntities(out Link.WorldEntity[] entities, out int count, out _, out _, out _))
            {
                for (int i = 0; i < count && n < flying.Length; i++)
                {
                    ref Link.WorldEntity e = ref entities[i];
                    if (e.Kind != 1 && e.Kind != 3)  // arrows and tridents
                    {
                        continue;
                    }
                    Vector3 at = Coords.ToUnity(e.X, e.Y, e.Z);
                    float yaw = e.Yaw * Mathf.Deg2Rad, pitch = e.Pitch * Mathf.Deg2Rad;
                    Vector3 facing = Coords.DirToUnity(Mathf.Sin(yaw) * Mathf.Cos(pitch), Mathf.Sin(pitch), Mathf.Cos(yaw) * Mathf.Cos(pitch));
                    Vector3 v = arrowWas.TryGetValue(e.Id, out Vector3 was) ? (at - was) / FlyingEvery : Vector3.zero;
                    arrowWas[e.Id] = at;
                    arrowsNow.Add(e.Id);
                    flying[n++] = new FlyingThing
                    {
                        Kind = e.Kind == 1 ? DuelFx.Arrow : DuelFx.Trident,
                        At = DuelArena.ToWire(at),
                        Direction = DuelArena.DirToWire(v.sqrMagnitude > 1f ? v : facing * 0.01f),
                    };
                }
            }
            if (arrowWas.Count > arrowsNow.Count + 32)
            {
                arrowWas.Clear();
            }
            return n;
        }

        private static float beamAt;
        private static int beams;

        public static void Beam(RevolverBeam beam)
        {
            LineRenderer line = beam != null ? beam.GetComponent<LineRenderer>() : null;
            if (line == null || line.positionCount < 2 || !DuelArena.Exists)
            {
                return;
            }
            // (At most a handful at a time: a coin trick is a dozen beams in one frame.)
            if (now - beamAt > 0.1f)
            {
                beamAt = now;
                beams = 0;
            }
            if (++beams > 8)
            {
                return;
            }
            Vector3 a = line.GetPosition(0), b = line.GetPosition(line.positionCount - 1);
            if (!line.useWorldSpace)
            {
                a = line.transform.TransformPoint(a);
                b = line.transform.TransformPoint(b);
            }
            w.Start(Msg.Shot);
            w.Vec(DuelArena.ToWire(a));
            w.Vec(DuelArena.ToWire(b));
            w.Float(Mathf.Clamp(line.widthMultiplier, 0.1f, 3f));
            Send(false);
        }

        private static Vector3 blastWas;
        private static float blastAt = -1f;

        public static void Exploded(Vector3 at, float radius)
        {
            // (One ULTRAKILL blast is several pieces at the same spot.)
            if (!DuelArena.Exists || (now - blastAt < 0.1f && (at - blastWas).sqrMagnitude < 4f))
            {
                return;
            }
            blastAt = now;
            blastWas = at;
            w.Start(Msg.Blast);
            w.Vec(DuelArena.ToWire(at));
            w.Float(Mathf.Clamp(radius / Coords.U, 0f, 40f));
            Send(true);
        }

        // ---- hits -------------------------------------------------------------------------------------------

        private static HitInfo pending;
        // How far V1 was when it hit: what it heals follows that, not where both are when the answer comes.
        private static readonly float[] hitDistance = new float[64];

        // V1's weapons hit the other player (DuelPatches: what would have been damage to an enemy).
        public static void V1Hits(GameObject target, Vector3 force, Vector3 point, float damage, float crit, string hitter)
        {
            // (As Steve, ULTRAKILL's own explosion of something Minecraft's can end up here: Minecraft's
            // hit already counted.)
            if (!Fighting || !IAmV1 || dead || !(damage > 0f))
            {
                return;
            }
            bool head = target != null && target.name == "head";
            if (head)
            {
                damage *= 1f + Mathf.Max(0f, crit);
            }
            Vector3 dir = Rival.Chest - v1.transform.position;
            bool explosion = hitter != null && hitter.IndexOf("explosion", StringComparison.OrdinalIgnoreCase) >= 0;
            if (explosion || dir.sqrMagnitude < 1e-4f)
            {
                dir = force.sqrMagnitude > 1e-4f ? force : Vector3.up;
            }
            bool melee = hitter != null && (hitter.IndexOf("punch", StringComparison.OrdinalIgnoreCase) >= 0 || hitter.IndexOf("hammer", StringComparison.OrdinalIgnoreCase) >= 0
                || hitter.IndexOf("saw", StringComparison.OrdinalIgnoreCase) >= 0);
            pending.Damage += damage;
            Vector3 push = dir.normalized * Mathf.Clamp(damage, 0.1f, 4f);
            pending.Push = new Vec3(pending.Push.X + push.x, pending.Push.Y + push.y, pending.Push.Z + push.z);
            pending.Flags |= (explosion ? HitFlags.Explosion : melee ? 0 : HitFlags.Projectile) | (head ? HitFlags.Critical : 0);
            DuelFx.Blood(DuelArena.Inside(point) ? point : Rival.Chest, Rival.Chest, head ? 6 : 3);
        }

        // (A shotgun's pellets, a nailgun's stream: what hit within a moment goes as one.)
        private static void FlushHits()
        {
            if (!(pending.Damage > 0f) || now - hitAt < HitEvery)
            {
                return;
            }
            hitAt = now;
            SendHit(pending);
            pending = default;
        }

        private static void SendHit(HitInfo h)
        {
            h.Id = ++hitSeq;
            hitDistance[h.Id % hitDistance.Length] = Vector3.Distance(MyFeet, Rival.Feet) / Coords.U;
            DuelWire.Write(w, h);
            Send(true);
        }

        // Steve's mace, sword, arrows, trident hit the other player's stand-in in Minecraft (Combat).
        public static void SteveHit(in McEvent e)
        {
            if (!Fighting || IAmV1 || dead || !(e.A > 0f))
            {
                return;
            }
            Vector3 dir = Coords.DirToUnity(e.B, 0f, e.C);
            dir = dir.sqrMagnitude > 1e-6f ? dir.normalized : Rival.Chest - MyFeet;
            dir.y = 0f;
            Vector3 push = dir.normalized * (1f + Mathf.Clamp(e.D, 0f, 3f));
            SendHit(new HitInfo
            {
                Damage = e.A,
                Push = new Vec3(push.x, 0.35f, push.z),
                Flags = ((e.Flags & Proto.HitProjectile) != 0 ? HitFlags.Projectile : 0) | ((e.Flags & Proto.HitCritical) != 0 ? HitFlags.Critical : 0)
                    | ((e.Flags & Proto.HitFire) != 0 ? HitFlags.Fire : 0),
            });
            DuelFx.Blood(Rival.Chest, Rival.Chest, 6);
        }

        private static void TakeHit(in HitInfo h)
        {
            // (Nobody is hurt in the countdown, or after the round is decided.)
            if (!Fighting || dead || v1 == null)
            {
                return;
            }
            bool blocked = false;
            if (IAmV1)
            {
                HurtV1(h);
            }
            else
            {
                Vector3 look = Quaternion.Euler(0f, v1.cc.rotationY, 0f) * Vector3.forward;
                blocked = DuelRules.ShieldBlocks(SteveBlocks, look.x, look.z, h.Push.X, h.Push.Z);
                bucket.Add(h);  // (also a blocked one: Minecraft wears the shield down and plays its sound)
            }
            w.Start(Msg.HitResult);
            w.UInt(h.Id);
            w.Float(h.Damage);
            w.Byte((byte)(blocked ? HitFlags.Blocked : 0));
            Send(true);
        }

        private static void HurtV1(in HitInfo h)
        {
            int damage = DuelRules.ToV1(h.Damage, Plugin.DuelSteveDamage.Value, Plugin.DuelMaxHit.Value);
            if (damage <= 0)
            {
                return;
            }
            int before = v1.hp;
            // (As an enemy's hit: a dash goes through it.)
            v1.GetHurt(damage, true, 1f, false, false, 0.35f, false);
            if (dead || v1.hp >= before)
            {
                return;
            }
            // (Exactly that much, whatever this player's difficulty makes of it: it's the same for both.)
            v1.hp = Mathf.Max(1, before - damage);
            var push = new Vector3(h.Push.X, h.Push.Y, h.Push.Z);
            v1.rb.AddForce(push * 12f, ForceMode.VelocityChange);
            if (damage >= before)
            {
                IDied("V1 was killed");
            }
        }

        // V1's shots on Steve, into Minecraft: as a hit from V1's stand-in, so armour, Protection, a raised
        // shield and knockback are all Minecraft's own.
        private static void HurtSteve(in HitInfo h)
        {
            if (!Fighting || IAmV1 || dead || v1 == null)
            {
                return;
            }
            float amount = DuelRules.ToSteve(h.Damage, Plugin.DuelV1Damage.Value);
            ushort kind = (h.Flags & (HitFlags.Projectile | HitFlags.Explosion)) != 0 ? Proto.HurtProjectile : Proto.HurtMelee;
            uint attacker = Rival.Identifier != null ? Combat.StandInOf(Rival.Identifier) : 0;
            Link.PushInput(Proto.InHurt, attacker != 0 ? kind : Proto.HurtOther, Mathf.RoundToInt(amount * 100f), (int)attacker, 0);
            v1.FakeHurt();
        }

        private static void HitLanded(uint id, float damage, bool blocked)
        {
            if (!Fighting || !IAmV1 || dead || v1 == null || hitSeq - id >= hitDistance.Length)
            {
                return;
            }
            int heal = DuelRules.Heal(damage, Plugin.DuelHeal.Value, hitDistance[id % hitDistance.Length], Plugin.DuelHealNear.Value, Plugin.DuelHealFar.Value, blocked);
            if (heal <= 0)
            {
                return;
            }
            DuelFx.Blood(Rival.Chest, v1.transform.position, Mathf.Clamp(heal / 2, 3, 14));
            v1.GetHealth(heal, false);
            v1.hp = Mathf.Min(v1.hp, 100);  // (ULTRAKILL's easier difficulties would let it go over)
        }

        // This player's fighter is dead: V1's last health gone (DuelPatches), or Minecraft's player died.
        public static void IDied(string how)
        {
            if (!Fighting || dead)
            {
                return;
            }
            dead = true;
            bucket.Clear();
            pending = default;
            Plugin.Log.LogInfo($"duel: {how}");
            w.Start(Msg.Died);
            Send(true);
            match?.Died(true);
            if (IAmV1)
            {
                Hold(true);
            }
        }

        // ---- Minecraft's side (mcmod's Duel) ------------------------------------------------------------------

        private static float modAt = -100f, steveHealth = 1f;
        private static int steveItem = -1;
        private static uint steveFlags;

        // killcraft-mc.jar has its part of duels (an older one doesn't).
        private static bool ModAnswers => now - modAt < 2f;

        private static bool SteveBlocks => ModAnswers ? (steveFlags & 1) != 0 : InputForward.UsingItem;

        public static void FromMinecraft(in McEvent e)
        {
            if (e.Type == Proto.EvKcDuelSelf)
            {
                modAt = Time.unscaledTime;
                steveHealth = Mathf.Max(0f, e.A);
                steveItem = (int)e.B;
                steveFlags = e.Flags;
            }
            else if (e.Type == Proto.EvKcDuelRival)
            {
                Rival.MannequinAt = Time.unscaledTime;
            }
        }

        private static readonly byte[] ordersName = Encoding.UTF8.GetBytes("ucduel");
        private static byte[] rivalName = Array.Empty<byte>(), rivalNameOf;

        public const int Records = 2;

        // For Minecraft, with the enemies (dead actors, so SkyCraft makes no stand-ins of them): where the
        // arena is and what to do there, and the other player's mannequin.
        public static int Publish(ActorRecord[] records, int count)
        {
            if (!InMatch || !DuelArena.Exists || count + Records > records.Length)
            {
                return count;
            }
            records[count++] = new ActorRecord
            {
                FormId = OrdersId,
                Flags = Proto.ActorDead,
                X = (float)Math.Round(Coords.OffsetX + DuelLayout.CenterX),
                Y = DuelLayout.CenterY,
                Z = (float)Math.Round(Coords.OffsetZ + DuelLayout.CenterZ),
                Yaw = arenaSeq,
                Width = IAmV1 ? 0f : 1f,
                Height = kitSeq,
                Name = ordersName,
            };
            if (IAmV1 && smoother.Any)
            {
                // (The newest it is, not the smoothed one a moment ago: Minecraft smooths it once more.)
                FighterState s = smoother.Latest;
                Coords.ToMc(DuelArena.FromWire(s.Feet), out double x, out double y, out double z);
                if (rivalNameOf != theirId)
                {
                    // Whose skin: their Minecraft account's id, as 22 letters (names have room for 23).
                    rivalNameOf = theirId;
                    rivalName = Encoding.UTF8.GetBytes(theirId.Length == 16
                        ? Convert.ToBase64String(theirId).TrimEnd('=').Replace('+', '-').Replace('/', '_') : "-");
                }
                records[count++] = new ActorRecord
                {
                    FormId = RivalId,
                    Flags = Proto.ActorDead,
                    X = (float)x,
                    Y = (float)y,
                    Z = (float)z,
                    Yaw = Coords.YawToMc(s.Yaw),
                    Width = Coords.PitchToMc(s.Pitch),
                    Height = s.Item,
                    Level = (ushort)s.Flags,
                    Name = rivalName,
                };
            }
            return count;
        }
    }
}
