using System;
using System.Collections.Generic;
using UnityEngine;
using ZombieWaves.Combat;
using ZombieWaves.Input;
using ZombieWaves.Player;

namespace ZombieWaves.Weapons
{
    /// <summary>What one bullet hit. Sent to effects, hit markers and (later) points.</summary>
    public struct ShotHit
    {
        public Vector3 Point;
        public Vector3 Normal;
        public Collider Collider;
        public bool HitDamageable;
        public bool Headshot;
        public bool Killed;
        public float Damage;
    }

    /// <summary>
    /// The gun rules: firing rate, ammo, reloading, switching, aiming down sights,
    /// spread, recoil and hitscan (raycast) damage. It only produces events; the
    /// viewmodel, effects and HUD listen to them. No visuals or input code in here,
    /// so it can run on a server for networked play later.
    /// </summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public class WeaponController : MonoBehaviour, IPlayerTickable, IRunsWhileMounted
    {
        [SerializeField] private WeaponInventory inventory;
        [SerializeField] private PlayerLook look;
        [SerializeField] private PlayerMotor motor;
        [Tooltip("Where bullets start: the player camera.")]
        [SerializeField] private Transform aimOrigin;
        [SerializeField] private LayerMask hitMask = ~0;
        [Tooltip("Pistol given while downed if the player carries no pistol.")]
        [SerializeField] private WeaponDefinition lastStandWeapon;

        [Header("Spread bloom")]
        [SerializeField] private float bloomPerShot = 0.35f;
        [SerializeField] private float maxBloom = 3f;
        [SerializeField] private float bloomRecovery = 6f;

        public int TickOrder => 10;

        public WeaponInventory Inventory => inventory;
        public WeaponInstance Current => Remote ? remoteInstance : (InLastStand && lastStandInstance != null) ? lastStandInstance
                                       : mountedInstance != null ? mountedInstance
                                       : (inventory != null ? inventory.Current : null);
        /// <summary>The mounted gun being manned (its belt is Current meanwhile), or null.</summary>
        public MountedGun Mounted { get; private set; }
        public float AimAmount { get; private set; }
        public bool IsAiming => AimAmount > 0.5f;
        public bool IsReloading { get; private set; }
        public float ReloadProgress => IsReloading && reloadDuration > 0f ? 1f - Mathf.Clamp01((reloadEndTime - Time.time) / reloadDuration) : 0f;
        /// <summary>Seconds the current reload (or shell) takes.</summary>
        public float ReloadDuration => reloadDuration;
        public bool IsSwitching { get; private set; }
        public float SwitchProgress => IsSwitching && switchDuration > 0f ? 1f - Mathf.Clamp01((switchEndTime - Time.time) / switchDuration) : 1f;
        public float CurrentSpread { get; private set; }
        public bool InLastStand { get; private set; }
        /// <summary>True while the knife is out: no shooting, aiming or reloading.</summary>
        public bool MeleeBusy { get; private set; }
        /// <summary>True while reviving a teammate: the gun is lowered, no shooting, aiming or reloading.</summary>
        public bool ReviveBusy { get; private set; }
        /// <summary>Throwing a grenade: the gun is lowered like for the knife.</summary>
        public bool ThrowBusy { get; private set; }

        public event Action<WeaponInstance> Fired;
        public event Action<ShotHit> Hit;
        /// <summary>(start, end, colour) for one bullet trail. Start is the camera; the viewmodel moves it to the muzzle.</summary>
        public event Action<Vector3, Vector3, Color> Tracer;
        public event Action<List<Vector3>> ChainLightning;
        public event Action<WeaponInstance> ReloadStarted;
        public event Action<WeaponInstance> ReloadFinished;
        public event Action<WeaponInstance> Equipped;
        public event Action DryFired;

        // ------------------------------------------------------------------ online: the other player's gun
        /// <summary>The other player's body: their PC runs the gun rules, this copy only shows them.</summary>
        public bool Remote { get; private set; }
        [System.NonSerialized] private WeaponInstance remoteInstance;
        /// <summary>The host confirmed a zombie you shot died (the red hit marker; online guests only).</summary>
        public event Action KillConfirmed;
        public void ReportKill() => KillConfirmed?.Invoke();

        public void RemoteWeapon(WeaponDefinition def, bool lastStand)
        {
            Remote = true;
            InLastStand = lastStand;
            if (remoteInstance?.Definition == def) return;
            remoteInstance = def != null ? new WeaponInstance(def) : null;
            IsReloading = false;
        }

        public void RemoteAim(float aim, int magazine)
        {
            AimAmount = aim;
            if (remoteInstance == null) return;
            // shell by shell: every one that goes in starts the loading movement again
            if (IsReloading && remoteInstance.Definition.reloadOneAtATime && magazine > remoteInstance.AmmoInMagazine) reloadEndTime = Time.time + reloadDuration;
            remoteInstance.AmmoInMagazine = magazine;
        }

        public void RemoteReload(bool on, float duration)
        {
            if (remoteInstance == null) return;
            if (!on)
            {
                if (IsReloading) { IsReloading = false; ReloadFinished?.Invoke(remoteInstance); }
                return;
            }
            IsReloading = true;
            reloadDuration = duration;
            reloadEndTime = Time.time + duration;
            ReloadStarted?.Invoke(remoteInstance);
        }

        public void RemoteMounted(MountedGun gun) => Mounted = gun;
        public void RemoteFired() { if (remoteInstance != null) Fired?.Invoke(remoteInstance); }

        private float nextFireTime;
        /// <summary>Perks: 2 = reloads take half the time.</summary>
        public float ReloadSpeedMultiplier { get; set; } = 1f;
        /// <summary>Perks: 1.33 = a third more shots per second.</summary>
        public float FireRateMultiplier { get; set; } = 1f;
        private float ReloadTime(WeaponDefinition def) => def.reloadTime / Mathf.Max(0.1f, ReloadSpeedMultiplier);
        private int burstRemaining;
        private bool semiQueued;
        private float reloadEndTime, reloadDuration;
        private float switchEndTime, switchDuration;
        private float bloom;
        [System.NonSerialized] private WeaponInstance lastStandInstance;
        private int slotBeforeLastStand;
        [System.NonSerialized] private WeaponInstance equippedInstance;
        [System.NonSerialized] private WeaponInstance mountedInstance;

        private static readonly RaycastHit[] HitBuffer = new RaycastHit[128];
        private static readonly Collider[] OverlapBuffer = new Collider[1024];
        private readonly HashSet<Health> damagedThisPellet = new HashSet<Health>();

        private void Awake()
        {
            if (inventory == null) inventory = GetComponent<WeaponInventory>();
            if (look == null) look = GetComponent<PlayerLook>();
            if (motor == null) motor = GetComponent<PlayerMotor>();
        }

        private void OnEnable() { if (inventory != null) inventory.Changed += OnInventoryChanged; }
        private void OnDisable() { if (inventory != null) inventory.Changed -= OnInventoryChanged; }

        private void Start() { if (!Remote) BeginEquip(); }

        private void OnInventoryChanged()
        {
            if (!Remote && Current != equippedInstance) BeginEquip();
        }

        public void Tick(PlayerController player, in PlayerInputFrame input, float dt)
        {
            var w = Current;
            if (w == null)
            {
                AimAmount = 0f;
                ApplyToPlayer(player, null);
                return;
            }
            var def = w.Definition;
            float now = Time.time;

            // ---------- knife swing: the gun is lowered, nothing else happens
            if (MeleeBusy || ReviveBusy || ThrowBusy)
            {
                AimAmount = Mathf.MoveTowards(AimAmount, 0f, dt / 0.08f);
                ApplyToPlayer(player, def);
                return;
            }

            // ---------- switching weapons
            if (!InLastStand && !IsSwitching && Mounted == null)
            {
                if (input.SelectSlot >= 0) inventory.Select(input.SelectSlot);
                else if (input.SwitchPressed) inventory.SwitchToOther();
                w = Current; def = w.Definition;
            }
            if (IsSwitching && now >= switchEndTime) IsSwitching = false;

            // ---------- reloading
            if (input.ReloadPressed && !IsReloading && !IsSwitching && w.CanReload) StartReload(w);
            if (IsReloading && now >= reloadEndTime)
            {
                if (def.reloadOneAtATime)
                {
                    w.Reload(1);
                    if (w.CanReload) { reloadDuration = ReloadTime(def); reloadEndTime = now + reloadDuration; }
                    else FinishReload(w);
                }
                else
                {
                    w.Reload();
                    FinishReload(w);
                }
            }

            // ---------- aim down sights
            bool sprinting = motor != null && motor.IsSprinting;
            bool wantAim = input.AimHeld && !sprinting && !IsSwitching && !(motor != null && motor.IsChangingStance);
            float adsRate = dt / Mathf.Max(0.01f, def.adsTime);
            AimAmount = Mathf.MoveTowards(AimAmount, wantAim ? 1f : 0f, adsRate);

            // ---------- spread
            bloom = Mathf.MoveTowards(bloom, 0f, bloomRecovery * dt);
            float moveFactor = motor != null ? Mathf.Clamp01(motor.HorizontalSpeed / 4.5f) : 0f;
            // steadier when low: crouched 85%, prone 65%
            float stanceFactor = motor == null ? 1f : motor.IsProne ? 0.65f : motor.IsCrouching ? 0.85f : 1f;
            CurrentSpread = (Mathf.Lerp(def.hipSpread, def.adsSpread, AimAmount)
                            + def.moveSpread * moveFactor * (1f - 0.7f * AimAmount)
                            + bloom * (1f - 0.6f * AimAmount)) * stanceFactor;

            // ---------- trigger
            bool wantFire = false;
            switch (def.fireMode)
            {
                case FireMode.SemiAuto:
                    if (input.FirePressed) semiQueued = true;
                    wantFire = semiQueued;
                    break;
                case FireMode.FullAuto:
                    wantFire = input.FireHeld;
                    break;
                case FireMode.Burst:
                    if (input.FirePressed && burstRemaining <= 0) burstRemaining = Mathf.Max(1, def.burstCount);
                    wantFire = burstRemaining > 0;
                    break;
            }

            bool shotgunInterrupt = IsReloading && def.reloadOneAtATime && w.AmmoInMagazine > 0;
            bool changingStance = motor != null && motor.IsChangingStance; // can't shoot while dropping prone or getting up
            bool canFire = !IsSwitching && !sprinting && !changingStance && now >= nextFireTime && (!IsReloading || shotgunInterrupt);
            if (wantFire && canFire)
            {
                if (w.AmmoInMagazine > 0)
                {
                    if (IsReloading) { IsReloading = false; ReloadFinished?.Invoke(w); }
                    FireOnce(w);
                    semiQueued = false;
                    if (burstRemaining > 0) burstRemaining--;
                }
                else
                {
                    semiQueued = false;
                    burstRemaining = 0;
                    if (w.CanReload) StartReload(w);
                    else if (input.FirePressed) DryFired?.Invoke();
                }
            }
            if (semiQueued && now + 0.2f < nextFireTime) semiQueued = false; // don't buffer clicks for long

            // Empty magazine reloads on its own (COD style).
            if (w.AmmoInMagazine == 0 && w.CanReload && !IsReloading && !IsSwitching && now >= nextFireTime)
                StartReload(w);

            ApplyToPlayer(player, def);
        }

        private void ApplyToPlayer(PlayerController player, WeaponDefinition def)
        {
            if (motor != null)
            {
                motor.AimingDownSights = AimAmount > 0.5f;
                motor.WeaponSpeedMultiplier = def != null ? def.moveSpeedMultiplier : 1f;
            }
            if (player != null)
                player.LookSensitivityScale = def != null ? Mathf.Lerp(1f, def.adsSensitivityMultiplier, AimAmount) : 1f;
            if (look != null)
                look.SetFieldOfView(def != null ? Mathf.Lerp(look.BaseFieldOfView, def.adsFieldOfView, AimAmount) : look.BaseFieldOfView, 40f);
        }

        // ------------------------------------------------------------------ firing

        private void FireOnce(WeaponInstance w)
        {
            var def = w.Definition;
            w.AmmoInMagazine--;
            nextFireTime = Time.time + def.SecondsPerShot / Mathf.Max(0.1f, FireRateMultiplier);

            GetShotRay(def.range, out Vector3 origin, out Vector3 forward);

            if (def.special == SpecialEffect.Rocket)
            {
                // the rocket leaves the tube on the right shoulder, a little ahead, and flies where the sights point
                Vector3 dir = RandomInCone(forward, CurrentSpread);
                Vector3 up = Vector3.Cross(dir, Vector3.Cross(Vector3.up, dir)).normalized;
                Vector3 right = Vector3.Cross(up, dir).normalized;
                Vector3 start = origin + dir * 0.7f + right * (CameraBehindPlayer ? 0f : 0.06f) - up * 0.04f;
                Vector3 aimPoint = Physics.Raycast(origin, dir, out var aimHit, def.range, ~(1 << LayerMask.NameToLayer("Viewmodel")), QueryTriggerInteraction.Ignore)
                    && !aimHit.collider.transform.IsChildOf(transform) ? aimHit.point : origin + dir * def.range;
                Vector3 fly = (aimPoint - start).sqrMagnitude > 1f ? (aimPoint - start).normalized : dir;
                RocketProjectile.Launch(def, gameObject, start, fly);
                if (look != null)
                {
                    float m = Mathf.Lerp(1f, def.adsRecoilMultiplier, AimAmount);
                    look.AddRecoil(def.recoilUp * m, UnityEngine.Random.Range(-def.recoilSide, def.recoilSide) * m);
                }
                Fired?.Invoke(w);
                return;
            }

            Health firstDamaged = null;
            Vector3 firstPoint = Vector3.zero;
            for (int p = 0; p < Mathf.Max(1, def.pelletsPerShot); p++)
            {
                Vector3 dir = RandomInCone(forward, CurrentSpread);
                var (end, damagedHealth, damagedPoint) = TraceBullet(origin, dir, def);
                if (firstDamaged == null && damagedHealth != null) { firstDamaged = damagedHealth; firstPoint = damagedPoint; }
                Tracer?.Invoke(origin, end, def.tracerColor);
            }

            if (def.special == SpecialEffect.ChainLightning && firstDamaged != null)
                DoChainLightning(def, firstDamaged, firstPoint);

            bloom = Mathf.Min(maxBloom, bloom + bloomPerShot);
            if (look != null)
            {
                float mult = Mathf.Lerp(1f, def.adsRecoilMultiplier, AimAmount);
                look.AddRecoil(def.recoilUp * mult, UnityEngine.Random.Range(-def.recoilSide, def.recoilSide) * mult);
            }
            Fired?.Invoke(w);
        }

        /// <summary>
        /// True when the camera has been pulled back behind the player (third-person view):
        /// the camera then sits away from its pivot at the player's eyes.
        /// </summary>
        public bool CameraBehindPlayer => aimOrigin != null && aimOrigin.parent != null && aimOrigin.localPosition.sqrMagnitude > 0.0001f;

        /// <summary>
        /// Where a shot starts and which way it goes (before spread).
        /// First person: from the camera straight along the view.
        /// Third person: from the player's eyes toward whatever is under the screen centre,
        /// so the HUD reticle shows where shots land and walls behind the player never block them.
        /// </summary>
        public void GetShotRay(float range, out Vector3 origin, out Vector3 forward)
        {
            origin = aimOrigin != null ? aimOrigin.position : transform.position + Vector3.up * 1.6f;
            forward = aimOrigin != null ? aimOrigin.forward : transform.forward;
            if (!CameraBehindPlayer) return;

            Vector3 cam = origin, view = forward;
            Vector3 eye = aimOrigin.parent.position;
            float skip = Mathf.Max(0f, Vector3.Dot(eye - cam, view)); // ignore anything between the camera and the player
            Vector3 target = cam + view * (skip + range);
            int count = Physics.RaycastNonAlloc(cam, view, HitBuffer, skip + range, hitMask, QueryTriggerInteraction.Ignore);
            Array.Sort(HitBuffer, 0, count, RaycastDistanceComparer.Instance);
            for (int i = 0; i < count; i++)
            {
                var h = HitBuffer[i];
                if (h.distance <= skip || h.collider.transform.root == transform.root) continue;
                var t = Hitbox.Resolve(h.collider, out Health th, out _);
                if (t != null && (!t.CanTakeDamage || PlayerHealth.Is(th))) continue; // bullets pass through dead bodies and teammates too
                target = h.point;
                break;
            }
            Vector3 toTarget = target - eye;
            origin = eye;
            if (toTarget.sqrMagnitude > 0.0025f) forward = toTarget.normalized;
        }

        private (Vector3 end, Health damaged, Vector3 damagedPoint) TraceBullet(Vector3 origin, Vector3 dir, WeaponDefinition def)
        {
            damagedThisPellet.Clear();
            int count = Physics.RaycastNonAlloc(origin, dir, HitBuffer, def.range, hitMask, QueryTriggerInteraction.Ignore);
            Array.Sort(HitBuffer, 0, count, RaycastDistanceComparer.Instance);

            int penetrated = 0;
            Health firstHealth = null;
            Vector3 firstPoint = Vector3.zero;
            Vector3 end = origin + dir * def.range;
            for (int i = 0; i < count; i++)
            {
                var h = HitBuffer[i];
                if (h.collider.transform.root == transform.root) continue; // never shoot yourself

                var target = Hitbox.Resolve(h.collider, out Health health, out bool head);
                if (PlayerHealth.Is(health)) continue; // no friendly fire: bullets pass a teammate
                if (target != null && target.CanTakeDamage)
                {
                    if (health != null && damagedThisPellet.Contains(health)) continue;
                    float dmg = def.DamageAtDistance(h.distance) * (head ? def.headshotMultiplier : 1f);
                    target.TakeDamage(new DamageInfo(dmg, h.point, dir, transform.root.gameObject, def.weaponId, head));
                    if (health != null) damagedThisPellet.Add(health);
                    if (firstHealth == null) { firstHealth = health; firstPoint = h.point; }
                    Hit?.Invoke(new ShotHit
                    {
                        Point = h.point, Normal = h.normal, Collider = h.collider, HitDamageable = true,
                        Headshot = head, Killed = health != null && health.IsDead, Damage = dmg
                    });
                    penetrated++;
                    if (penetrated >= Mathf.Max(1, def.penetration)) { end = h.point; break; }
                }
                else if (target == null)
                {
                    // Solid world: bullet stops here.
                    Hit?.Invoke(new ShotHit { Point = h.point, Normal = h.normal, Collider = h.collider });
                    end = h.point;
                    break;
                }
                // else: a dead body's collider, bullets pass through.
            }
            return (end, firstHealth, firstPoint);
        }

        private void DoChainLightning(WeaponDefinition def, Health first, Vector3 firstPoint)
        {
            var points = new List<Vector3> { firstPoint };
            var hitSet = new HashSet<Health> { first };
            Vector3 currentPos = firstPoint;
            float dmg = def.damage;
            for (int i = 0; i < def.chainTargets; i++)
            {
                dmg *= def.chainDamageFalloff;
                int n = Physics.OverlapSphereNonAlloc(currentPos, def.chainRadius, OverlapBuffer, hitMask, QueryTriggerInteraction.Ignore);
                Health best = null; float bestDist = float.MaxValue; Vector3 bestPos = Vector3.zero;
                for (int k = 0; k < n; k++)
                {
                    var c = OverlapBuffer[k];
                    if (c.transform.root == transform.root) continue;
                    Hitbox.Resolve(c, out Health h, out _);
                    if (h == null) h = c.GetComponentInParent<Health>();
                    if (h == null || hitSet.Contains(h) || !h.CanTakeDamage || PlayerHealth.Is(h)) continue;
                    Vector3 pos = c.bounds.center;
                    float d = (pos - currentPos).sqrMagnitude;
                    if (d < bestDist) { bestDist = d; best = h; bestPos = pos; }
                }
                if (best == null) break;
                hitSet.Add(best);
                best.TakeDamage(new DamageInfo(dmg, bestPos, (bestPos - currentPos).normalized, transform.root.gameObject, def.weaponId));
                Hit?.Invoke(new ShotHit { Point = bestPos, Normal = -(bestPos - currentPos).normalized, HitDamageable = true, Killed = best.IsDead, Damage = dmg });
                points.Add(bestPos);
                currentPos = bestPos;
            }
            ChainLightning?.Invoke(points);
        }

        private static Vector3 RandomInCone(Vector3 forward, float halfAngleDegrees)
        {
            if (halfAngleDegrees <= 0.001f) return forward;
            // Uniform point in a disc, then tilt the forward vector by it.
            Vector2 r = UnityEngine.Random.insideUnitCircle * Mathf.Tan(halfAngleDegrees * Mathf.Deg2Rad);
            Vector3 right = Vector3.Cross(Vector3.up, forward);
            if (right.sqrMagnitude < 0.001f) right = Vector3.right;
            right.Normalize();
            Vector3 up = Vector3.Cross(forward, right);
            return (forward + right * r.x + up * r.y).normalized;
        }

        // ------------------------------------------------------------------ knife

        /// <summary>Called by MeleeController. Starting a knife swing cancels a reload (COD style).</summary>
        public void SetMeleeBusy(bool busy)
        {
            if (busy == MeleeBusy) return;
            MeleeBusy = busy;
            if (!busy) return;
            if (IsReloading) { IsReloading = false; ReloadFinished?.Invoke(Current); }
            burstRemaining = 0;
            semiQueued = false;
        }

        /// <summary>Called by PlayerReviveState. Starting a revive cancels a reload, like the knife.</summary>
        public void SetReviveBusy(bool busy)
        {
            if (busy == ReviveBusy) return;
            ReviveBusy = busy;
            if (!busy) return;
            if (IsReloading) { IsReloading = false; ReloadFinished?.Invoke(Current); }
            burstRemaining = 0;
            semiQueued = false;
        }

        /// <summary>Called by ThrowController. A throw cancels a reload, like the knife.</summary>
        public void SetThrowBusy(bool busy)
        {
            if (busy == ThrowBusy) return;
            ThrowBusy = busy;
            if (!busy) return;
            if (IsReloading) { IsReloading = false; ReloadFinished?.Invoke(Current); }
            burstRemaining = 0;
            semiQueued = false;
        }

        /// <summary>Lets the knife use the same hit markers and blood/spark effects as bullets.</summary>
        public void ReportExternalHit(ShotHit hit) => Hit?.Invoke(hit);

        // ------------------------------------------------------------------ reload / equip / last stand

        private void StartReload(WeaponInstance w)
        {
            IsReloading = true;
            reloadDuration = ReloadTime(w.Definition);
            reloadEndTime = Time.time + reloadDuration;
            ReloadStarted?.Invoke(w);
        }

        private void FinishReload(WeaponInstance w)
        {
            IsReloading = false;
            ReloadFinished?.Invoke(w);
        }

        private void BeginEquip()
        {
            var w = Current;
            equippedInstance = w;
            IsReloading = false;
            burstRemaining = 0;
            semiQueued = false;
            AimAmount = 0f;
            if (w == null) return;
            IsSwitching = true;
            switchDuration = w.Definition.equipTime;
            switchEndTime = Time.time + switchDuration;
            Equipped?.Invoke(w);
        }

        /// <summary>Takes hold of a mounted gun: its ammo becomes the current weapon until Dismount (the carried guns are kept).</summary>
        public void Mount(MountedGun gun, WeaponInstance ammo)
        {
            if (gun == null || ammo == null) return;
            Mounted = gun;
            mountedInstance = ammo;
            BeginEquip();
        }

        /// <summary>Lets go of the mounted gun and brings the carried gun back up.</summary>
        public void Dismount()
        {
            if (Mounted == null) return;
            Mounted = null;
            mountedInstance = null;
            BeginEquip();
        }

        /// <summary>Downed: only a pistol can be used.</summary>
        public void EnterLastStand()
        {
            if (InLastStand) return;
            InLastStand = true;
            slotBeforeLastStand = inventory != null ? inventory.CurrentSlot : 0;
            int pistolSlot = -1;
            if (inventory != null)
                for (int i = 0; i < WeaponInventory.SlotCount; i++)
                {
                    var s = inventory.GetSlot(i);
                    if (s != null && s.Definition.weaponClass == WeaponClass.Pistol) { pistolSlot = i; break; }
                }
            if (pistolSlot >= 0) inventory.Select(pistolSlot, true);
            else if (lastStandWeapon != null) { lastStandInstance = new WeaponInstance(lastStandWeapon); }
            BeginEquip();
        }

        public void ExitLastStand()
        {
            if (!InLastStand) return;
            InLastStand = false;
            lastStandInstance = null;
            if (inventory != null) inventory.Select(slotBeforeLastStand, true);
            BeginEquip();
        }

        [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
        private sealed class RaycastDistanceComparer : IComparer<RaycastHit>
        {
            public static readonly RaycastDistanceComparer Instance = new RaycastDistanceComparer();
            public int Compare(RaycastHit a, RaycastHit b) => a.distance.CompareTo(b.distance);
        }
    }
}
