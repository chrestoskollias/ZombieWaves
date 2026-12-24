using System;
using System.Threading.Tasks;
using Unity.Netcode;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Multiplayer;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ZombieWaves.Net
{
    /// <summary>
    /// Hosting and joining: signs in without an account, opens a session over Unity Relay and gives the 6-character
    /// code. The session starts and stops the NetworkManager by itself. Lives on the network root, which stays
    /// loaded in every scene.
    /// </summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public class OnlineSession : MonoBehaviour
    {
        public const string MenuScene = "MainMenu", ArenaScene = "Arena01";
        public const int MaxPlayers = 2;

        public static OnlineSession Instance { get; private set; }

        public ISession Session { get; private set; }
        public bool Busy { get; private set; }
        public bool InSession => Session != null;
        public bool IsHost => Session != null && Session.IsHost;
        public string Code => Session != null ? Session.Code : null;
        public int PlayerCount => Session != null ? Session.PlayerCount : 0;
        /// <summary>What to tell the player in the menu ("Connecting...", "The host left the game.").</summary>
        public string Message { get; private set; } = "";
        public bool MessageIsError { get; private set; }

        private bool leaving;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            DontDestroyOnLoad(gameObject);
        }

        private void Start()
        {
            var nm = NetworkManager.Singleton;
            if (nm == null) return;
            nm.OnClientStopped += OnStopped;
            nm.OnClientDisconnectCallback += OnPlayerGone;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            var nm = NetworkManager.Singleton;
            if (nm == null) return;
            nm.OnClientStopped -= OnStopped;
            nm.OnClientDisconnectCallback -= OnPlayerGone;
        }

        private void Say(string message, bool error = false) { Message = message; MessageIsError = error; }

        private static async Task SignIn()
        {
            if (UnityServices.State != ServicesInitializationState.Initialized)
            {
                var options = new InitializationOptions();
                string profile = Argument("-profile"); // two copies on one PC need two sign-ins
                if (profile != null) options.SetProfile(profile);
                await UnityServices.InitializeAsync(options);
            }
            if (!AuthenticationService.Instance.IsSignedIn) await AuthenticationService.Instance.SignInAnonymouslyAsync();
        }

        /// <summary>The value after a command line switch, or null.</summary>
        public static string Argument(string name)
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++) if (args[i] == name) return args[i + 1];
            return null;
        }

        public Task<bool> Host() => Run("Opening your game...", async () =>
            (ISession)await MultiplayerService.Instance.CreateSessionAsync(new SessionOptions { MaxPlayers = MaxPlayers }.WithRelayNetwork()));

        public Task<bool> Join(string code)
        {
            code = (code ?? "").Trim().ToUpperInvariant();
            if (code.Length != 6) { Say("The code has 6 letters and numbers.", true); return Task.FromResult(false); }
            return Run("Joining...", () => MultiplayerService.Instance.JoinSessionByCodeAsync(code));
        }

        private async Task<bool> Run(string doing, Func<Task<ISession>> connect)
        {
            if (Busy || InSession) return false;
            Busy = true;
            Say(doing);
            try
            {
                await SignIn();
                Session = await connect();
                Session.RemovedFromSession += OnRemoved;
                Session.Deleted += OnRemoved;
                Say("");
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Online] " + e);
                Session = null;
                Say(Explain(e), true);
                return false;
            }
            finally { Busy = false; }
        }

        private static string Explain(Exception e)
        {
            if (e is SessionException s)
                switch (s.Error)
                {
                    case SessionError.SessionNotFound:
                    case SessionError.SessionDeleted: return "No game found with that code.";
                    case SessionError.RateLimitExceeded: return "Too many tries. Wait a few seconds and try again.";
                    case SessionError.Forbidden:
                    case SessionError.NotAuthorized: return "Unity's online service refused the connection.";
                }
            string m = e.Message ?? "";
            if (m.IndexOf("full", StringComparison.OrdinalIgnoreCase) >= 0) return "That game is full (2 players).";
            if (m.IndexOf("not found", StringComparison.OrdinalIgnoreCase) >= 0) return "No game found with that code.";
            return "Couldn't connect. Check your internet connection and try again.";
        }

        /// <summary>Host: everyone goes to the arena.</summary>
        public void StartGame()
        {
            var nm = NetworkManager.Singleton;
            if (nm != null && nm.IsServer) nm.SceneManager.LoadScene(ArenaScene, LoadSceneMode.Single);
        }

        public void PlayAlone() { if (!InSession && !Busy) SceneManager.LoadScene(ArenaScene); }

        /// <summary>Leaves the game (the host closes it for both) and goes back to the menu.</summary>
        public async void Leave() => await End("");

        /// <summary>
        /// Host: the other player's game stopped. If it crashed, their place in the session is still taken;
        /// free it, so they can come back with the same code.
        /// </summary>
        private async void OnPlayerGone(ulong clientId)
        {
            var nm = NetworkManager.Singleton;
            if (leaving || !IsHost || nm == null || !nm.IsServer || clientId == NetworkManager.ServerClientId) return;
            float until = Time.realtimeSinceStartup + 2f; // leaving normally frees it by itself
            while (Time.realtimeSinceStartup < until) await Task.Yield();
            if (leaving || !IsHost || nm == null || !nm.IsListening || nm.ConnectedClientsIds.Count > 1) return;
            try
            {
                foreach (var p in new System.Collections.Generic.List<IReadOnlyPlayer>(Session.Players))
                    if (p.Id != Session.CurrentPlayer.Id) await Session.AsHost().RemovePlayerAsync(p.Id);
            }
            catch (Exception e) { Debug.LogWarning("[Online] freeing the place: " + e.Message); }
        }

        private void OnRemoved() { if (!leaving) _ = End(LostMessage(false)); }
        private void OnStopped(bool wasHost) { if (!leaving && !Busy && InSession) _ = End(LostMessage(wasHost)); }
        private static string LostMessage(bool wasHost) => wasHost ? "The connection was lost." : "The host left the game, or the connection was lost.";

        private async Task End(string message)
        {
            if (leaving) return;
            leaving = true;
            var s = Session;
            bool host = IsHost;
            Session = null;
            Say(message, message.Length > 0);
            try
            {
                if (s != null)
                {
                    s.RemovedFromSession -= OnRemoved;
                    s.Deleted -= OnRemoved;
                    if (host) await s.AsHost().DeleteAsync(); else await s.LeaveAsync();
                }
            }
            catch (Exception e) { Debug.LogWarning("[Online] leaving: " + e.Message); }
            var nm = NetworkManager.Singleton;
            if (nm != null && nm.IsListening) nm.Shutdown();
            float until = Time.realtimeSinceStartup + 3f;
            while (nm != null && (nm.IsListening || nm.ShutdownInProgress) && Time.realtimeSinceStartup < until) await Task.Yield();
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            SceneManager.LoadScene(MenuScene);
            leaving = false;
        }
    }
}
