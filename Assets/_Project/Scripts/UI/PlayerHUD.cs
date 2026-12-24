using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using ZombieWaves.Combat;
using ZombieWaves.Interaction;
using ZombieWaves.Player;
using ZombieWaves.PowerUps;
using ZombieWaves.Rounds;
using ZombieWaves.Weapons;

namespace ZombieWaves.UI
{
    /// <summary>
    /// Simple greybox HUD built from code: crosshair that opens with spread, hit marker,
    /// ammo counter, health bar, interact prompt with hold bar, downed and pause screens.
    /// Only reads from the gameplay scripts, never changes them.
    /// </summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public class PlayerHUD : MonoBehaviour
    {
        [SerializeField] private PlayerController player;
        [SerializeField] private WeaponController weapons;
        [SerializeField] private PlayerHealth playerHealth;
        [SerializeField] private PlayerInteractor interactor;
        [SerializeField] private PlayerPoints points;
        [SerializeField] private RoundManager rounds;
        [SerializeField] private PowerUpManager powerUps;
        private Text powerUpBannerText, powerUpTimersText;
        // grenades (above the ammo panel) and the flashbang white-out
        private ThrowableInventory throwables;
        private ThrowController throwing;
        private GameObject throwRow;
        private Image lethalIcon, tacticalIcon, flashWhite;
        private Text lethalCount, tacticalCount, cookText;
        private string powerUpMessage;
        private float powerUpBannerUntil;

        private Canvas canvas;
        private RectTransform[] crossBars = new RectTransform[4];
        private CanvasGroup crossGroup;
        private CanvasGroup aimReticleGroup;   // third person: shown while aiming (no gun sights to look through)
        private RectTransform aimRing;
        private CanvasGroup hitGroup;
        private Image[] hitBars = new Image[4];
        private Text magText, reserveText, weaponText, statusText, promptText, centerText, pointsText, pointsGainText;
        private Text roundText, bannerText, gameOverText;
        private Image gameOverBack;
        private string bannerMessage;
        private float bannerUntil;
        private float pointsGainUntil;
        private int pointsGainTotal;
        private RectTransform pipRow;
        private Image[] pips;
        private Image magBarBack, magBarFill;
        private CanvasGroup reloadGroup;
        private Image reloadFill;
        private const int MaxPips = 40;          // magazines bigger than this show a bar instead
        public static readonly Color UpgradedColor = new Color(0.78f, 0.45f, 1f);
        private static readonly Color AmmoWhite = new Color(0.95f, 0.95f, 0.95f);
        private static readonly Color AmmoLow = new Color(1f, 0.3f, 0.25f);
        private static readonly Color PipSpent = new Color(1f, 1f, 1f, 0.15f);

        // read-only view of what the HUD shows (used by the automated play test)
        public string MagazineShown => magText != null ? magText.text : "";
        public string ReserveShown => reserveText != null ? reserveText.text : "";
        public string StatusShown => statusText != null ? statusText.text : "";
        /// <summary>How visible the crosshair is (0 hidden, 1 shown). It hides while aiming down sights.</summary>
        public float CrosshairShown => crossGroup != null ? crossGroup.alpha : 0f;
        /// <summary>How visible the aim reticle is (0 hidden, 1 shown). It shows while aiming in third person.</summary>
        public float AimReticleShown => aimReticleGroup != null ? aimReticleGroup.alpha : 0f;
        /// <summary>The aim reticle's centre on screen, in pixels.</summary>
        public Vector2 AimReticleScreenPosition => aimRing != null ? (Vector2)RectTransformUtility.WorldToScreenPoint(null, aimRing.position) : Vector2.zero;
        /// <summary>The aim reticle ring's diameter on screen, in pixels (it shows the current spread).</summary>
        public float AimReticleDiameter => aimRing != null && canvas != null ? aimRing.rect.width * canvas.scaleFactor : 0f;
        public bool ReloadWheelVisible => reloadGroup != null && reloadGroup.alpha > 0.5f;
        public float ReloadWheelFill => reloadFill != null ? reloadFill.fillAmount : 0f;
        public int PipsLit { get; private set; }
        public int PipsShown { get; private set; }
        private Image healthFill, holdFill, holdBack, downedTint, damageFlash;
        // revive system: own bleed-out bar, spectator text, markers over downed teammates
        private Image bleedBack, bleedFill;
        private Text spectateText;
        private PlayerPerks perks;
        private readonly Image[] perkIcons = new Image[PlayerPerks.MaxPerks];
        private readonly Text[] perkLabels = new Text[PlayerPerks.MaxPerks];
        /// <summary>The perk icons as drawn, e.g. "IH,QH" (for tests).</summary>
        public string PerksShown
        {
            get
            {
                var parts = new List<string>();
                for (int i = 0; i < perkIcons.Length; i++)
                    if (perkIcons[i] != null && perkIcons[i].enabled) parts.Add(perkLabels[i].text);
                return string.Join(",", parts);
            }
        }
        private PlayerSpectator spectator;
        private readonly List<RectTransform> markers = new List<RectTransform>();
        private readonly List<Image> markerFills = new List<Image>();
        private readonly List<Text> markerTexts = new List<Text>();
        private RectTransform hudRoot;
        /// <summary>The bleed-out bar's fill as drawn (for tests); 0 when hidden.</summary>
        public float BleedBarShown => bleedFill != null && bleedFill.enabled ? bleedFill.fillAmount : 0f;
        public bool BleedBarVisible => bleedFill != null && bleedFill.enabled;
        public string SpectateTextShown => spectateText != null && spectateText.enabled ? spectateText.text : "";
        public int TeammateMarkersShown { get; private set; }
        private float hitUntil, damageUntil;
        private Font font;

        private void Start()
        {
            if (player == null) player = GetComponent<PlayerController>();
            if (weapons == null) weapons = GetComponent<WeaponController>();
            if (playerHealth == null) playerHealth = GetComponent<PlayerHealth>();
            if (interactor == null) interactor = GetComponent<PlayerInteractor>();
            if (points == null) points = GetComponent<PlayerPoints>();
            spectator = GetComponent<PlayerSpectator>();
            perks = GetComponent<PlayerPerks>();
            throwables = GetComponent<ThrowableInventory>();
            throwing = GetComponent<ThrowController>();
            if (rounds == null) rounds = FindAnyObjectByType<RoundManager>();
            if (powerUps == null) powerUps = FindAnyObjectByType<PowerUpManager>();
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            Build();
            if (points != null) points.Changed += OnPointsChanged;
            if (weapons != null) { weapons.Hit += OnHit; weapons.KillConfirmed += OnKillConfirmed; }
            if (playerHealth != null) playerHealth.Health.Damaged += OnDamaged;
            if (rounds != null)
            {
                rounds.RoundStarted += OnRoundStarted;
                rounds.RoundCleared += OnRoundCleared;
            }
            if (powerUps != null) powerUps.Collected += OnPowerUpCollected;
        }

        private void OnPowerUpCollected(PowerUpType type, PlayerController by)
        {
            powerUpMessage = PowerUpManager.DisplayName(type).ToUpperInvariant() + "!";
            powerUpBannerUntil = Time.time + 2.5f;
        }

        // read-only view of the power-up display (used by the automated play test)
        public string PowerUpBannerShown => powerUpBannerText != null && powerUpBannerText.enabled ? powerUpBannerText.text : "";
        public string PowerUpTimersShown => powerUpTimersText != null ? powerUpTimersText.text : "";
        public string WeaponNameShown => weaponText != null ? weaponText.text : "";
        public Color WeaponNameColor => weaponText != null ? weaponText.color : Color.clear;

        private void OnRoundStarted(int round) => ShowBanner("ROUND " + round, 3f);
        private void OnRoundCleared(int round) => ShowBanner("ROUND " + round + " SURVIVED", 3f);

        private void ShowBanner(string message, float seconds)
        {
            bannerMessage = message;
            bannerUntil = Time.time + seconds;
        }

        // read-only view of the round display (used by the automated play test)
        public string RoundShown => roundText != null ? roundText.text : null;
        public string BannerShown => bannerText != null ? bannerText.text : null;
        public bool GameOverVisible => gameOverText != null && gameOverText.enabled;
        public string GameOverShown => GameOverVisible ? gameOverText.text : null;

        private void OnDestroy()
        {
            if (weapons != null) { weapons.Hit -= OnHit; weapons.KillConfirmed -= OnKillConfirmed; }
            if (points != null) points.Changed -= OnPointsChanged;
            if (playerHealth != null && playerHealth.Health != null) playerHealth.Health.Damaged -= OnDamaged;
            if (rounds != null) { rounds.RoundStarted -= OnRoundStarted; rounds.RoundCleared -= OnRoundCleared; }
            if (powerUps != null) powerUps.Collected -= OnPowerUpCollected;
            if (canvas != null) Destroy(canvas.gameObject);
        }

        private void OnHit(ShotHit hit)
        {
            if (!hit.HitDamageable) return;
            hitUntil = Time.time + 0.12f;
            Color c = hit.Killed ? new Color(1f, 0.2f, 0.2f) : hit.Headshot ? new Color(1f, 0.85f, 0.2f) : Color.white;
            foreach (var b in hitBars) b.color = c;
        }

        private void OnKillConfirmed()
        {
            hitUntil = Time.time + 0.18f;
            foreach (var b in hitBars) b.color = new Color(1f, 0.2f, 0.2f);
        }

        private void OnDamaged(DamageInfo info, float left) => damageUntil = Time.time + 0.35f;

        private void OnPointsChanged(int amount, int total, string reason)
        {
            if (amount <= 0) return;
            // Gains close together add up into one "+N" pop.
            if (Time.time > pointsGainUntil) pointsGainTotal = 0;
            pointsGainTotal += amount;
            pointsGainUntil = Time.time + 1.0f;
        }

        public string PointsShown => pointsText != null ? pointsText.text : null;

        private void Update()
        {
            if (canvas == null) return;
            var w = weapons != null ? weapons.Current : null;

            // ---- crosshair
            float aim = weapons != null ? weapons.AimAmount : 0f;
            bool sprint = player != null && player.Motor.IsSprinting;
            bool dead = playerHealth != null && playerHealth.IsDead;
            bool noAim = sprint || w == null || dead || (weapons != null && weapons.ReviveBusy) || (rounds != null && rounds.CurrentPhase == RoundManager.Phase.GameOver);
            bool hideCross = aim > 0.5f || noAim;
            crossGroup.alpha = Mathf.MoveTowards(crossGroup.alpha, hideCross ? 0f : 1f, Time.deltaTime * 10f);
            // Third person has no gun sights to look through, so aiming brings up a reticle instead.
            bool showReticle = aim > 0.5f && !noAim && weapons != null && weapons.CameraBehindPlayer;
            aimReticleGroup.alpha = Mathf.MoveTowards(aimReticleGroup.alpha, showReticle ? 1f : 0f, Time.deltaTime * 10f);
            float spread = weapons != null ? weapons.CurrentSpread : 1f;
            float fov = player != null && player.Look.Camera != null ? player.Look.Camera.fieldOfView : 75f;
            float gap = Mathf.Tan(spread * Mathf.Deg2Rad) / Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad) * (Screen.height * 0.5f);
            gap = Mathf.Clamp(gap, 4f, 120f) / canvas.scaleFactor;
            crossBars[0].anchoredPosition = new Vector2(0f, gap + 7f);
            crossBars[1].anchoredPosition = new Vector2(0f, -gap - 7f);
            crossBars[2].anchoredPosition = new Vector2(-gap - 7f, 0f);
            crossBars[3].anchoredPosition = new Vector2(gap + 7f, 0f);
            float ring = Mathf.Clamp(gap * 2f + 6f / canvas.scaleFactor, 22f, 160f);
            aimRing.sizeDelta = new Vector2(ring, ring);
            hitGroup.alpha = Time.time < hitUntil ? 1f : 0f;

            // ---- ammo panel (bottom right) and reload wheel
            UpdateAmmo(dead ? null : w);
            UpdateThrowables(dead);
            UpdateScope(dead);

            // ---- health
            if (playerHealth != null)
            {
                healthFill.fillAmount = playerHealth.Health.Normalized;
                healthFill.color = Color.Lerp(new Color(0.85f, 0.15f, 0.1f), new Color(0.85f, 0.85f, 0.85f), playerHealth.Health.Normalized);
            }
            damageFlash.color = new Color(0.6f, 0f, 0f, Time.time < damageUntil ? 0.35f * (damageUntil - Time.time) / 0.35f : 0f);

            // ---- points (bottom left, above health)
            if (points != null)
            {
                pointsText.text = points.Points.ToString();
                float left = pointsGainUntil - Time.time;
                pointsGainText.text = left > 0f ? "+" + pointsGainTotal : "";
                pointsGainText.color = new Color(1f, 0.85f, 0.3f, Mathf.Clamp01(left / 0.4f));
            }

            // ---- power-ups: "MAX AMMO!" when one is picked up, and the timed ones counting down
            if (powerUpBannerText != null)
            {
                float bl = powerUpBannerUntil - Time.time;
                powerUpBannerText.enabled = bl > 0f;
                powerUpBannerText.text = bl > 0f ? powerUpMessage : "";
                if (bl > 0f) powerUpBannerText.color = new Color(1f, 0.85f, 0.25f, Mathf.Clamp01(bl / 0.5f));
                var parts = new List<string>(2);
                if (powerUps != null && powerUps.DoublePointsActive) parts.Add("DOUBLE POINTS " + Mathf.CeilToInt(powerUps.DoublePointsLeft));
                if (powerUps != null && powerUps.InstantKillActive) parts.Add("INSTANT KILL " + Mathf.CeilToInt(powerUps.InstantKillLeft));
                powerUpTimersText.text = string.Join("     ", parts);
            }

            // ---- perk icons (right of the points), in the order bought
            for (int i = 0; i < perkIcons.Length; i++)
            {
                bool show = perks != null && i < perks.Count && !dead;
                perkIcons[i].enabled = show;
                perkLabels[i].enabled = show;
                if (!show) continue;
                var pk = perks.Owned[i];
                perkIcons[i].color = PlayerPerks.PerkColor(pk);
                perkLabels[i].text = PlayerPerks.Short(pk);
            }

            // ---- prompt
            string prompt = interactor != null ? interactor.Prompt : null;
            promptText.text = prompt ?? "";
            bool showHold = interactor != null && interactor.HoldProgress > 0.01f;
            holdBack.enabled = showHold; holdFill.enabled = showHold;
            if (showHold) holdFill.fillAmount = interactor.HoldProgress;

            // ---- downed / pause
            string center = "";
            bool downed = playerHealth != null && playerHealth.State != PlayerHealth.LifeState.Alive;
            bool isDowned = playerHealth != null && playerHealth.IsDowned;
            if (isDowned)
                center = playerHealth.BeingRevived ? "BEING REVIVED" : "YOU ARE DOWN";
            if (player != null && player.Paused) center = "PAUSED\n<size=22>Press Esc to resume</size>";
            bool gameOver = rounds != null && rounds.CurrentPhase == RoundManager.Phase.GameOver;
            centerText.text = gameOver ? "" : center;
            // spectating: a light tint only, so you can still watch your teammate
            downedTint.color = new Color(0.5f, 0f, 0f, gameOver || !downed ? 0f : dead ? 0.12f : 0.35f);

            // ---- bleed-out bar: drains while you are down (faster in later rounds), pauses while being revived
            bool showBleed = isDowned && !gameOver;
            bleedBack.enabled = showBleed; bleedFill.enabled = showBleed;
            if (showBleed)
            {
                float f = playerHealth.BleedOutFraction;
                bleedFill.fillAmount = f;
                bleedFill.color = playerHealth.BeingRevived ? new Color(1f, 0.85f, 0.3f)
                    : Color.Lerp(new Color(0.9f, 0.08f, 0.05f), new Color(0.95f, 0.45f, 0.1f), f);
            }

            // ---- spectating after bleeding out
            bool spectating = dead && !gameOver;
            spectateText.enabled = spectating;
            if (spectating)
            {
                string who = spectator != null && spectator.Target != null ? "Spectating " + spectator.Target.name : "Spectating";
                spectateText.text = "<size=40><color=#E8241A>YOU BLED OUT</color></size>\n"
                    + "<color=#EEEEEE>" + who + "</color>\n"
                    + "<size=20><color=#CCCCCC>Your team can bring you back at the Revive machine.   Fire: next teammate</color></size>";
            }
            healthFill.enabled = !dead;

            UpdateTeammateMarkers(gameOver);

            UpdateRounds(gameOver);
        }

