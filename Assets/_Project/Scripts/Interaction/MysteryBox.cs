using System;
using System.Collections.Generic;
using UnityEngine;
using ZombieWaves.Player;
using ZombieWaves.Weapons;

namespace ZombieWaves.Interaction
{
    /// <summary>
    /// The Mystery Box (COD zombies style). Pay 650 points: the lid opens, guns flick past
    /// above the box for a few seconds and slow down, then one random gun is offered.
    /// Press Interact to take it (it replaces the gun in your hands when you carry two),
    /// or leave it and it sinks back into the box after a while. Only the player who paid
    /// can take it. A gun you already carry never comes out.
    /// </summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public class MysteryBox : MonoBehaviour, IInteractable
    {
        public enum BoxState { Idle, Spinning, Offering, Closing }

        [Serializable]
        public struct Entry
        {
            public WeaponDefinition weapon;
            [Tooltip("Higher = comes out more often.")]
            public float weight;
        }

        public const int DefaultCost = 650;

        [SerializeField] private int cost = DefaultCost;
        [SerializeField] private List<Entry> weapons = new List<Entry>();
        [Header("Parts")]
        [SerializeField] private Transform lid;
        [Tooltip("Where the guns appear; they rise from here.")]
        [SerializeField] private Transform display;
        [SerializeField] private Light glow;
        [Header("Timing")]
        [SerializeField] private float spinTime = 4.5f;
        [SerializeField] private float offerTime = 10f;
        [SerializeField] private float closeTime = 0.8f;
        [SerializeField] private float riseHeight = 0.6f;
        [SerializeField] private float lidOpenAngle = 105f;

        private static readonly List<MysteryBox> all = new List<MysteryBox>();
        public static IReadOnlyList<MysteryBox> All => all;

        public BoxState State { get; private set; } = BoxState.Idle;
        public WeaponDefinition Result { get; private set; }
        /// <summary>The gun currently showing above the box (changes during the spin).</summary>
        public WeaponDefinition Showing { get; private set; }
        public PlayerController Owner { get; private set; }
        public int Cost => cost;
        public float StateTimeLeft => Mathf.Max(0f, stateEnd - Time.time);
        public int UseCount { get; private set; }
        public IReadOnlyList<Entry> Weapons => weapons;
        public float SpinTime => spinTime;
        public float OfferTime => offerTime;

        public event Action<MysteryBox, WeaponDefinition> Offered;
        public event Action<MysteryBox, WeaponDefinition> Taken;

        public bool IsHoldRepeat => false;
        public float RepeatInterval => 0f;

        private readonly Dictionary<WeaponDefinition, GameObject> models = new Dictionary<WeaponDefinition, GameObject>();
        private float stateStart, stateEnd, nextFlick;
        private int lastFlick = -1;
        private float lidAngle;
        private float glowIntensity;

        private void Awake()
        {
            if (glow != null) { glowIntensity = glow.intensity; glow.enabled = false; }
            if (display != null)
                foreach (var e in weapons)
                {
                    if (e.weapon == null || e.weapon.viewmodelPrefab == null || models.ContainsKey(e.weapon)) continue;
                    var go = Instantiate(e.weapon.viewmodelPrefab, display);
                    go.name = "Box_" + e.weapon.weaponId;
                    var muzzle = go.transform.Find("Muzzle");
                    if (muzzle != null) Destroy(muzzle.gameObject);
                    foreach (var c in go.GetComponentsInChildren<Collider>()) Destroy(c);
                    var parts = go.GetComponentInChildren<ZombieWaves.Weapons.GunAnimator>();
                    if (parts != null) Destroy(parts);
                    go.transform.localPosition = Vector3.zero;
                    go.transform.localRotation = Quaternion.Euler(0f, 90f, 0f); // side on to the player
                    go.transform.localScale = Vector3.one; // real size
                    // centre the gun over the box (the models' origin is the trigger)
                    var rs = go.GetComponentsInChildren<Renderer>();
                    if (rs.Length > 0)
                    {
                        var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds);
                        go.transform.localPosition = -display.InverseTransformPoint(b.center);
                    }
                    go.layer = gameObject.layer;
                    go.SetActive(false);
                    models[e.weapon] = go;
                }
        }

