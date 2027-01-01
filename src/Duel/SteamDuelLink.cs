using System;
using System.Threading.Tasks;
using Steamworks;
using Steamworks.Data;

namespace Killcraft.Duels
{
    // The connection over Steam: a friends-only lobby of two, and Steam's peer-to-peer messages (Steam
    // finds the way through routers, so nobody opens a port). ULTRAKILL itself has Steam running and
    // ships Facepunch.Steamworks, which this uses.
    internal sealed class SteamDuelLink : IDuelLink
    {
        private const int Channel = 27;
        // Marks a lobby as a duel's, so an invite from another multiplayer mod isn't answered by this one.
        private const string LobbyKey = "ultracraft-duel";

        private Lobby? lobby;
        private SteamId peer;
        private bool hosting, connected, closed, inviteOpened;
        private string status;
        private Task<Lobby?> creating;
        private Task<RoomEnter> joining;

        public bool Connected => connected && !closed;
        public bool Closed => closed;
        public string Status => status;

        public static bool Available => SteamClient.IsValid;
        public static string MyName => SteamClient.Name;

        // ---- invites ---------------------------------------------------------------------------------

        private static bool listening;
        private static Lobby? invitedTo;
        private static Action<SteamDuelLink> onInvite;

        // accept: called with the link to the friend whose invite was accepted in Steam.
        public static void Listen(Action<SteamDuelLink> accept)
        {
            if (listening)
            {
                return;
            }
            listening = true;
            onInvite = accept;
            SteamFriends.OnGameLobbyJoinRequested += (asked, friend) => LookAt(asked);
            SteamMatchmaking.OnLobbyDataChanged += changed =>
            {
                if (invitedTo.HasValue && invitedTo.Value.Id == changed.Id)
                {
                    invitedTo = null;
                    if (changed.GetData(LobbyKey) == DuelWire.Version.ToString())
                    {
                        onInvite(Join(changed));
                    }
                    else if (!string.IsNullOrEmpty(changed.GetData(LobbyKey)))
                    {
                        Plugin.Log.LogWarning("duel: that invite is from another version of ULTRA-CRAFT; you both need the same one");
                    }
                }
            };
            // ULTRAKILL wasn't running when the invite was accepted: Steam started it with the lobby's number.
            string[] args = Environment.GetCommandLineArgs();
            int at = Array.IndexOf(args, "+connect_lobby");
            if (at >= 0 && at + 1 < args.Length && ulong.TryParse(args[at + 1], out ulong id))
            {
                LookAt(new Lobby(id));
            }
        }

        private static void LookAt(Lobby asked)
        {
            invitedTo = asked;
            asked.Refresh();  // (what it is arrives in OnLobbyDataChanged)
        }

        // ---- the link --------------------------------------------------------------------------------

        private SteamDuelLink()
        {
            SteamNetworking.OnP2PSessionRequest += OnSession;
        }

        public static SteamDuelLink Host() => new SteamDuelLink
        {
            hosting = true,
            status = "Opening a lobby",
            creating = SteamMatchmaking.CreateLobbyAsync(2),
        };

        private static SteamDuelLink Join(Lobby to) => new SteamDuelLink
        {
            lobby = to,
            status = "Joining your friend",
            joining = to.Join(),
        };

        public void Invite()
        {
            if (hosting && lobby.HasValue)
            {
                SteamFriends.OpenGameInviteOverlay(lobby.Value.Id);
            }
        }

        private void OnSession(SteamId from)
        {
            if (!closed && InLobby(from))
            {
                SteamNetworking.AcceptP2PSessionWithUser(from);
            }
        }

        private bool InLobby(SteamId id)
        {
            if (lobby.HasValue)
            {
                foreach (Friend member in lobby.Value.Members)
                {
                    if (member.Id == id)
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        public void Poll()
        {
            if (closed)
            {
                return;
            }
            if (creating != null && creating.IsCompleted)
            {
                Lobby? made = creating.Status == TaskStatus.RanToCompletion ? creating.Result : null;
                creating = null;
                if (!made.HasValue)
                {
                    End("Steam couldn't open a lobby");
                    return;
                }
                lobby = made;
                Lobby l = made.Value;
                l.SetData(LobbyKey, DuelWire.Version.ToString());
                l.SetFriendsOnly();
                l.SetJoinable(true);
                status = "Waiting for your friend to accept";
            }
            if (joining != null && joining.IsCompleted)
            {
                bool ok = joining.Status == TaskStatus.RanToCompletion && joining.Result == RoomEnter.Success;
                joining = null;
                if (!ok)
                {
                    lobby = null;
                    End("Couldn't join: the lobby is full or gone");
                    return;
                }
            }
            if (!lobby.HasValue || joining != null)
            {
                return;
            }
            if (hosting && !inviteOpened)
            {
                inviteOpened = true;
                Invite();
            }
            if (!connected)
            {
                foreach (Friend member in lobby.Value.Members)
                {
                    if (member.Id != SteamClient.SteamId)
                    {
                        peer = member.Id;
                        connected = true;
                        status = "Connected";
                        break;
                    }
                }
            }
            else if (!InLobby(peer))
            {
                End("Your friend left");
            }
        }

        public void Send(byte[] data, int length, bool reliable)
        {
            if (Connected)
            {
                SteamNetworking.SendP2PPacket(peer, data, length, Channel, reliable ? P2PSend.Reliable : P2PSend.UnreliableNoDelay);
            }
        }

        public bool Receive(out byte[] data)
        {
            data = null;
            while (!closed && SteamNetworking.IsP2PPacketAvailable(Channel))
            {
                P2Packet? packet = SteamNetworking.ReadP2PPacket(Channel);
                if (packet.HasValue && connected && packet.Value.SteamId == peer)
                {
                    data = packet.Value.Data;
                    return true;
                }
            }
            return false;
        }

        private void End(string why)
        {
            if (closed)
            {
                return;
            }
            status = why;
            closed = true;
            SteamNetworking.OnP2PSessionRequest -= OnSession;
            // (Steam still sends what was just said, the goodbye, after the lobby is left.)
            lobby?.Leave();
            lobby = null;
        }

        public void Dispose() => End("Left the duel");
    }
}