        /// <summary>Red marker with a bleed-out bar over every downed teammate, so you can find and revive them.</summary>
        private void UpdateTeammateMarkers(bool gameOver)
        {
            var cam = player != null ? player.Look.Camera : null;
            int shown = 0;
            if (cam != null && !gameOver)
            {
                foreach (var p in PlayerHealth.All)
                {
                    if (p == null || p == playerHealth || !p.IsDowned) continue;
                    Vector3 world = p.transform.position + Vector3.up * 1.1f;
                    Vector3 sp = cam.WorldToScreenPoint(world);
                    if (sp.z <= 0.1f) continue; // behind the camera
                    if (shown >= markers.Count) AddMarker();
                    var m = markers[shown];
                    m.gameObject.SetActive(true);
                    float scale = canvas.scaleFactor > 0f ? canvas.scaleFactor : 1f;
                    m.anchoredPosition = new Vector2(sp.x, sp.y) / scale;
                    markerFills[shown].fillAmount = p.BleedOutFraction;
                    markerFills[shown].color = p.BeingRevived ? new Color(1f, 0.85f, 0.3f) : new Color(0.9f, 0.1f, 0.05f);
                    markerTexts[shown].text = (p.BeingRevived ? "REVIVING " : "REVIVE ") + p.name + "\n<size=14>" + Mathf.RoundToInt(Vector3.Distance(cam.transform.position, world)) + " m</size>";
                    shown++;
                }
            }
            for (int i = shown; i < markers.Count; i++) markers[i].gameObject.SetActive(false);
            TeammateMarkersShown = shown;
        }

