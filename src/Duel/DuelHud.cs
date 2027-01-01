using UnityEngine;
using UnityEngine.UI;

namespace Killcraft.Duels
{
    // Over the fight, two looks' worth: who's ahead and who's closer to dying (at the top, you on the
    // left), and in the middle what's happening when nobody fights (loading, the countdown, who took the
    // round). Everything else is ULTRAKILL's or Minecraft's own HUD.
    internal static class DuelHud
    {
        public static readonly Color V1Color = new Color(1f, 0.18f, 0.18f), SteveColor = new Color(0.37f, 0.83f, 0.37f);
        private const float BarWidth = 430f;

        private sealed class Side
        {
            public Text Name;
            public Image Fill;
            public RectTransform Bar;
            public float Shown = 1f;
        }

        private static GameObject root, top;
        private static readonly Side[] sides = new Side[2];
        private static Text score, big, small;
        private static float fightAt = -100f;
        private static Phase was;

        public static void Frame()
        {
            bool on = Duel.InMatch && !DuelMenu.IsOpen;
            if (!on)
            {
                if (root != null && root.activeSelf)
                {
                    root.SetActive(false);
                }
                was = Duel.State.Phase;
                return;
            }
            Ensure();
            root.SetActive(true);
            MatchState m = Duel.State;
            if (m.Phase != was)
            {
                if (m.Phase == Phase.Fight)
                {
                    fightAt = Time.unscaledTime;
                }
                was = m.Phase;
            }
            top.SetActive(m.Phase != Phase.Loading);
            score.text = $"{Duel.MyScore} : {Duel.TheirScore}";
            Show(sides[0], Duel.MyName, Duel.MyHealth, Duel.IAmV1);
            Show(sides[1], Duel.TheirName, Duel.TheirHealth, !Duel.IAmV1);

            string middle = "", under = "";
            Color color = Color.white;
            switch (m.Phase)
            {
                case Phase.Loading:
                    under = Duel.LoadingText;
                    break;
                case Phase.Countdown:
                    middle = Mathf.Max(1, Mathf.CeilToInt(m.PhaseLeft)).ToString();
                    under = Duel.IAmV1 ? "YOU ARE V1" : "YOU ARE STEVE";
                    color = Duel.IAmV1 ? V1Color : SteveColor;
                    break;
                case Phase.Fight when Time.unscaledTime - fightAt < 0.7f:
                    middle = "FIGHT";
                    break;
                case Phase.RoundOver:
                    bool draw = m.LastWinner == Winner.Draw, mine = m.LastWinner == (Duel.Hosting ? Winner.Host : Winner.Guest);
                    middle = draw ? "DRAW" : mine ? "YOUR ROUND" : $"{Duel.TheirName.ToUpperInvariant()}'S ROUND";
                    color = draw ? Color.white : mine == Duel.IAmV1 ? V1Color : SteveColor;
                    break;
            }
            big.text = middle;
            big.color = color;
            small.text = under;
        }

        private static void Show(Side s, string name, float health, bool v1)
        {
            s.Name.text = name;
            s.Shown = Mathf.MoveTowards(s.Shown, Mathf.Clamp01(health), Time.unscaledDeltaTime * 3f);
            s.Fill.color = v1 ? V1Color : SteveColor;
            s.Bar.sizeDelta = new Vector2(BarWidth * s.Shown, 18);
        }

        private static void Ensure()
        {
            if (root != null)
            {
                return;
            }
            Font font = ModeMenu.UiFont();
            root = ModeMenu.NewCanvas("UltraCraft duel", 32000);
            top = new GameObject("top", typeof(RectTransform));
            top.transform.SetParent(root.transform, false);
            var r = top.GetComponent<RectTransform>();
            r.anchorMin = r.anchorMax = new Vector2(0.5f, 1f);
            r.sizeDelta = Vector2.zero;
            r.anchoredPosition = new Vector2(0, -52);
            score = ModeMenu.Label(r, "", font, 46, Color.white, Vector2.zero, new Vector2(160, 60), TextAnchor.MiddleCenter);
            for (int i = 0; i < 2; i++)
            {
                // (Both bars start at the score and get shorter away from it.)
                float dir = i == 0 ? -1f : 1f, near = 90f;
                var side = sides[i] = new Side();
                side.Name = ModeMenu.Label(r, "", font, 26, Color.white, new Vector2(dir * (near + BarWidth / 2), 18), new Vector2(BarWidth, 34),
                    i == 0 ? TextAnchor.MiddleRight : TextAnchor.MiddleLeft);
                Image back = ModeMenu.NewImage(r, "bar", new Color(0f, 0f, 0f, 0.6f));
                back.rectTransform.sizeDelta = new Vector2(BarWidth, 18);
                back.rectTransform.anchoredPosition = new Vector2(dir * (near + BarWidth / 2), -12);
                side.Fill = ModeMenu.NewImage(back.transform, "fill", Color.white);
                side.Bar = side.Fill.rectTransform;
                side.Bar.anchorMin = side.Bar.anchorMax = side.Bar.pivot = new Vector2(i == 0 ? 1f : 0f, 0.5f);
                side.Bar.anchoredPosition = Vector2.zero;
            }
            big = ModeMenu.Label(root.transform, "", font, 120, Color.white, new Vector2(0, 170), new Vector2(1600, 160), TextAnchor.MiddleCenter);
            small = ModeMenu.Label(root.transform, "", font, 34, Color.white, new Vector2(0, 70), new Vector2(1600, 60), TextAnchor.MiddleCenter);
        }
    }
}
