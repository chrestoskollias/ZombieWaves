using System;
using UnityEngine;
using ZombieWaves.Combat;
using ZombieWaves.Input;
using ZombieWaves.Player;

namespace ZombieWaves.Weapons
{
    /// <summary>
    /// The knife (E / right stick press), COD style: a quick slash in front of you that
    /// works with any gun in hand. It cancels a reload, can't be used while downed, and
    /// blocks shooting until the swing is over. Gameplay only: the first-person knife
    /// (WeaponViewmodel) and the body animation (PlayerBodyAnimator) listen to its events.
    /// </summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public class MeleeController : MonoBehaviour, IPlayerTickable
    {
        [SerializeField] private WeaponController weapons;
        [SerializeField] private PlayerMotor motor;
        [SerializeField] private PlayerHealth health;
        [SerializeField] private PlayerLook look;
        [Tooltip("Where the slash starts: the player camera.")]
        [SerializeField] private Transform aimOrigin;
        [SerializeField] private LayerMask hitMask = ~0;

        [Header("Knife")]
        [Tooltip("Kills any zombie in one slash up to round 10, then takes more.")]
        [SerializeField] private float damage = 150f;
        [SerializeField] private float range = 1.9f;
        [SerializeField] private float radius = 0.3f;
        [Tooltip("Seconds from the key press to the blade landing.")]
        [SerializeField] private float impactTime = 0.14f;
        [Tooltip("Seconds the whole swing takes (no shooting until it is over).")]
        [SerializeField] private float duration = 0.6f;

        public int TickOrder => 9; // before WeaponController so the gun sees the knife the same frame

        public bool IsAttacking { get; private set; }
        /// <summary>0..1 through the current swing.</summary>
        public float AttackProgress => IsAttacking ? Mathf.Clamp01((Time.time - startTime) / duration) : 0f;
        public float ImpactFraction => impactTime / duration;
        public float Duration => duration;
        public float Damage => damage;
        public int AttackCount { get; private set; }
        public int HitCount { get; private set; }

        /// <summary>The swing started (animations).</summary>
        public event Action Started;
        /// <summary>The blade reached its target: true if it hit a zombie.</summary>
        public event Action<bool> Impact;

        private float startTime;
        private bool impactDone;
        private static readonly RaycastHit[] Buffer = new RaycastHit[128];

        private void Awake()
        {
            if (weapons == null) weapons = GetComponent<WeaponController>();
            if (motor == null) motor = GetComponent<PlayerMotor>();
            if (health == null) health = GetComponent<PlayerHealth>();
            if (look == null) look = GetComponent<PlayerLook>();
        }

        public void Tick(PlayerController player, in PlayerInputFrame input, float dt)
        {
            bool downed = health != null && health.State != PlayerHealth.LifeState.Alive;
            if (downed) { if (IsAttacking) Stop(); return; }

            if (input.MeleePressed && !IsAttacking && CanStart()) Begin();

            if (!IsAttacking) return;
            float t = Time.time - startTime;
            if (!impactDone && t >= impactTime) { impactDone = true; DoImpact(); }
            if (t >= duration) Stop();
        }

        private bool CanStart()
        {
            if (weapons != null && (weapons.IsSwitching || weapons.ReviveBusy || weapons.ThrowBusy)) return false;
            if (motor != null && motor.IsChangingStance) return false;
            return true;
        }

        private void Begin()
        {
            IsAttacking = true;
            impactDone = false;
            startTime = Time.time;
            AttackCount++;
            if (weapons != null) weapons.SetMeleeBusy(true);
            Started?.Invoke();
        }

        private void Stop()
        {
            IsAttacking = false;
            if (weapons != null) weapons.SetMeleeBusy(false);
        }

        /// <summary>Online: the other player's swing (their PC does the damage).</summary>
        public void RemoteSwing(bool on)
        {
            if (on == IsAttacking) return;
            IsAttacking = on;
            if (!on) return;
            startTime = Time.time;
            AttackCount++;
            Started?.Invoke();
        }

        private void DoImpact()
        {
            Vector3 origin = aimOrigin != null ? aimOrigin.position : transform.position + Vector3.up * 1.6f;
            Vector3 fwd = aimOrigin != null ? aimOrigin.forward : transform.forward;
            // Start a little behind the eye so a zombie pressed right up against you still counts.
            Vector3 start = origin - fwd * 0.2f;
            int n = Physics.SphereCastNonAlloc(start, radius, fwd, Buffer, range + 0.2f, hitMask, QueryTriggerInteraction.Ignore);
            Array.Sort(Buffer, 0, n, DistanceComparer.Instance);

            bool hitZombie = false;
            for (int i = 0; i < n; i++)
            {
                var h = Buffer[i];
                if (h.collider.transform.root == transform.root) continue; // never yourself
                Vector3 point = h.distance <= 0f ? h.collider.ClosestPoint(origin) : h.point;
                Vector3 normal = h.distance <= 0f ? -fwd : h.normal;

                var target = Hitbox.Resolve(h.collider, out Health targetHealth, out bool head);
                if (PlayerHealth.Is(targetHealth)) continue; // never a teammate
                if (target != null && target.CanTakeDamage)
                {
                    target.TakeDamage(new DamageInfo(damage, point, fwd, transform.root.gameObject, DamageInfo.KnifeWeaponId, head));
                    hitZombie = true;
                    HitCount++;
                    weapons?.ReportExternalHit(new ShotHit
                    {
                        Point = point, Normal = normal, Collider = h.collider, HitDamageable = true,
                        Headshot = head, Killed = targetHealth != null && targetHealth.IsDead, Damage = damage
                    });
                    break; // one zombie per slash
                }
                if (target == null)
                {
                    // A wall or the floor in the way: sparks, and the slash stops here.
                    weapons?.ReportExternalHit(new ShotHit { Point = point, Normal = normal, Collider = h.collider });
                    break;
                }
                // else a dead body: the blade goes past it
            }
            if (look != null) look.AddRecoil(hitZombie ? 1.2f : 0.5f, hitZombie ? -1.5f : -0.8f);
            Impact?.Invoke(hitZombie);
        }

        [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
        private sealed class DistanceComparer : System.Collections.Generic.IComparer<RaycastHit>
        {
            public static readonly DistanceComparer Instance = new DistanceComparer();
            public int Compare(RaycastHit a, RaycastHit b) => a.distance.CompareTo(b.distance);
        }
    }
}