        private void AddMarker()
        {
            var m = MakeRect("DownedMarker" + markers.Count, hudRoot, Vector2.zero, Vector2.zero, Vector2.zero, new Vector2(120f, 60f));
            var icon = MakeImage("Icon", m, Half, Half, new Vector2(0f, 8f), new Vector2(18f, 18f), new Color(0.9f, 0.1f, 0.05f));
            icon.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
            MakeImage("BarBack", m, Half, Half, new Vector2(0f, -8f), new Vector2(84f, 8f), new Color(0f, 0f, 0f, 0.6f));
            var fill = MakeImage("BarFill", m, Half, Half, new Vector2(0f, -8f), new Vector2(80f, 5f), new Color(0.9f, 0.1f, 0.05f));
            MakeFilled(fill);
            var text = MakeText("Name", m, Half, new Vector2(0f, 34f), new Vector2(240f, 30f), 16, TextAnchor.MiddleCenter);
            markers.Add(m); markerFills.Add(fill); markerTexts.Add(text);
        }

        private void UpdateRounds(bool gameOver)
        {
            if (rounds == null)
            {
                roundText.text = ""; bannerText.text = "";
                gameOverText.enabled = false; gameOverBack.enabled = false;
                return;
            }
            // Round number, big and red, bottom left above the points
            roundText.text = rounds.Round > 0 ? rounds.Round.ToString() : "";

            string banner = "";
            if (rounds.CurrentPhase == RoundManager.Phase.Starting)
                banner = "GET READY\n<size=26>Round 1 starts in " + Mathf.CeilToInt(rounds.PhaseTimeLeft) + "</size>";
            else if (Time.time < bannerUntil)
                banner = bannerMessage;
            else if (rounds.CurrentPhase == RoundManager.Phase.Intermission)
                banner = "<size=26>Round " + (rounds.Round + 1) + " starts in " + Mathf.CeilToInt(rounds.PhaseTimeLeft) + "</size>";
            bannerText.text = gameOver ? "" : banner;

            gameOverText.enabled = gameOver;
            gameOverBack.enabled = gameOver;
            if (gameOver)
            {
                int kills = points != null ? points.Kills : 0;
                int pts = points != null ? points.Points : 0;
                // Base size is small so blank lines stay small; each line sets its own size.
                gameOverText.text = "<size=76>GAME OVER</size>\n"
                    + "<size=40><color=#EEEEEE>You reached round " + rounds.LastGameRound + "</color></size>\n"
                    + "<color=#CCCCCC>Kills: " + kills + "      Points: " + pts + "</color>\n"
                    + "<color=#CCCCCC>Best: round " + rounds.BestRound + "</color>\n"
                    + "\n"
                    + "<color=#FFD95A>Press Enter to play again</color>";
            }
        }