        private void OnEnable() { if (!all.Contains(this)) all.Add(this); }
        private void OnDisable() { all.Remove(this); }

        // ------------------------------------------------------------------ IInteractable

        public string GetPrompt(PlayerController player)
        {
            switch (State)
            {
                case BoxState.Idle:
                    return $"Press F for Mystery Box [Cost: {cost}]";
                case BoxState.Offering:
                    if (player != Owner || Result == null) return null;
                    var inv = player.GetComponent<WeaponInventory>();
                    bool swap = inv != null && inv.GetSlot(0) != null && inv.GetSlot(1) != null;
                    return swap && inv.Current != null
                        ? $"Press F to swap {inv.Current.Definition.displayName} for {Result.displayName}"
                        : $"Press F to take {Result.displayName}";
                default:
                    return null;
            }
        }

        public bool CanInteract(PlayerController player)
        {
            if (player == null) return false;
            switch (State)
            {
                case BoxState.Idle:
                    var points = player.GetComponent<PlayerPoints>();
                    return points != null && points.Points >= cost && player.GetComponent<WeaponInventory>() != null;
                case BoxState.Offering:
                    return player == Owner && Result != null;
                default:
                    return false;
            }
        }

        public void Interact(PlayerController player)
        {
            if (!CanInteract(player)) return;
            if (State == BoxState.Idle)
            {
                var points = player.GetComponent<PlayerPoints>();
                if (!points.TrySpend(cost)) return;
                Spin(player, Roll(player.GetComponent<WeaponInventory>()));
            }
            else if (State == BoxState.Offering)
            {
                var inv = player.GetComponent<WeaponInventory>();
                var taken = Result;
                inv.Give(taken);
                FinishTaking();
            }
        }

        /// <summary>Starts the spin for a player who has paid.</summary>
        public void Spin(PlayerController player, WeaponDefinition result)
        {
            Owner = player;
            Result = result;
            UseCount++;
            Enter(BoxState.Spinning, spinTime);
            nextFlick = 0f;
            if (glow != null) glow.enabled = true;
        }

        /// <summary>The offered gun has been handed over.</summary>
        public void FinishTaking()
        {
            Taken?.Invoke(this, Result);
            HideAll();
            Enter(BoxState.Closing, closeTime);
        }

        /// <summary>Online guest: follows the host's box (which decides the gun and the timing).</summary>
        public void RemoteState(BoxState s, PlayerController owner, WeaponDefinition result)
        {
            Owner = owner;
            if (s == State) { Result = result; return; }
            switch (s)
            {
                case BoxState.Spinning: Spin(owner, result); break;
                case BoxState.Offering:
                    Result = result;
                    if (glow != null) glow.enabled = true;
                    Show(result);
                    SetHeight(1f);
                    Enter(BoxState.Offering, offerTime);
                    Offered?.Invoke(this, result);
                    break;
                case BoxState.Closing: Enter(BoxState.Closing, closeTime); break;
                default: FinishClosing(); break;
            }
        }

        // ------------------------------------------------------------------ rules

        /// <summary>Picks a gun by weight, never one the player already carries.</summary>
        public WeaponDefinition Roll(WeaponInventory inventory)
        {
            float total = 0f;
            foreach (var e in weapons) if (Allowed(e, inventory)) total += e.weight;
            if (total <= 0f)
            {
                // carries everything the box has: any gun then (just refills its ammo)
                foreach (var e in weapons) if (e.weapon != null && e.weight > 0f) total += e.weight;
                inventory = null;
            }
            float r = UnityEngine.Random.value * total;
            WeaponDefinition last = null;
            foreach (var e in weapons)
            {
                if (!Allowed(e, inventory)) continue;
                last = e.weapon;
                r -= e.weight;
                if (r <= 0f) return e.weapon;
            }
            return last;
        }

