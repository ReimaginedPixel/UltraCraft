using System;

namespace Killcraft.Duels
{
    internal enum Phase : byte
    {
        Lobby,      // picking sides, both pressing ready
        Loading,    // both games loading the arena
        Countdown,  // both at their spawn, healed, held still
        Fight,
        RoundOver,  // a moment to see who won
        MatchOver,  // ready again: a rematch (swapped sides or not)
    }

    internal enum Winner : byte
    {
        None, Host, Guest, Draw,
    }

    internal struct MatchState
    {
        public uint Seq;
        public Phase Phase;
        public byte Round, HostScore, GuestScore, FirstTo;
        public bool HostIsV1, HostReady, GuestReady;
        public Winner LastWinner;
        public float PhaseLeft;

        public bool InArena => Phase >= Phase.Loading;
    }

    // The rules of a match, run by the host only; the guest shows the state the host sends. No Unity.
    internal sealed class DuelMatch
    {
        public const float CountdownSeconds = 3f, RoundOverSeconds = 3f;
        // Both dying within this of each other is a draw (each side says itself when it died, so two
        // killing blows cross on the way).
        public const float TradeSeconds = 0.3f;

        private readonly bool swapEachRound;
        private bool hostArrived, guestArrived, hostDied, guestDied;
        private float sinceDeath = -1f;
        private MatchState s;

        public MatchState State => s;
        // Something the guest should hear about at once.
        public bool Changed { get; private set; } = true;

        public DuelMatch(bool hostIsV1, int firstTo, bool swapEachRound)
        {
            s.HostIsV1 = hostIsV1;
            s.FirstTo = (byte)Math.Max(1, Math.Min(firstTo, 50));
            this.swapEachRound = swapEachRound;
        }

        public MatchState Publish()
        {
            Changed = false;
            s.Seq++;
            return s;
        }

        private bool BetweenMatches => s.Phase == Phase.Lobby || s.Phase == Phase.MatchOver;

        public void Ready(bool host, bool on)
        {
            if (!BetweenMatches)
            {
                return;
            }
            if (host)
            {
                s.HostReady = on;
            }
            else
            {
                s.GuestReady = on;
            }
            Changed = true;
            if (s.HostReady && s.GuestReady)
            {
                s.HostScore = s.GuestScore = s.Round = 0;
                s.LastWinner = Winner.None;
                hostArrived = guestArrived = false;
                Enter(Phase.Loading, 0f);
            }
        }

        // Either player may swap between matches. Nobody stays ready for a side they didn't agree to.
        public void Swap()
        {
            if (!BetweenMatches)
            {
                return;
            }
            s.HostIsV1 = !s.HostIsV1;
            s.HostReady = s.GuestReady = false;
            Changed = true;
        }

        public void Arrived(bool host)
        {
            if (s.Phase != Phase.Loading)
            {
                return;
            }
            hostArrived |= host;
            guestArrived |= !host;
            if (hostArrived && guestArrived)
            {
                NextRound();
            }
        }

        public void Died(bool host)
        {
            if (s.Phase != Phase.Fight)
            {
                return;
            }
            hostDied |= host;
            guestDied |= !host;
            if (sinceDeath < 0f)
            {
                sinceDeath = 0f;
            }
        }

        public void PeerLeft()
        {
            s.Phase = Phase.Lobby;
            s.PhaseLeft = 0f;
            s.HostReady = s.GuestReady = false;
            Changed = true;
        }

        public void Tick(float dt)
        {
            if (s.PhaseLeft > 0f)
            {
                s.PhaseLeft = Math.Max(0f, s.PhaseLeft - dt);
            }
            switch (s.Phase)
            {
                case Phase.Countdown when s.PhaseLeft <= 0f:
                    Enter(Phase.Fight, 0f);
                    break;
                case Phase.Fight when sinceDeath >= 0f:
                    sinceDeath += dt;
                    if (sinceDeath >= TradeSeconds || (hostDied && guestDied))
                    {
                        EndRound();
                    }
                    break;
                case Phase.RoundOver when s.PhaseLeft <= 0f:
                    if (s.HostScore >= s.FirstTo || s.GuestScore >= s.FirstTo)
                    {
                        s.HostReady = s.GuestReady = false;
                        Enter(Phase.MatchOver, 0f);
                        break;
                    }
                    if (swapEachRound && s.LastWinner != Winner.Draw)
                    {
                        s.HostIsV1 = !s.HostIsV1;
                    }
                    NextRound();
                    break;
            }
        }

        private void NextRound()
        {
            s.Round++;
            hostDied = guestDied = false;
            sinceDeath = -1f;
            Enter(Phase.Countdown, CountdownSeconds);
        }

        private void EndRound()
        {
            s.LastWinner = hostDied && guestDied ? Winner.Draw : hostDied ? Winner.Guest : Winner.Host;
            if (s.LastWinner == Winner.Host)
            {
                s.HostScore++;
            }
            else if (s.LastWinner == Winner.Guest)
            {
                s.GuestScore++;
            }
            Enter(Phase.RoundOver, RoundOverSeconds);
        }

        private void Enter(Phase phase, float seconds)
        {
            s.Phase = phase;
            s.PhaseLeft = seconds;
            Changed = true;
        }
    }
}