        private void UpdateAmmo(WeaponInstance w)
        {
            ammoPanel.SetActive(w != null);
            if (w == null)
            {
                statusText.text = "";
                reloadGroup.alpha = 0f;
                PipsLit = PipsShown = 0;
                return;
            }

            var def = w.Definition;
            bool low = w.AmmoInMagazine <= Mathf.Max(1, def.magazineSize / 4);
            weaponText.text = def.displayName.ToUpperInvariant();
            weaponText.color = def.IsUpgraded ? UpgradedColor : new Color(0.85f, 0.85f, 0.85f); // upgraded guns show in purple
            magText.text = w.AmmoInMagazine.ToString();
            magText.color = low ? AmmoLow : AmmoWhite;
            reserveText.text = "/ " + w.ReserveAmmo;
            reserveText.color = w.ReserveAmmo == 0 ? AmmoLow : new Color(0.8f, 0.8f, 0.8f);

            // one bullet icon per round in the magazine; a bar for big magazines (LMG)
            int size = def.magazineSize;
            bool usePips = size <= MaxPips;
            magBarBack.enabled = magBarFill.enabled = !usePips;
            PipsShown = usePips ? size : 0;
            PipsLit = usePips ? Mathf.Min(w.AmmoInMagazine, size) : 0;
            for (int i = 0; i < pips.Length; i++)
            {
                bool shown = usePips && i < size;
                pips[i].enabled = shown;
                if (!shown) continue;
                // index 0 is the right-most icon; rounds are spent from the left
                bool lit = i < w.AmmoInMagazine;
                pips[i].color = lit ? (low ? AmmoLow : AmmoWhite) : PipSpent;
            }
            if (!usePips)
            {
                magBarFill.fillAmount = size > 0 ? (float)w.AmmoInMagazine / size : 0f;
                magBarFill.color = low ? AmmoLow : AmmoWhite;
            }

            // reload wheel replaces the "reloading" text
            bool reloading = weapons.IsReloading;
            reloadGroup.alpha = reloading ? 1f : 0f;
            if (reloading)
            {
                float t = weapons.ReloadProgress;
                // shotguns load shell by shell: the wheel shows how full the tube is
                if (def.reloadOneAtATime && size > 0) t = Mathf.Clamp01((w.AmmoInMagazine + t) / size);
                reloadFill.fillAmount = t;
            }

            string status = "";
            if (!reloading)
            {
                if (w.IsEmpty) status = "NO AMMO";
                else if (w.AmmoInMagazine == 0) status = "PRESS R TO RELOAD";
                else if (low) status = "LOW AMMO";
            }
            statusText.text = status;
        }