        private static bool Allowed(Entry e, WeaponInventory inventory) =>
            e.weapon != null && e.weight > 0f && (inventory == null || !inventory.Has(e.weapon));

        // ------------------------------------------------------------------ animation

        private void Enter(BoxState s, float time)
        {
            State = s;
            stateStart = Time.time;
            stateEnd = Time.time + time;
        }

        private void Update()
        {
            float now = Time.time;
            float stateT = now - stateStart;
            switch (State)
            {
                case BoxState.Spinning:
                {
                    float p = Mathf.Clamp01(stateT / spinTime);
                    if (now >= stateEnd && !Net.Online.IsGuest)
                    {
                        Show(Result);
                        SetHeight(1f);
                        Enter(BoxState.Offering, offerTime);
                        Offered?.Invoke(this, Result);
                        break;
                    }
                    // flick through the guns, fast at first and slower near the end
                    if (now >= nextFlick)
                    {
                        Show(RandomFlick());
                        nextFlick = now + Mathf.Lerp(0.07f, 0.35f, p * p);
                    }
                    SetHeight(Mathf.SmoothStep(0f, 1f, p));
                    break;
                }
                case BoxState.Offering:
                    if (display != null) display.localRotation = Quaternion.Euler(0f, Mathf.Sin(stateT * 1.5f) * 12f, 0f);
                    if (now >= stateEnd && !Net.Online.IsGuest)
                    {
                        // not taken in time: it sinks back in
                        Enter(BoxState.Closing, closeTime);
                    }
                    break;
                case BoxState.Closing:
                    SetHeight(1f - Mathf.Clamp01(stateT / closeTime));
                    if (now >= stateEnd && !Net.Online.IsGuest) FinishClosing();
                    break;
            }

            float wantLid = State == BoxState.Idle || (State == BoxState.Closing && stateT > closeTime * 0.5f) ? 0f : lidOpenAngle;
            lidAngle = Mathf.MoveTowards(lidAngle, wantLid, Time.deltaTime * 260f);
            if (lid != null) lid.localRotation = Quaternion.Euler(-lidAngle, 0f, 0f);
            if (glow != null && glow.enabled) glow.intensity = glowIntensity * (0.85f + 0.15f * Mathf.Sin(now * 9f));
        }

        private WeaponDefinition RandomFlick()
        {
            if (weapons.Count == 0) return null;
            int i = UnityEngine.Random.Range(0, weapons.Count);
            if (weapons.Count > 1 && i == lastFlick) i = (i + 1) % weapons.Count;
            lastFlick = i;
            return weapons[i].weapon;
        }

        private void Show(WeaponDefinition w)
        {
            Showing = w;
            foreach (var kv in models) kv.Value.SetActive(kv.Key == w);
        }

        private void HideAll()
        {
            Showing = null;
            foreach (var kv in models) kv.Value.SetActive(false);
        }

        private void SetHeight(float k)
        {
            if (display != null) display.localPosition = new Vector3(display.localPosition.x, 0.25f + riseHeight * k, display.localPosition.z);
        }

        private void FinishClosing()
        {
            HideAll();
            SetHeight(0f);
            if (display != null) display.localRotation = Quaternion.identity;
            Result = null;
            Owner = null;
            State = BoxState.Idle;
            if (glow != null) glow.enabled = false;
        }

        /// <summary>New game: closes the box straight away.</summary>
        public void ResetBox()
        {
            FinishClosing();
            lidAngle = 0f;
            if (lid != null) lid.localRotation = Quaternion.identity;
        }

        public static void ResetAllBoxes()
        {
            foreach (var b in all) if (b != null) b.ResetBox();
        }
    }
}
