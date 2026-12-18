using UnityEngine;
using UnityEngine.UI;
using ZombieWaves.Combat;
using ZombieWaves.Interaction;
using ZombieWaves.Player;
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

        private Canvas canvas;
        private RectTransform[] crossBars = new RectTransform[4];
        private CanvasGroup crossGroup;
        private CanvasGroup hitGroup;
        private Image[] hitBars = new Image[4];
        private Text ammoText, weaponText, statusText, promptText, centerText;
        private Image healthFill, holdFill, holdBack, downedTint, damageFlash;
        private float hitUntil, damageUntil;
        private Font font;

        private void Start()
        {
            if (player == null) player = GetComponent<PlayerController>();
            if (weapons == null) weapons = GetComponent<WeaponController>();
            if (playerHealth == null) playerHealth = GetComponent<PlayerHealth>();
            if (interactor == null) interactor = GetComponent<PlayerInteractor>();
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            Build();
            if (weapons != null) weapons.Hit += OnHit;
            if (playerHealth != null) playerHealth.Health.Damaged += OnDamaged;
        }

        private void OnDestroy()
        {
            if (weapons != null) weapons.Hit -= OnHit;
            if (playerHealth != null && playerHealth.Health != null) playerHealth.Health.Damaged -= OnDamaged;
            if (canvas != null) Destroy(canvas.gameObject);
        }

        private void OnHit(ShotHit hit)
        {
            if (!hit.HitDamageable) return;
            hitUntil = Time.time + 0.12f;
            Color c = hit.Killed ? new Color(1f, 0.2f, 0.2f) : hit.Headshot ? new Color(1f, 0.85f, 0.2f) : Color.white;
            foreach (var b in hitBars) b.color = c;
        }

        private void OnDamaged(DamageInfo info, float left) => damageUntil = Time.time + 0.35f;

        private void Update()
        {
            if (canvas == null) return;
            var w = weapons != null ? weapons.Current : null;

            // ---- crosshair
            float aim = weapons != null ? weapons.AimAmount : 0f;
            bool sprint = player != null && player.Motor.IsSprinting;
            crossGroup.alpha = Mathf.MoveTowards(crossGroup.alpha, (aim > 0.5f || sprint || w == null) ? 0f : 1f, Time.deltaTime * 10f);
            float spread = weapons != null ? weapons.CurrentSpread : 1f;
            float fov = player != null && player.Look.Camera != null ? player.Look.Camera.fieldOfView : 75f;
            float gap = Mathf.Tan(spread * Mathf.Deg2Rad) / Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad) * (Screen.height * 0.5f);
            gap = Mathf.Clamp(gap, 4f, 120f) / canvas.scaleFactor;
            crossBars[0].anchoredPosition = new Vector2(0f, gap + 7f);
            crossBars[1].anchoredPosition = new Vector2(0f, -gap - 7f);
            crossBars[2].anchoredPosition = new Vector2(-gap - 7f, 0f);
            crossBars[3].anchoredPosition = new Vector2(gap + 7f, 0f);
            hitGroup.alpha = Time.time < hitUntil ? 1f : 0f;

            // ---- ammo
            if (w != null)
            {
                ammoText.text = $"<size=44>{w.AmmoInMagazine}</size>  / {w.ReserveAmmo}";
                weaponText.text = w.Definition.displayName.ToUpperInvariant();
                string status = "";
                if (weapons.IsReloading) status = "RELOADING";
                else if (w.IsEmpty) status = "NO AMMO";
                else if (w.AmmoInMagazine == 0) status = "PRESS R TO RELOAD";
                else if (w.AmmoInMagazine <= Mathf.Max(1, w.Definition.magazineSize / 4)) status = "LOW AMMO";
                statusText.text = status;
            }
            else { ammoText.text = ""; weaponText.text = ""; statusText.text = ""; }

            // ---- health
            if (playerHealth != null)
            {
                healthFill.fillAmount = playerHealth.Health.Normalized;
                healthFill.color = Color.Lerp(new Color(0.85f, 0.15f, 0.1f), new Color(0.85f, 0.85f, 0.85f), playerHealth.Health.Normalized);
            }
            damageFlash.color = new Color(0.6f, 0f, 0f, Time.time < damageUntil ? 0.35f * (damageUntil - Time.time) / 0.35f : 0f);

            // ---- prompt
            string prompt = interactor != null ? interactor.Prompt : null;
            promptText.text = prompt ?? "";
            bool showHold = interactor != null && interactor.HoldProgress > 0.01f;
            holdBack.enabled = showHold; holdFill.enabled = showHold;
            if (showHold) holdFill.fillAmount = interactor.HoldProgress;

            // ---- downed / pause
            string center = "";
            bool downed = playerHealth != null && playerHealth.State != PlayerHealth.LifeState.Alive;
            if (playerHealth != null && playerHealth.State == PlayerHealth.LifeState.Downed)
                center = $"YOU ARE DOWN\n<size=22>Bleeding out in {Mathf.CeilToInt(playerHealth.BleedOutRemaining)}s</size>";
            else if (playerHealth != null && playerHealth.State == PlayerHealth.LifeState.Dead)
                center = "YOU BLED OUT";
            if (player != null && player.Paused) center = "PAUSED\n<size=22>Press Esc to resume</size>";
            centerText.text = center;
            downedTint.color = new Color(0.5f, 0f, 0f, downed ? 0.35f : 0f);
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

            // ammo (bottom right)
            ammoText = MakeText("Ammo", root, new Vector2(1f, 0f), new Vector2(-60f, 70f), new Vector2(400f, 60f), 26, TextAnchor.LowerRight);
            weaponText = MakeText("Weapon", root, new Vector2(1f, 0f), new Vector2(-60f, 125f), new Vector2(400f, 30f), 20, TextAnchor.LowerRight);
            statusText = MakeText("Status", root, new Vector2(0.5f, 0.5f), new Vector2(0f, -70f), new Vector2(500f, 30f), 20, TextAnchor.MiddleCenter);
            statusText.color = new Color(1f, 0.8f, 0.3f);

            // health (bottom left)
            MakeImage("HealthBack", root, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(210f, 80f), new Vector2(300f, 14f), new Color(0f, 0f, 0f, 0.5f));
            healthFill = MakeImage("HealthFill", root, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(210f, 80f), new Vector2(296f, 10f), Color.white);
            MakeFilled(healthFill);

            // interact prompt
            promptText = MakeText("Prompt", root, Half, new Vector2(0f, -150f), new Vector2(800f, 40f), 24, TextAnchor.MiddleCenter);
            holdBack = MakeImage("HoldBack", root, Half, Half, new Vector2(0f, -180f), new Vector2(220f, 8f), new Color(0f, 0f, 0f, 0.6f));
            holdFill = MakeImage("HoldFill", root, Half, Half, new Vector2(0f, -180f), new Vector2(216f, 5f), new Color(1f, 0.85f, 0.3f));
            MakeFilled(holdFill);

            centerText = MakeText("Center", root, Half, new Vector2(0f, 120f), new Vector2(900f, 140f), 44, TextAnchor.MiddleCenter);
        }

        private static readonly Vector2 Half = new Vector2(0.5f, 0.5f);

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
