using UnityEngine;
using UnityEngine.UI;
using ZombieWaves.Net;
using ZombieWaves.Player;

namespace ZombieWaves.UI
{
    /// <summary>
    /// Esc in the arena: Resume and Leave buttons under the HUD's "PAUSED", and the code while online
    /// (the zombies don't wait online). Lives on the network root, so it's only there when the game started from the menu.
    /// </summary>
    public class PauseMenu : MonoBehaviour
    {
        private GameObject panel;
        private Text info;
        private PlayerController player;

        public bool Visible => panel != null && panel.activeSelf;

        private void Start()
        {
            var root = MenuKit.Canvas("PauseCanvas", transform, 30);
            panel = MenuKit.Rect("Panel", root, Vector2.zero, Vector2.zero).gameObject;
            info = MenuKit.Label("Info", panel.transform, new Vector2(0f, -110f), new Vector2(1200f, 50f), "", 26, Color.white);
            MenuKit.Button("Resume", panel.transform, new Vector2(0f, -190f), new Vector2(360f, 70f), "RESUME", new Color(0.22f, 0.22f, 0.25f), () => { if (player != null) player.SetPaused(false); });
            MenuKit.Button("Leave", panel.transform, new Vector2(0f, -275f), new Vector2(360f, 70f), "LEAVE GAME", MenuKit.Blood, () => OnlineSession.Instance.Leave());
            panel.SetActive(false);
        }

        private void Update()
        {
            if (player == null)
                foreach (var p in PlayerHealth.All) if (p != null && !p.Remote) player = p.GetComponent<PlayerController>();
            bool show = player != null && player.Paused;
            if (panel.activeSelf != show) panel.SetActive(show);
            if (!show) return;
            var s = OnlineSession.Instance;
            info.text = s != null && s.InSession ? "Game code: " + s.Code + (s.IsHost ? "     Leaving ends the game for both of you" : "") : "";
        }
    }
}