        // ------------------------------------------------------------------ building the UI

        private void Build()
        {
            var go = new GameObject("~PlayerHUD", typeof(RectTransform));
            canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 10;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;
            var root = (RectTransform)go.transform;

            damageFlash = MakeImage("DamageFlash", root, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0, 0, 0, 0));
            downedTint = MakeImage("DownedTint", root, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0, 0, 0, 0));

            // crosshair
            var cross = MakeRect("Crosshair", root, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            crossGroup = cross.gameObject.AddComponent<CanvasGroup>();
            crossBars[0] = MakeImage("Up", cross, Half, Half, Vector2.zero, new Vector2(2f, 10f), Color.white).rectTransform;
            crossBars[1] = MakeImage("Down", cross, Half, Half, Vector2.zero, new Vector2(2f, 10f), Color.white).rectTransform;
            crossBars[2] = MakeImage("Left", cross, Half, Half, Vector2.zero, new Vector2(10f, 2f), Color.white).rectTransform;
            crossBars[3] = MakeImage("Right", cross, Half, Half, Vector2.zero, new Vector2(10f, 2f), Color.white).rectTransform;
            MakeImage("Dot", cross, Half, Half, Vector2.zero, new Vector2(2f, 2f), Color.white);

            // aim reticle for third person: a thin ring that shows the spread, and a red centre dot
            var reticle = MakeRect("AimReticle", root, Half, Half, Vector2.zero, Vector2.zero);
            aimReticleGroup = reticle.gameObject.AddComponent<CanvasGroup>();
            aimReticleGroup.alpha = 0f;
            var ringImg = MakeImage("Ring", reticle, Half, Half, Vector2.zero, new Vector2(24f, 24f), new Color(1f, 1f, 1f, 0.85f));
            ringImg.sprite = ThinRingSprite();
            aimRing = ringImg.rectTransform;
            var dotImg = MakeImage("Dot", reticle, Half, Half, Vector2.zero, new Vector2(6f, 6f), new Color(1f, 0.15f, 0.1f, 1f));
            dotImg.sprite = DiscSprite();

            var hit = MakeRect("HitMarker", root, Half, Half, Vector2.zero, Vector2.zero);
            hitGroup = hit.gameObject.AddComponent<CanvasGroup>();
            for (int i = 0; i < 4; i++)
            {
                float a = 45f + 90f * i;
                Vector2 dir = new Vector2(Mathf.Cos(a * Mathf.Deg2Rad), Mathf.Sin(a * Mathf.Deg2Rad));
                hitBars[i] = MakeImage("Hit" + i, hit, Half, Half, dir * 11f, new Vector2(10f, 2.5f), Color.white);
                hitBars[i].rectTransform.localRotation = Quaternion.Euler(0f, 0f, a);
            }
            hitGroup.alpha = 0f;

            // ammo panel (bottom right): weapon name, rounds in magazine / reserve, one icon per round
            var BR = new Vector2(1f, 0f);
            var panelImg = MakeImage("AmmoPanel", root, BR, BR, new Vector2(-40f, 40f), new Vector2(380f, 140f), new Color(0f, 0f, 0f, 0.45f));
            var panel = panelImg.rectTransform;
            panel.pivot = BR;
            ammoPanel = panel.gameObject;
            weaponText = MakeText("Weapon", panel, BR, new Vector2(-18f, 104f), new Vector2(340f, 26f), 20, TextAnchor.LowerRight);
            weaponText.color = new Color(0.85f, 0.85f, 0.85f);
            reserveText = MakeText("Reserve", panel, BR, new Vector2(-18f, 40f), new Vector2(120f, 34f), 26, TextAnchor.LowerRight);
            magText = MakeText("Magazine", panel, BR, new Vector2(-112f, 34f), new Vector2(160f, 64f), 58, TextAnchor.LowerRight);
            magText.fontStyle = FontStyle.Bold;

            pipRow = MakeRect("Rounds", panel, BR, BR, new Vector2(-18f, 14f), new Vector2(344f, 16f));
            pipRow.pivot = BR;
            pips = new Image[MaxPips];
            for (int i = 0; i < MaxPips; i++)
            {
                // right-to-left, 40 icons fit in 344 px (5 px wide + 3.6 px gap)
                pips[i] = MakeImage("Round" + i, pipRow, BR, BR, new Vector2(-i * 8.6f, 0f), new Vector2(5f, 16f), AmmoWhite);
                pips[i].rectTransform.pivot = BR;
            }
            magBarBack = MakeImage("MagBarBack", pipRow, BR, BR, Vector2.zero, new Vector2(344f, 8f), new Color(1f, 1f, 1f, 0.15f));
            magBarBack.rectTransform.pivot = BR;
            magBarFill = MakeImage("MagBarFill", pipRow, BR, BR, Vector2.zero, new Vector2(344f, 8f), AmmoWhite);
            magBarFill.rectTransform.pivot = BR;
            MakeFilled(magBarFill);
            magBarFill.fillOrigin = 1; // empties from the left, like the icons

            statusText = MakeText("Status", root, new Vector2(0.5f, 0.5f), new Vector2(0f, -70f), new Vector2(500f, 30f), 20, TextAnchor.MiddleCenter);
            statusText.color = new Color(1f, 0.8f, 0.3f);

            // reload wheel (just below the crosshair)
            var wheel = MakeRect("ReloadWheel", root, Half, Half, new Vector2(0f, -80f), new Vector2(56f, 56f));
            reloadGroup = wheel.gameObject.AddComponent<CanvasGroup>();
            var wheelBack = MakeImage("Track", wheel, Half, Half, Vector2.zero, new Vector2(56f, 56f), new Color(0f, 0f, 0f, 0.55f));
            wheelBack.sprite = RingSprite();
            reloadFill = MakeImage("Fill", wheel, Half, Half, Vector2.zero, new Vector2(56f, 56f), new Color(1f, 0.85f, 0.3f));
            reloadFill.sprite = RingSprite();
            reloadFill.type = Image.Type.Filled;
            reloadFill.fillMethod = Image.FillMethod.Radial360;
            reloadFill.fillOrigin = (int)Image.Origin360.Top;
            reloadFill.fillClockwise = true;
            reloadFill.fillAmount = 0f;
            reloadGroup.alpha = 0f;

            // health (bottom left)
            MakeImage("HealthBack", root, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(210f, 80f), new Vector2(300f, 14f), new Color(0f, 0f, 0f, 0.5f));
            healthFill = MakeImage("HealthFill", root, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(210f, 80f), new Vector2(296f, 10f), Color.white);
            MakeFilled(healthFill);

            // points (above health)
            pointsText = MakeText("Points", root, Vector2.zero, new Vector2(210f, 116f), new Vector2(300f, 40f), 34, TextAnchor.MiddleLeft);
            pointsText.fontStyle = FontStyle.Bold;
            pointsText.color = new Color(1f, 0.85f, 0.3f);
            pointsGainText = MakeText("PointsGain", root, Vector2.zero, new Vector2(210f, 152f), new Vector2(300f, 30f), 22, TextAnchor.MiddleLeft);

            // perk icons (to the right of the health bar and points)
            for (int i = 0; i < perkIcons.Length; i++)
            {
                var pos = new Vector2(404f + i * 58f, 100f);
                perkIcons[i] = MakeImage("Perk" + i, root, Vector2.zero, Vector2.zero, pos, new Vector2(48f, 48f), Color.white);
                perkLabels[i] = MakeText("PerkLabel" + i, root, Vector2.zero, pos, new Vector2(48f, 48f), 22, TextAnchor.MiddleCenter);
                perkLabels[i].fontStyle = FontStyle.Bold;
                perkIcons[i].enabled = perkLabels[i].enabled = false;
            }

            // round number (above the points), round banner, game over screen
            roundText = MakeText("Round", root, Vector2.zero, new Vector2(210f, 220f), new Vector2(300f, 90f), 84, TextAnchor.MiddleLeft);
            roundText.fontStyle = FontStyle.Bold;
            roundText.color = new Color(0.78f, 0.06f, 0.04f);
            bannerText = MakeText("RoundBanner", root, Half, new Vector2(0f, 250f), new Vector2(900f, 120f), 60, TextAnchor.MiddleCenter);
            bannerText.fontStyle = FontStyle.Bold;
            bannerText.color = new Color(0.85f, 0.1f, 0.06f);

            // interact prompt
            promptText = MakeText("Prompt", root, Half, new Vector2(0f, -150f), new Vector2(800f, 40f), 24, TextAnchor.MiddleCenter);
            holdBack = MakeImage("HoldBack", root, Half, Half, new Vector2(0f, -180f), new Vector2(220f, 8f), new Color(0f, 0f, 0f, 0.6f));
            holdFill = MakeImage("HoldFill", root, Half, Half, new Vector2(0f, -180f), new Vector2(216f, 5f), new Color(1f, 0.85f, 0.3f));
            MakeFilled(holdFill);

            centerText = MakeText("Center", root, Half, new Vector2(0f, 120f), new Vector2(900f, 140f), 44, TextAnchor.MiddleCenter);

            // bleed-out bar under "YOU ARE DOWN"
            bleedBack = MakeImage("BleedBack", root, Half, Half, new Vector2(0f, 72f), new Vector2(424f, 18f), new Color(0f, 0f, 0f, 0.6f));
            bleedFill = MakeImage("BleedFill", root, Half, Half, new Vector2(0f, 72f), new Vector2(418f, 12f), new Color(0.9f, 0.08f, 0.05f));
            MakeFilled(bleedFill);
            bleedBack.enabled = bleedFill.enabled = false;

            spectateText = MakeText("Spectate", root, new Vector2(0.5f, 0f), new Vector2(0f, 170f), new Vector2(1000f, 140f), 26, TextAnchor.MiddleCenter);
            spectateText.enabled = false;

            // power-ups: pickup banner under the round banner, timers along the bottom middle
            powerUpBannerText = MakeText("PowerUpBanner", root, Half, new Vector2(0f, 175f), new Vector2(900f, 70f), 40, TextAnchor.MiddleCenter);
            powerUpBannerText.fontStyle = FontStyle.Bold;
            powerUpBannerText.enabled = false;
            powerUpTimersText = MakeText("PowerUpTimers", root, new Vector2(0.5f, 0f), new Vector2(0f, 60f), new Vector2(900f, 40f), 26, TextAnchor.MiddleCenter);
            powerUpTimersText.fontStyle = FontStyle.Bold;
            powerUpTimersText.color = new Color(1f, 0.85f, 0.25f);
            hudRoot = root;

            gameOverBack = MakeImage("GameOverBack", root, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0f, 0f, 0f, 0.7f));
            gameOverText = MakeText("GameOver", root, Half, new Vector2(0f, 40f), new Vector2(1000f, 400f), 28, TextAnchor.MiddleCenter);
            gameOverText.fontStyle = FontStyle.Bold;
            gameOverText.color = new Color(0.9f, 0.12f, 0.08f);
            gameOverText.enabled = false;
            gameOverBack.enabled = false;

            // grenades: a row just above the ammo panel, lethal (frag / molotov) then flashbangs
            var BRc = new Vector2(1f, 0f);
            var rowImg = MakeImage("Throwables", root, BRc, BRc, new Vector2(-40f, 186f), new Vector2(230f, 40f), new Color(0f, 0f, 0f, 0.45f));
            var row = rowImg.rectTransform;
            row.pivot = BRc;
            throwRow = row.gameObject;
            lethalIcon = MakeImage("LethalIcon", row, BRc, BRc, new Vector2(-180f, 8f), new Vector2(18f, 24f), Color.white);
            lethalIcon.rectTransform.pivot = BRc;
            lethalCount = MakeText("LethalCount", row, BRc, new Vector2(-124f, 4f), new Vector2(50f, 32f), 26, TextAnchor.LowerRight);
            lethalCount.fontStyle = FontStyle.Bold;
            tacticalIcon = MakeImage("TacticalIcon", row, BRc, BRc, new Vector2(-74f, 8f), new Vector2(14f, 24f), new Color(0.82f, 0.84f, 0.86f));
            tacticalIcon.rectTransform.pivot = BRc;
            tacticalCount = MakeText("TacticalCount", row, BRc, new Vector2(-18f, 4f), new Vector2(50f, 32f), 26, TextAnchor.LowerRight);
            tacticalCount.fontStyle = FontStyle.Bold;

            // holding a grenade: "R to cook", then the cook countdown
            cookText = MakeText("Cook", root, Half, new Vector2(0f, -95f), new Vector2(600f, 40f), 26, TextAnchor.MiddleCenter);
            cookText.fontStyle = FontStyle.Bold;
            cookText.enabled = false;

            // sniper scope picture (full screen while aimed through a scope)
            scopeOverlay = MakeImage("ScopeOverlay", root, Half, Half, Vector2.zero, new Vector2(1080f, 1080f), Color.white);
            scopeOverlay.sprite = ScopeSprite();
            scopeOverlay.raycastTarget = false;
            var fit = scopeOverlay.gameObject.AddComponent<AspectRatioFitter>();
            fit.aspectMode = AspectRatioFitter.AspectMode.HeightControlsWidth;
            fit.aspectRatio = 1f;
            scopeOverlay.rectTransform.anchorMin = new Vector2(0.5f, 0f);
            scopeOverlay.rectTransform.anchorMax = new Vector2(0.5f, 1f);
            scopeOverlay.rectTransform.sizeDelta = Vector2.zero;
            for (int side = 0; side < 2; side++)
            {
                // black either side of the round lens, out to the screen edges
                var scopeSide = MakeImage(side == 0 ? "Left" : "Right", scopeOverlay.transform, new Vector2(side, 0f), new Vector2(side, 1f), Vector2.zero, new Vector2(4000f, 0f), Color.black);
                scopeSide.rectTransform.pivot = new Vector2(1 - side, 0.5f);
                scopeSide.raycastTarget = false;
            }
            scopeOverlay.transform.SetAsFirstSibling(); // under the rest of the HUD (points, ammo, prompts stay readable)
            scopeOverlay.gameObject.SetActive(false);

            // flashbang white-out, over everything
            flashWhite = MakeImage("FlashWhite", root, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(1f, 1f, 1f, 0f));
        }

        // read-only view of the grenade display (used by the automated play test)
        public string LethalCountShown => lethalCount != null ? lethalCount.text : "";
        public string TacticalCountShown => tacticalCount != null ? tacticalCount.text : "";
        public float FlashWhiteShown => flashWhite != null ? flashWhite.color.a : 0f;
        public bool ThrowablesRowVisible => throwRow != null && throwRow.activeSelf;
        public string CookTextShown => cookText != null && cookText.enabled ? cookText.text : "";
        /// <summary>The sniper scope picture is on screen.</summary>
        public bool ScopeOverlayShown => scopeOverlay != null && scopeOverlay.gameObject.activeSelf;

        private Image scopeOverlay;
        private static Sprite scopeSprite;

        private void UpdateScope(bool dead)
        {
            if (scopeOverlay == null) return;
            var w = weapons != null ? weapons.Current : null;
            bool show = !dead && w != null && w.Definition.scoped && !weapons.CameraBehindPlayer && weapons.AimAmount > 0.92f;
            if (scopeOverlay.gameObject.activeSelf != show) scopeOverlay.gameObject.SetActive(show);
        }

        /// <summary>A round lens with black outside, fine cross hairs with thicker outer posts and a small red centre dot.</summary>
        private static Sprite ScopeSprite()
        {
            if (scopeSprite != null) return scopeSprite;
            const int N = 1024;
            var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "ScopeOverlay" };
            var px = new Color32[N * N];
            float c = (N - 1) * 0.5f, lens = N * 0.47f;
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float dx = x - c, dy = y - c, r = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01((r - lens) / 6f);              // black outside the lens, soft edge
                    float vignette = Mathf.Clamp01((r - lens * 0.82f) / (lens * 0.18f)) * 0.55f; // darker towards the rim
                    a = Mathf.Max(a, vignette);
                    float ax = Mathf.Abs(dx), ay = Mathf.Abs(dy);
                    float thick = 1.2f;
                    if ((ax < thick || ay < thick) && r < lens) a = Mathf.Max(a, 0.9f);              // fine cross hairs
                    if (((ax < 5f && ay > lens * 0.55f) || (ay < 5f && ax > lens * 0.55f)) && r < lens) a = 1f; // heavy outer posts
                    px[y * N + x] = new Color32(0, 0, 0, (byte)(a * 255f));
                    if (r < 3.5f) px[y * N + x] = new Color32(230, 30, 20, 255);                       // red centre dot
                }
            tex.SetPixels32(px);
            tex.Apply();
            scopeSprite = Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f));
            return scopeSprite;
        }

        private static readonly Color FragColor = new Color(0.42f, 0.5f, 0.3f);
        private static readonly Color MolotovColor = new Color(1f, 0.55f, 0.15f);

        private void UpdateThrowables(bool dead)
        {
            if (flashWhite != null)
            {
                float blind = throwing != null && !dead ? throwing.BlindAmount : 0f;
                flashWhite.color = new Color(1f, 1f, 1f, blind);
            }
            if (cookText != null)
            {
                string cook = "";
                if (throwing != null && !dead && throwing.HoldingThrowable)
                {
                    if (throwing.Cooking)
                    {
                        cook = $"COOKING  {throwing.CookTimeLeft:0.0}";
                        cookText.color = Color.Lerp(new Color(1f, 0.25f, 0.1f), new Color(1f, 0.85f, 0.3f), throwing.CookTimeLeft / Mathf.Max(0.1f, throwing.Config.cookFuse));
                    }
                    else if (throwing.CanCookNow && throwing.IsHolding)
                    {
                        cook = "Press R to cook";
                        cookText.color = new Color(1f, 1f, 1f, 0.85f);
                    }
                }
                cookText.enabled = cook.Length > 0;
                cookText.text = cook;
            }
            if (throwRow == null) return;
            bool show = throwables != null && !dead;
            if (throwRow.activeSelf != show) throwRow.SetActive(show);
            if (!show) return;
            bool molotov = throwables.LethalKind == ThrowableKind.Molotov;
            int l = throwables.LethalCount, t = throwables.TacticalCount;
            lethalIcon.sprite = molotov ? WhiteSprite() : DiscSprite();
            lethalIcon.rectTransform.sizeDelta = molotov ? new Vector2(12f, 26f) : new Vector2(22f, 22f);
            Color lc = molotov ? MolotovColor : FragColor;
            lethalIcon.color = l > 0 ? lc : new Color(lc.r, lc.g, lc.b, 0.3f);
            tacticalIcon.color = t > 0 ? new Color(0.82f, 0.84f, 0.86f) : new Color(0.82f, 0.84f, 0.86f, 0.3f);
            lethalCount.text = "x" + l;
            tacticalCount.text = "x" + t;
            lethalCount.color = l > 0 ? AmmoWhite : AmmoLow;
            tacticalCount.color = t > 0 ? AmmoWhite : new Color(0.6f, 0.6f, 0.6f);
        }

        private static readonly Vector2 Half = new Vector2(0.5f, 0.5f);
        private GameObject ammoPanel;

        private static Sprite ringSprite;
        /// <summary>A smooth white ring made in code, so the HUD needs no texture asset.</summary>
        private static Sprite RingSprite()
        {
            if (ringSprite != null) return ringSprite;
            const int n = 128;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color32[n * n];
            float outer = n * 0.5f - 1f, inner = outer * 0.72f;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(n * 0.5f, n * 0.5f));
                    float a = Mathf.Clamp01(outer - d + 0.5f) * Mathf.Clamp01(d - inner + 0.5f);
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                }
            tex.SetPixels32(px);
            tex.Apply();
            ringSprite = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f);
            return ringSprite;
        }

        private static Sprite thinRingSprite, discSprite;
        /// <summary>A thin white ring (for the aim reticle), made in code.</summary>
        private static Sprite ThinRingSprite() => thinRingSprite != null ? thinRingSprite : (thinRingSprite = CircleSprite(0.86f));
        /// <summary>A filled white disc (for the reticle's centre dot), made in code.</summary>
        private static Sprite DiscSprite() => discSprite != null ? discSprite : (discSprite = CircleSprite(0f));

        private static Sprite CircleSprite(float innerFraction)
        {
            const int n = 128;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color32[n * n];
            float outer = n * 0.5f - 1f, inner = outer * innerFraction;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(n * 0.5f, n * 0.5f));
                    float a = Mathf.Clamp01(outer - d + 0.5f) * (innerFraction > 0f ? Mathf.Clamp01(d - inner + 0.5f) : 1f);
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                }
            tex.SetPixels32(px);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f);
        }

        private static void MakeFilled(Image img)
        {
            img.type = Image.Type.Filled;
            img.fillMethod = Image.FillMethod.Horizontal;
            img.fillOrigin = 0;
            img.sprite = WhiteSprite();
        }

        private static Sprite whiteSprite;
        private static Sprite WhiteSprite()
        {
            if (whiteSprite == null)
                whiteSprite = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f));
            return whiteSprite;
        }

        private static RectTransform MakeRect(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 pos, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = anchorMin; rt.anchorMax = anchorMax;
            rt.anchoredPosition = pos; rt.sizeDelta = size;
            return rt;
        }

        private static Image MakeImage(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 pos, Vector2 size, Color color)
        {
            var rt = MakeRect(name, parent, anchorMin, anchorMax, pos, size);
            var img = rt.gameObject.AddComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
            return img;
        }

        private Text MakeText(string name, Transform parent, Vector2 anchor, Vector2 pos, Vector2 size, int fontSize, TextAnchor align)
        {
            var rt = MakeRect(name, parent, anchor, anchor, pos, size);
            rt.pivot = new Vector2(align == TextAnchor.LowerRight ? 1f : 0.5f, align == TextAnchor.LowerRight ? 0f : 0.5f);
            var t = rt.gameObject.AddComponent<Text>();
            t.font = font;
            t.fontSize = fontSize;
            t.alignment = align;
            t.color = Color.white;
            t.supportRichText = true;
            t.raycastTarget = false;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            var shadow = rt.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.8f);
            shadow.effectDistance = new Vector2(1.5f, -1.5f);
            return t;
        }
    }
}
