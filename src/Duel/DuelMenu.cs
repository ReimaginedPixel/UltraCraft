using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Killcraft.Duels
{
    // The duel menu (F10, in a level or on ULTRAKILL's main menu).
    //
    // Opened to fight a friend now. So: get the friend in, see who is who, press ready; and after a
    // match, again. The next question is always "are they ready?", so that's on their card. Left out:
    // the match's settings (the config file has them), a server list, a chat (they're on a call).
    //
    // Buttons act when the mouse is let go on them: press, drag off and let go is a way out. Nothing
    // here asks "are you sure": swapping swaps back, and after leaving an invite is two clicks.
    internal static class DuelMenu
    {
        private const string StateKey = "ultracraft-duel-menu";
        private const float Wide = 920f;

        private static readonly Color Ink = new Color(0.92f, 0.92f, 0.92f), Quiet = new Color(0.6f, 0.6f, 0.62f), Trouble = new Color(1f, 0.62f, 0.25f),
            Plain = new Color(0.17f, 0.16f, 0.19f), Loud = new Color(1f, 0.76f, 0.1f), Card = new Color(0.08f, 0.07f, 0.09f, 0.97f);

        private sealed class Button
        {
            public RectTransform Rect;
            public Image Fill;
            public Color Color;
            public Action Do;
        }

        private static GameObject root;
        private static RectTransform page;
        private static readonly List<Button> buttons = new List<Button>();
        private static Button pressed, main;
        private static Text addressText;
        private static string address, shown;
        private static float openedAt, pageAt;
        private static bool froze, hooked, wanted;

        public static bool IsOpen => root != null && root.activeSelf;

        // Opens as soon as it may: a friend is there, a match is over. (Not over the pause menu or a load.)
        public static void OpenSoon() => wanted = true;

        private static void Open()
        {
            wanted = false;
            if (IsOpen)
            {
                return;
            }
            Ensure();
            address ??= Plugin.DuelAddress.Value ?? "";
            shown = null;
            pressed = null;
            openedAt = Time.unscaledTime;
            root.SetActive(true);
        }

        public static void Close()
        {
            wanted = false;
            if (!IsOpen)
            {
                return;
            }
            root.SetActive(false);
            if (GameStateManager.Instance != null && GameStateManager.Instance.IsStateActive(StateKey))
            {
                GameStateManager.Instance.PopState(StateKey);
            }
            Freeze(false);
        }

        // In a level the game waits while this is open, as for the mode menu. Not in a duel: the other
        // player's game goes on.
        private static void Freeze(bool on)
        {
            if (on == froze || !(MonoSingleton.GetInstance(typeof(TimeController)) is TimeController time))
            {
                froze &= on;
                return;
            }
            froze = on;
            time.timeScaleModifier = on ? 0f : 1f;
            if (on)
            {
                Time.timeScale = 0f;
            }
            else
            {
                time.RestoreTime();
            }
        }

        // toggle: its key was pressed. allowed: nothing else has the screen (Host).
        public static void Frame(bool toggle, bool allowed, bool inLevel)
        {
            if (!IsOpen)
            {
                if ((toggle || wanted) && allowed)
                {
                    Open();
                }
                else
                {
                    return;
                }
                toggle = false;
            }
            Keyboard kb = Keyboard.current;
            if (toggle || !allowed || (kb != null && kb.escapeKey.wasPressedThisFrame && Time.unscaledTime - openedAt > 0.1f))
            {
                Close();
                return;
            }
            if (inLevel && GameStateManager.Instance != null && !GameStateManager.Instance.IsStateActive(StateKey))
            {
                GameStateManager.Instance.RegisterState(new GameState(StateKey, root)
                {
                    cursorLock = LockMode.Unlock,
                    cameraInputLock = LockMode.Lock,
                    playerInputLock = LockMode.Lock,
                    priority = 4,
                });
            }
            Freeze(inLevel && !Duel.InMatch);
            Build();
            Typing(kb);
            Pointer(Mouse.current);
            if (kb != null && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame) && Settled)
            {
                main?.Do();
            }
        }

        // (A match ends while both are clicking away: the first moment's clicks aren't for the menu.)
        private static bool Settled => Time.unscaledTime - openedAt > (Duel.State.Phase == Phase.MatchOver ? 0.7f : 0.1f) && Time.unscaledTime - pageAt > 0.1f;

        private static void Pointer(Mouse mouse)
        {
            if (mouse == null)
            {
                return;
            }
            Vector2 at = mouse.position.ReadValue();
            Button over = buttons.Find(b => RectTransformUtility.RectangleContainsScreenPoint(b.Rect, at, null));
            if (mouse.leftButton.wasPressedThisFrame)
            {
                pressed = Settled ? over : null;
            }
            foreach (Button b in buttons)
            {
                float k = b == pressed ? (b == over ? 0.8f : 1f) : b == over && pressed == null ? 1.25f : 1f;
                b.Fill.color = new Color(Mathf.Min(1f, b.Color.r * k), Mathf.Min(1f, b.Color.g * k), Mathf.Min(1f, b.Color.b * k), 1f);
            }
            if (mouse.leftButton.wasReleasedThisFrame)
            {
                Button b = pressed;
                pressed = null;
                if (b != null && b == over)
                {
                    b.Do();
                }
            }
        }

        // The address is the only thing to type here, so typing always goes there.
        private static void Typing(Keyboard kb)
        {
            if (kb == null || addressText == null)
            {
                return;
            }
            if (!hooked)
            {
                hooked = true;
                kb.onTextInput += c =>
                {
                    if (IsOpen && addressText != null && address.Length < 64 && c > ' ' && c < 127)
                    {
                        address += c;
                    }
                };
            }
            if (kb.backspaceKey.wasPressedThisFrame && address.Length > 0)
            {
                address = kb.ctrlKey.isPressed ? "" : address.Substring(0, address.Length - 1);
            }
            if (kb.ctrlKey.isPressed && kb.vKey.wasPressedThisFrame)
            {
                string pasted = (GUIUtility.systemCopyBuffer ?? "").Trim();
                address = pasted.Length <= 64 ? pasted : address;
            }
            bool caret = Time.unscaledTime % 1f < 0.5f;
            addressText.text = address.Length > 0 || caret ? address + (caret ? "_" : "") : "<color=#77777c>192.168.1.20</color>";
        }

        // ---- the pages ---------------------------------------------------------------------------------------

        private static void Build()
        {
            MatchState m = Duel.State;
            string now = !Duel.Busy ? $"connect|{Duel.Notice}|{Duel.SteamAvailable}"
                : !Duel.Together ? $"wait|{Duel.Notice}|{Duel.CanInviteAgain}"
                : Duel.InMatch && m.Phase != Phase.MatchOver ? "match"
                : $"lobby|{m.Phase}|{m.HostIsV1}|{m.HostReady}|{m.GuestReady}|{m.HostScore}|{m.GuestScore}|{m.FirstTo}|{Duel.TheirName}";
            if (now == shown)
            {
                return;
            }
            // (Only another page eats the clicks of its first moment, not the friend pressing ready.)
            if (shown == null || shown.Split('|')[0] != now.Split('|')[0])
            {
                pageAt = Time.unscaledTime;
            }
            shown = now;
            pressed = main = null;
            addressText = null;
            buttons.Clear();
            if (page != null)
            {
                Object.Destroy(page.gameObject);
            }
            page = new GameObject("page", typeof(RectTransform)).GetComponent<RectTransform>();
            page.SetParent(root.transform, false);
            page.sizeDelta = new Vector2(Wide, 800);
            if (!Duel.Busy)
            {
                Connect();
            }
            else if (!Duel.Together)
            {
                Waiting();
            }
            else if (Duel.InMatch && m.Phase != Phase.MatchOver)
            {
                InMatch();
            }
            else
            {
                Lobby(m);
            }
        }

        private static void Connect()
        {
            Text("DUEL", 84, Ink, 0, 300, Wide, 100);
            Text("V1 against Steve, in one arena. You and a friend, and you can swap.", 26, Quiet, 0, 232, Wide, 40);
            Text(Duel.Notice, 26, Duel.NoticeIsTrouble ? Trouble : Quiet, 0, 180, Wide, 40);
            if (Duel.SteamAvailable)
            {
                main = Push("INVITE A FRIEND", 0, 90, Wide, 100, Loud, Color.black, 40, Duel.InviteFriend);
            }
            else
            {
                Text("Steam isn't running, so no invites. An address still works:", 26, Trouble, 0, 90, Wide, 40);
            }
            Text("On the same network, or over a VPN", 24, Quiet, 0, -35, Wide, 36);
            float field = Wide - 2 * 200 - 2 * 16;
            Image box = ModeMenu.NewImage(page, "address", Card);
            Place(box.rectTransform, 0, -95, field, 70);
            addressText = Label(box.transform, "", 30, Ink, 20, 0, field - 40, 60, field);
            Push("JOIN", field + 16, -95, 200, 70, Plain, Ink, 30, () =>
            {
                Plugin.DuelAddress.Value = address;
                Duel.JoinDirect(address);
            });
            Push("HOST", field + 232, -95, 200, 70, Plain, Ink, 30, Duel.HostDirect);
            Text($"Host, and your friend types in your address (port {TcpDuelLink.DefaultPort})", 22, Quiet, 0, -155, Wide, 36);
            Footer();
        }

        private static void Waiting()
        {
            Text("DUEL", 84, Ink, 0, 300, Wide, 100);
            Text(Duel.Notice, 34, Ink, 0, 200, Wide, 50);
            float x = 0;
            if (Duel.CanInviteAgain)
            {
                main = Push("INVITE AGAIN", 0, 90, 340, 76, Plain, Ink, 30, Duel.InviteFriend);
                x = 356;
            }
            Push("CANCEL", x, 90, 240, 76, Plain, Ink, 30, () => Duel.Leave(""));
            Text("This can be closed: it opens by itself when your friend is there", 22, Quiet, 0, 20, Wide, 36);
            Footer();
        }

        private static void Lobby(in MatchState m)
        {
            bool after = m.Phase == Phase.MatchOver;
            Text(!after ? "DUEL" : Duel.MyScore > Duel.TheirScore ? $"YOU WON {Duel.MyScore} : {Duel.TheirScore}" : $"{Duel.TheirName.ToUpperInvariant()} WON {Duel.TheirScore} : {Duel.MyScore}",
                after ? 64 : 84, Ink, 0, 300, Wide, 100);
            Text(after ? "Again? Swap sides first if you like." : $"First to {m.FirstTo} rounds", 26, Quiet, 0, 232, Wide, 40);

            float half = (Wide - 20) / 2;
            Side(0, half, "V1", DuelHud.V1Color, Duel.IAmV1, "Every ULTRAKILL weapon. Heals off Steve when it's close. A dash dodges every hit.");
            Side(half + 20, half, "STEVE", DuelHud.SteveColor, !Duel.IAmV1, "Mace, wind charges, elytra, pearls, bow, trident, diamond armour. What the shield stops doesn't heal V1.");

            Push("SWAP SIDES", 0, -170, half, 76, Plain, Ink, 30, Duel.SwapSides);
            bool ready = Duel.IAmReady;
            main = ready
                ? Push("NOT READY", half + 20, -170, half, 76, Plain, Ink, 30, () => Duel.SetReady(false))
                : Push(after ? "REMATCH" : "READY", half + 20, -170, half, 76, Loud, Color.black, 34, () => Duel.SetReady(true));
            Push("LEAVE", 0, -262, 200, 56, Plain, Quiet, 24, () => Duel.Leave(""));
            Footer();
        }

        private static void Side(float x, float width, string title, Color color, bool mine, string about)
        {
            const float h = 300;
            Image card = ModeMenu.NewImage(page, title, Card);
            Place(card.rectTransform, x, 35, width, h);
            Image bar = ModeMenu.NewImage(card.transform, "bar", color);
            bar.rectTransform.anchorMin = new Vector2(0, 1);
            bar.rectTransform.anchorMax = new Vector2(1, 1);
            bar.rectTransform.pivot = new Vector2(0.5f, 1);
            bar.rectTransform.sizeDelta = new Vector2(0, mine ? 12 : 5);
            const float pad = 24;
            Label(card.transform, title, 52, color, pad, 98, width - 2 * pad, 64, width);
            Label(card.transform, mine ? Duel.MyName + "  (you)" : Duel.TheirName, 32, Ink, pad, 42, width - 2 * pad, 44, width);
            bool ready = mine ? Duel.IAmReady : Duel.TheyAreReady;
            Label(card.transform, ready ? "READY" : "not ready yet", 26, ready ? Loud : Quiet, pad, 4, width - 2 * pad, 36, width);
            Text t = Label(card.transform, about, 22, Quiet, pad, -78, width - 2 * pad, 110, width);
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.alignment = TextAnchor.UpperLeft;
        }

        private static void InMatch()
        {
            Text($"DUEL WITH {Duel.TheirName.ToUpperInvariant()}", 64, Ink, 0, 300, Wide, 100);
            Text("It goes on while you're in here.", 26, Quiet, 0, 232, Wide, 40);
            main = Push("BACK TO THE FIGHT", 0, 130, 440, 84, Loud, Color.black, 32, Close);
            Push("LEAVE THE DUEL", 456, 130, 340, 84, Plain, Ink, 30, () =>
            {
                Close();
                Duel.Leave("");
            });
        }

        private static void Footer() => Text($"{Plugin.DuelKey.Value.ToUpperInvariant()} / ESC  CLOSE", 22, Quiet, 0, -340, Wide, 36);

        // ---- pieces: x from the page's left edge, y from its middle ----------------------------------------------

        private static void Place(RectTransform r, float x, float y, float width, float height)
        {
            r.sizeDelta = new Vector2(width, height);
            r.anchoredPosition = new Vector2(x + width / 2 - Wide / 2, y);
        }

        private static void Text(string text, int size, Color c, float x, float y, float width, float height)
        {
            if (!string.IsNullOrEmpty(text))
            {
                Label(page, text, size, c, x, y, width, height, Wide);
            }
        }

        private static Text Label(Transform parent, string text, int size, Color c, float x, float y, float width, float height, float parentWidth) =>
            ModeMenu.Label(parent, text, ModeMenu.UiFont(), size, c, new Vector2(x + width / 2 - parentWidth / 2, y), new Vector2(width, height), TextAnchor.MiddleLeft);

        private static Button Push(string text, float x, float y, float width, float height, Color color, Color ink, int size, Action action)
        {
            Image fill = ModeMenu.NewImage(page, text, color);
            Place(fill.rectTransform, x, y, width, height);
            Text t = ModeMenu.Label(fill.transform, text, ModeMenu.UiFont(), size, ink, Vector2.zero, new Vector2(width, height), TextAnchor.MiddleCenter);
            if (ink == Color.black)
            {
                t.GetComponent<Shadow>().enabled = false;
            }
            var b = new Button { Rect = fill.rectTransform, Fill = fill, Color = color, Do = action };
            buttons.Add(b);
            return b;
        }

        private static void Ensure()
        {
            if (root != null)
            {
                return;
            }
            root = ModeMenu.NewCanvas("UltraCraft duel menu", 32005);
            // (Over ULTRAKILL's main menu too: what's behind isn't clicked through it.)
            root.AddComponent<GraphicRaycaster>();
            Image backdrop = ModeMenu.NewImage(root.transform, "backdrop", new Color(0f, 0f, 0f, 0.86f));
            backdrop.raycastTarget = true;
            ModeMenu.Stretch(backdrop.rectTransform);
            root.SetActive(false);
        }
    }
}
