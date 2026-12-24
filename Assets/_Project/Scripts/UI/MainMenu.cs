using UnityEngine;
using UnityEngine.UI;
using ZombieWaves.Net;

namespace ZombieWaves.UI
{
    /// <summary>
    /// The first screen: play alone, host an online game (shows the code to give your friend) or join with a code.
    /// Also puts the network root in the game the first time it opens.
    /// </summary>
    public class MainMenu : MonoBehaviour
    {
        [SerializeField] private GameObject networkRootPrefab;

        private GameObject home, lobby;
        private InputField codeField;
        private Text message, codeText, playersText;
        private Button hostButton, joinButton, aloneButton, startButton;
        private float copiedUntil;

        private void Awake()
        {
            if (OnlineSession.Instance == null && networkRootPrefab != null) Instantiate(networkRootPrefab).name = networkRootPrefab.name;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            Build();
        }

        private void Build()
        {
            var root = MenuKit.Canvas("MenuCanvas", transform, 20);
            MenuKit.Fill("Back", root, new Color(0.035f, 0.035f, 0.045f));
            MenuKit.Label("Title", root, new Vector2(0f, 340f), new Vector2(1400f, 150f), "ZOMBIE WAVES", 110, MenuKit.Blood, FontStyle.Bold);
            message = MenuKit.Label("Message", root, new Vector2(0f, -360f), new Vector2(1400f, 60f), "", 28, Color.white);

            home = MenuKit.Rect("Home", root, Vector2.zero, Vector2.zero).gameObject;
            var size = new Vector2(560f, 84f);
            var grey = new Color(0.22f, 0.22f, 0.25f);
            aloneButton = MenuKit.Button("PlayAlone", home.transform, new Vector2(0f, 170f), size, "PLAY ALONE", grey, () => OnlineSession.Instance.PlayAlone());
            hostButton = MenuKit.Button("Host", home.transform, new Vector2(0f, 60f), size, "HOST ONLINE GAME", MenuKit.Blood, () => _ = OnlineSession.Instance.Host());
            codeField = MenuKit.Field("Code", home.transform, new Vector2(-105f, -80f), new Vector2(350f, 84f), "Friend's code", 6);
            joinButton = MenuKit.Button("Join", home.transform, new Vector2(180f, -80f), new Vector2(200f, 84f), "JOIN", MenuKit.Blood, () => _ = OnlineSession.Instance.Join(codeField.text));
            MenuKit.Button("Quit", home.transform, new Vector2(0f, -220f), new Vector2(260f, 64f), "QUIT", grey, Application.Quit);

            lobby = MenuKit.Rect("Lobby", root, Vector2.zero, Vector2.zero).gameObject;
            MenuKit.Label("CodeTitle", lobby.transform, new Vector2(0f, 205f), new Vector2(900f, 40f), "GAME CODE", 26, new Color(1f, 1f, 1f, 0.6f));
            codeText = MenuKit.Label("CodeText", lobby.transform, new Vector2(0f, 125f), new Vector2(900f, 120f), "", 96, Color.white, FontStyle.Bold);
            MenuKit.Button("Copy", lobby.transform, new Vector2(0f, 25f), new Vector2(260f, 60f), "COPY CODE", grey, () =>
            {
                GUIUtility.systemCopyBuffer = OnlineSession.Instance.Code;
                copiedUntil = Time.unscaledTime + 2f;
            });
            playersText = MenuKit.Label("Players", lobby.transform, new Vector2(0f, -65f), new Vector2(1200f, 60f), "", 30, Color.white);
            startButton = MenuKit.Button("Start", lobby.transform, new Vector2(0f, -160f), size, "START GAME", MenuKit.Blood, () => OnlineSession.Instance.StartGame());
            MenuKit.Button("Leave", lobby.transform, new Vector2(0f, -260f), new Vector2(260f, 64f), "LEAVE", grey, () => OnlineSession.Instance.Leave());
            Update();
        }

        private void Update()
        {
            var s = OnlineSession.Instance;
            if (s == null) return;
            bool inLobby = s.InSession;
            home.SetActive(!inLobby);
            lobby.SetActive(inLobby);
            hostButton.interactable = joinButton.interactable = aloneButton.interactable = !s.Busy;
            message.text = Time.unscaledTime < copiedUntil ? "Code copied." : s.Message;
            message.color = s.MessageIsError ? new Color(1f, 0.45f, 0.35f) : new Color(1f, 1f, 1f, 0.8f);
            if (!inLobby) return;
            codeText.text = s.Code;
            startButton.gameObject.SetActive(s.IsHost);
            playersText.text = !s.IsHost ? "You're in. Waiting for the host to start."
                : s.PlayerCount >= OnlineSession.MaxPlayers ? "Your friend is here (2 of 2)."
                : "Waiting for your friend (1 of 2). You can also start now, they can join later.";
        }
    }
}
