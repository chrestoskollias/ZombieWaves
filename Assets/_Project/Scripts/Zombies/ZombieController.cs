using System;
using UnityEngine;
using UnityEngine.AI;
using ZombieWaves.Combat;
using ZombieWaves.Level;
using ZombieWaves.Player;

namespace ZombieWaves.Zombies
{
    /// <summary>
    /// One zombie's brain: a small state machine on top of a NavMeshAgent.
    ///
    ///   Spawning  -> stands up for a moment after appearing
    ///   Chasing   -> walks/runs to the nearest standing player (re-checked every 0.5 s)
    ///   ToWindow  -> the player can't be reached on foot, so head for a barricade
    ///   Tearing   -> rips boards off the barricade one at a time
    ///   Vaulting  -> climbs through the open window, then chases again
    ///   Attacking -> wind-up swing (dodgeable), damage lands at the end of the wind-up
    ///   Staggered -> flinches after a big hit
    ///   Dead      -> goes limp as a physics ragdoll (limbs may be torn off), sinks into the floor
    ///                in its last second and goes back to the pool after 5 s
    ///
    /// The hit lands on a timer that is synced to the attack animation (the animation is
    /// sped up so its impact frame matches the wind-up). That keeps damage working when
    /// the zombie is off-screen and is easy to run on the host only once co-op arrives.
    /// </summary>
    [RequireComponent(typeof(NavMeshAgent), typeof(Health))]
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public partial class ZombieController : MonoBehaviour
    {
        public enum State { Inactive, Spawning, Chasing, ToWindow, Tearing, Vaulting, Attacking, Staggered, Dead }

        [Header("Animation (filled in by the zombie builder)")]
        [SerializeField] private Animator animator;
        [Tooltip("Time in the attack clip where the hand connects, and the clip length (seconds).")]
        [SerializeField] private float attackClipImpact = 0.5f;
        [SerializeField] private float attackClipLength = 1.2f;
        [Tooltip("Ground speed the walk / run clips were recorded at (m/s).")]
        [SerializeField] private float walkClipSpeed = 1f;
        [SerializeField] private float runClipSpeed = 4f;
        [SerializeField] private float hitClipLength = 0.8f;
        [Tooltip("Placeholder bodies have no animator: they lean and tip over instead.")]
        [SerializeField] private Transform placeholderBody;

        [Header("Timings")]
        [SerializeField] private float thinkInterval = 0.5f;
        [SerializeField] private float spawnTime = 0.6f;
        [SerializeField] private float despawnDelay = 5f;
        [Tooltip("Seconds at the end of the despawn delay in which the body sinks into the floor.")]
        [SerializeField] private float sinkTime = 1f;
        [SerializeField] private float sinkDepth = 0.6f;

        private NavMeshAgent agent;
        private Health health;
        private Collider[] colliders;
        private ZombieRagdoll ragdoll;
        private ZombieGore gore;
        private ZombieSpawner spawner;
        private NavMeshPath path;

        private ZombieDefinition def;
        private State state = State.Inactive;
        private float stateTime;
        private float nextThink;
        private float nextStaggerAllowed;
        private float staggerDuration;   // def.staggerTime for a flinch, longer for a flashbang stun
        private bool attackLanded;
        private float nextTear;
        private bool tearLanded;
        private Barricade barricade;
        private ZombieWindowClimb climb;
        private bool vaultStarted;
        private Vector3 vaultFrom, vaultMid, vaultTo;
        private Quaternion vaultRot;
        private float despawnAt;
        private Quaternion placeholderRest;

        private static readonly int MoveBlendId = Animator.StringToHash("MoveBlend");
        private static readonly int GaitId = Animator.StringToHash("Gait");
        private static readonly int LocoRateId = Animator.StringToHash("LocoRate");
        private static readonly int AttackRateId = Animator.StringToHash("AttackRate");
        private static readonly int HitRateId = Animator.StringToHash("HitRate");
        private static readonly int ClimbRateId = Animator.StringToHash("ClimbRate");
        public const string LocomotionState = "Locomotion", AttackState = "Attack", TearState = "Tear",
                            HitState = "Hit", DeathState = "Death", VaultState = "Vault";
        private static readonly int LocomotionHash = Animator.StringToHash(LocomotionState);
        private static readonly int AttackHash = Animator.StringToHash(AttackState);
        private static readonly int TearHash = Animator.StringToHash(TearState);
        private static readonly int HitHash = Animator.StringToHash(HitState);
        private static readonly int DeathHash = Animator.StringToHash(DeathState);
        private static readonly int VaultHash = Animator.StringToHash(VaultState);

        public ZombieDefinition Definition => def;
        public State CurrentState => state;
        public Health Health => health;
        public PlayerHealth Target { get; private set; }
        public Barricade TargetBarricade => barricade;
        public Animator Animator => animator;
        public ZombieRagdoll Ragdoll => ragdoll;
        public ZombieGore Gore => gore;
        public bool IsDead => state == State.Dead || state == State.Inactive;
        /// <summary>Dazed by a flashbang: stands still and can't attack until this runs out.</summary>
        public bool IsStunned => state == State.Staggered && stunned;
        public float StunTimeLeft => IsStunned ? Mathf.Max(0f, staggerDuration - stateTime) : 0f;
        private bool stunned, stunIdle;
        public int BoardsTorn { get; private set; }
        public int AttacksLanded { get; private set; }
        /// <summary>Ground speed for this life (the type's speed times the round's speed-up).</summary>
        public float MoveSpeed { get; private set; }

        /// <summary>Raised when this zombie dies: (zombie, killing blow).</summary>
        public event Action<ZombieController, DamageInfo> Killed;

        private void Awake()
        {
            agent = GetComponent<NavMeshAgent>();
            health = GetComponent<Health>();
            ragdoll = GetComponent<ZombieRagdoll>();
            gore = GetComponent<ZombieGore>();
            colliders = GetComponentsInChildren<Collider>(true);
            // Hand/foot colliders that only the ragdoll uses stay off while the zombie is alive.
            if (ragdoll != null) colliders = Array.FindAll(colliders, c => !ragdoll.IsRagdollOnly(c));
            path = new NavMeshPath();
            if (animator == null) animator = GetComponentInChildren<Animator>();
            if (animator != null) climb = animator.GetComponent<ZombieWindowClimb>();
            if (placeholderBody != null) placeholderRest = placeholderBody.localRotation;
        }

        /// <summary>Instant Kill power-up: returns true while it runs. Null = off.</summary>
        public static Func<bool> InstantKillProvider;

        private void OnEnable()
        {
            health.Damaged += OnDamaged;
            health.Died += OnDied;
            health.IncomingDamageFilter = FilterDamage;
        }

        private void OnDisable()
        {
            health.Damaged -= OnDamaged;
            health.Died -= OnDied;
            if (health.IncomingDamageFilter == FilterDamage) health.IncomingDamageFilter = null;
        }

        /// <summary>During Instant Kill any hit from a player kills.</summary>
        private DamageInfo FilterDamage(DamageInfo info)
        {
            if (InstantKillProvider != null && InstantKillProvider() && info.Source != null
                && info.Source.GetComponentInParent<PlayerHealth>() != null)
                info.Amount = Mathf.Max(info.Amount, health.Current + 1f);
            return info;
        }

        // ================================================================== lifecycle

        /// <summary>Called by the spawner each time this zombie is taken from the pool.</summary>
        public void Init(ZombieDefinition definition, ZombieSpawner owner, Vector3 position, Quaternion rotation, float healthMultiplier = 1f, float speedMultiplier = 1f)
        {
            puppet = false;
            health.Forward = null;
            def = definition;
            spawner = owner;
            if (gore != null) gore.Clear();
            if (ragdoll != null) { ragdoll.ResetToRest(); ragdoll.SetSize(def.scale); }
            transform.SetPositionAndRotation(position, rotation);
            transform.localScale = Vector3.one * def.scale;

            health.SetMax(def.maxHealth * Mathf.Max(0.01f, healthMultiplier), true);
            if (health.IsDead) health.Revive(1f);

            foreach (var c in colliders) if (c != null) c.enabled = true;

            agent.enabled = true;
            MoveSpeed = def.moveSpeed * Mathf.Max(0.1f, speedMultiplier);
            agent.speed = MoveSpeed;
            agent.angularSpeed = def.turnSpeed * 2f;
            agent.acceleration = Mathf.Max(8f, MoveSpeed * 6f);
            agent.avoidancePriority = UnityEngine.Random.Range(30, 70);
            agent.autoBraking = true;
            if (NavMesh.SamplePosition(position, out var hit, 3f, NavMesh.AllAreas)) agent.Warp(hit.position);
            else agent.Warp(position);

            barricade = null;
            Target = null;
            BoardsTorn = 0;
            AttacksLanded = 0;
            nextStaggerAllowed = 0f;
            stunned = false;
            vaultStarted = false;
            if (climb != null) climb.End();

            if (animator != null)
            {
                animator.Rebind();
                animator.Update(0f);
                animator.SetFloat(GaitId, def.runs ? 1f : 0f);
                animator.Play(LocomotionHash, 0, UnityEngine.Random.value); // de-sync the shamble
            }
            if (placeholderBody != null) placeholderBody.localRotation = placeholderRest;

            SetState(State.Spawning);
            nextThink = Time.time + spawnTime + UnityEngine.Random.Range(0f, thinkInterval);
        }

        private void SetState(State s)
        {
            state = s;
            stateTime = 0f;
            bool moving = s == State.Chasing || s == State.ToWindow || (s == State.Vaulting && !vaultStarted);
            if (agent.enabled && agent.isOnNavMesh)
            {
                agent.isStopped = !moving;
                agent.updateRotation = moving;
                if (!moving) agent.velocity = Vector3.zero;
            }
        }

        private void Play(int stateHash, float fade = 0.1f)
        {
            if (animator != null && animator.isActiveAndEnabled) animator.CrossFadeInFixedTime(stateHash, fade);
            AnimPlayed?.Invoke(this, stateHash, fade);
        }

        // ================================================================== update

        private void Update()
        {
            if (def == null || state == State.Inactive) return;
            float dt = Time.deltaTime;
            stateTime += dt;
            if (puppet && state != State.Dead) { UpdatePuppet(); return; }

            switch (state)
            {
                case State.Spawning:
                    if (stateTime >= spawnTime) { SetState(State.Chasing); Think(); }
                    break;
                case State.Chasing: UpdateChasing(); break;
                case State.ToWindow: UpdateToWindow(); break;
                case State.Tearing: UpdateTearing(dt); break;
                case State.Vaulting: UpdateVaulting(); break;
                case State.Attacking: UpdateAttacking(dt); break;
                case State.Staggered:
                    if (stateTime >= staggerDuration) { stunned = false; SetState(State.Chasing); Think(); Play(LocomotionHash, 0.2f); }
                    // dazed: after the flinch it sways on the spot (standing idle) until the stun wears off
                    else if (stunned && !stunIdle && stateTime >= def.staggerTime + 0.1f) { stunIdle = true; Play(LocomotionHash, 0.35f); }
                    break;
                case State.Dead:
                    if (placeholderBody != null)
                        placeholderBody.localRotation = Quaternion.Slerp(placeholderBody.localRotation, placeholderRest * Quaternion.Euler(-85f, 0f, 0f), dt * 6f);
                    if (ragdoll != null && ragdoll.Active && Time.time >= despawnAt - sinkTime)
                    {
                        ragdoll.BeginSink();
                        float step = sinkDepth / Mathf.Max(0.05f, sinkTime) * dt;
                        transform.position += Vector3.down * step;
                        if (gore != null) gore.Sink(step);
                    }
                    if (Time.time >= despawnAt) Despawn();
                    break;
            }

            UpdateAnimatorParams();
        }

        private void UpdateAnimatorParams()
        {
            if (animator == null || !animator.isActiveAndEnabled) return;
            float speed = puppet ? puppetSpeed : agent.enabled ? new Vector2(agent.velocity.x, agent.velocity.z).magnitude : 0f;
            float clipSpeed = def.runs ? runClipSpeed : walkClipSpeed;
            float move = Mathf.Clamp01(speed / Mathf.Max(0.1f, MoveSpeed * 0.5f));
            animator.SetFloat(MoveBlendId, move, 0.12f, Time.deltaTime);
            float rate = speed > 0.05f ? Mathf.Clamp(speed / Mathf.Max(0.1f, clipSpeed), 0.5f, 2.5f) : 1f;
            animator.SetFloat(LocoRateId, Mathf.Lerp(1f, rate, move));
            animator.SetFloat(AttackRateId, Mathf.Clamp(attackClipImpact / Mathf.Max(0.1f, def.attackWindup), 0.3f, 4f));
            animator.SetFloat(HitRateId, Mathf.Clamp(hitClipLength / Mathf.Max(0.1f, def.staggerTime + 0.25f), 0.5f, 3f));
        }

        /// <summary>Re-checks the target and the route. Runs every 0.5 s, never every frame.</summary>
        private void Think()
        {
            nextThink = Time.time + thinkInterval;
            if (!agent.enabled || !agent.isOnNavMesh) return;

            Target = FindNearestTarget();
            if (Target == null)
            {
                agent.ResetPath();
                barricade = null;
                if (state != State.Chasing) SetState(State.Chasing);
                return;
            }

            // Can we walk straight to the player?
            Vector3 goal = Target.transform.position;
            if (NavMesh.SamplePosition(goal, out var hit, 2f, NavMesh.AllAreas)) goal = hit.position;
            if (agent.CalculatePath(goal, path) && path.status == NavMeshPathStatus.PathComplete)
            {
                barricade = null;
                if (state != State.Chasing) SetState(State.Chasing);
                agent.stoppingDistance = def.attackRange * 0.7f;
                agent.SetPath(path);
                return;
            }

            // No: get in through a window.
            if (barricade == null) barricade = PickBarricade();
            if (barricade == null)
            {
                // Nothing to climb through: get as close as we can.
                if (state != State.Chasing) SetState(State.Chasing);
                agent.stoppingDistance = def.attackRange * 0.7f;
                agent.SetDestination(goal);
                return;
            }
            if (state != State.ToWindow && state != State.Tearing) SetState(State.ToWindow);
            if (state == State.ToWindow)
            {
                agent.stoppingDistance = 0.15f;
                agent.SetDestination(barricade.ZombieAttackPoint.position);
            }
        }

        private PlayerHealth FindNearestTarget()
        {
            PlayerHealth best = null;
            float bestScore = float.MaxValue;
            Vector3 me = transform.position;
            foreach (var p in PlayerHealth.All)
            {
                if (p == null || !p.IsAliveAndStanding) continue;
                Vector3 d = p.transform.position - me;
                // Height counts double so a player upstairs is "further" than one on the same floor.
                float score = d.x * d.x + d.z * d.z + 4f * d.y * d.y;
                if (score < bestScore) { bestScore = score; best = p; }
            }
            return best;
        }

        private Barricade PickBarricade()
        {
            var list = spawner != null ? spawner.Barricades : null;
            if (list == null || list.Count == 0) return null;
            Barricade best = null;
            float bestScore = float.MaxValue;
            Vector3 me = transform.position;
            Vector3 targetPos = Target != null ? Target.transform.position : me;
            foreach (var b in list)
            {
                if (b == null || b.ZombieAttackPoint == null) continue;
                Vector3 ap = b.ZombieAttackPoint.position;
                if (!agent.CalculatePath(ap, path) || path.status != NavMeshPathStatus.PathComplete) continue;
                // Prefer windows that are close to us and lead towards the player.
                float score = (ap - me).sqrMagnitude + 0.5f * (b.PlayerRepairPoint.position - targetPos).sqrMagnitude;
                if (score < bestScore) { bestScore = score; best = b; }
            }
            return best;
        }

        private void UpdateChasing()
        {
            if (Time.time >= nextThink) Think();
            if (Target == null || state != State.Chasing) return;
            if (!Target.IsAliveAndStanding) { Think(); return; }

            Vector3 d = Target.transform.position - transform.position;
            float flat = new Vector2(d.x, d.z).magnitude;
            if (flat <= def.attackRange && Mathf.Abs(d.y) < 1.4f)
            {
                SetState(State.Attacking);
                attackLanded = false;
                Play(AttackHash, 0.08f);
            }
        }

        private void UpdateToWindow()
        {
            if (Time.time >= nextThink) Think();
            if (state != State.ToWindow || barricade == null) return;
            Vector3 ap = barricade.ZombieAttackPoint.position;
            Vector3 d = ap - transform.position;
            if (new Vector2(d.x, d.z).magnitude < 1.6f && Mathf.Abs(d.y) < 1.2f)
            {
                SetState(State.Tearing);
                nextTear = Time.time + 0.3f;
                tearLanded = true;
            }
        }

        private void UpdateTearing(float dt)
        {
            if (barricade == null) { SetState(State.Chasing); Think(); return; }
            FaceTowards(barricade.ZombieAttackPoint.position + barricade.ZombieAttackPoint.forward, dt);

            // Mid-swing: finish the swing before doing anything else.
            if (!tearLanded)
            {
                if (Time.time >= nextTear - def.tearInterval + Mathf.Min(def.attackWindup, def.tearInterval * 0.6f))
                {
                    tearLanded = true;
                    if (barricade.TryTearBoard()) BoardsTorn++;
                }
                return;
            }

            if (Time.time >= nextThink)
            {
                Think();
                if (state != State.Tearing) return;
            }

            if (barricade.IsBroken)
            {
                if (barricade.TryClaimVault(this, def.vaultTime + 3f))
                {
                    vaultStarted = false;
                    SetState(State.Vaulting);
                    agent.stoppingDistance = 0.05f;
                    agent.SetDestination(barricade.ZombieAttackPoint.position);
                    Play(LocomotionHash, 0.15f);
                }
                return; // someone else is climbing through: wait our turn
            }

            if (Time.time >= nextTear)
            {
                nextTear = Time.time + def.tearInterval;
                tearLanded = false;
                Play(TearHash, 0.1f);
            }
        }

        private void UpdateVaulting()
        {
            if (barricade == null) { FinishVault(transform.position); return; }
            if (!vaultStarted)
            {
                // Step up to the window first.
                Vector3 ap = barricade.ZombieAttackPoint.position;
                Vector3 d = ap - transform.position;
                float flatDist = new Vector2(d.x, d.z).magnitude;
                bool close = flatDist < 0.35f || (stateTime >= 3f && flatDist < 1.2f); // crowded: close enough
                if (!barricade.IsBroken || (!close && stateTime >= 3f))
                {
                    // Boards went back up, or we couldn't get to the window: back to tearing.
                    SetState(State.Tearing);
                    nextTear = Time.time + 0.2f;
                    tearLanded = true;
                    return;
                }
                if (!close) return;

                vaultStarted = true;
                barricade.TryClaimVault(this, def.vaultTime + 0.5f);
                agent.enabled = false; // leave the NavMesh while climbing
                vaultFrom = transform.position;
                vaultTo = barricade.PlayerRepairPoint.position;
                Vector3 sill = barricade.transform.position;
                vaultMid = new Vector3(sill.x, sill.y + 0.05f, sill.z);
                vaultRot = Quaternion.LookRotation(Flat(vaultTo - vaultFrom), Vector3.up);
                stateTime = 0f;
                if (ClimbAnimated)
                {
                    // Hands on the sill, step up, crouch in the window, step down inside (ZombieWindowClimb).
                    climb.Begin(barricade.transform, barricade.ZombieAttackPoint.position.y, barricade.PlayerRepairPoint.position.y, transform);
                    vaultTo = climb.EndPoint;
                    animator.SetFloat(ClimbRateId, 1f / Mathf.Max(0.1f, def.vaultTime));
                    Play(VaultHash, 0.25f);
                }
                else Play(VaultHash, 0.1f);
                return;
            }

            if (ClimbAnimated && climb.Active)
            {
                float u = Mathf.Clamp01(stateTime / def.vaultTime);
                climb.Progress = u;
                climb.RootPose(u, out var rootPos, out var rootRot);
                transform.SetPositionAndRotation(rootPos, rootRot);
                if (u >= 1f) FinishVault(vaultTo);
                return;
            }

            float t = Mathf.Clamp01(stateTime / def.vaultTime);
            Vector3 pos = t < 0.5f
                ? Vector3.Lerp(vaultFrom, vaultMid, Smooth(t * 2f))
                : Vector3.Lerp(vaultMid, vaultTo, Smooth((t - 0.5f) * 2f));
            pos.y += Mathf.Sin(t * Mathf.PI) * 0.25f;
            transform.SetPositionAndRotation(pos, Quaternion.Slerp(transform.rotation, vaultRot, 0.3f));
            if (t >= 1f) FinishVault(vaultTo);
        }

        /// <summary>Animated bodies climb with ZombieWindowClimb; placeholders just glide through.</summary>
        private bool ClimbAnimated => climb != null && animator != null && animator.isActiveAndEnabled;

        private void FinishVault(Vector3 at)
        {
            vaultStarted = false;
            if (climb != null) climb.End();
            barricade = null;
            agent.enabled = true;
            if (NavMesh.SamplePosition(at, out var hit, 2f, NavMesh.AllAreas)) agent.Warp(hit.position);
            SetState(State.Chasing);
            Play(LocomotionHash, 0.15f);
            Think();
        }

        private void UpdateAttacking(float dt)
        {
            if (Target != null && !attackLanded) FaceTowards(Target.transform.position, dt);

            if (!attackLanded && stateTime >= def.attackWindup)
            {
                attackLanded = true;
                if (Target != null && Target.IsAliveAndStanding)
                {
                    Vector3 d = Target.transform.position - transform.position;
                    float flat = new Vector2(d.x, d.z).magnitude;
                    float angle = Vector3.Angle(transform.forward, Flat(d));
                    // Reach is a little longer than the trigger range: you have to actually back off.
                    if (flat <= def.attackRange + 0.45f && Mathf.Abs(d.y) < 1.5f && angle < 75f)
                    {
                        Target.Health.TakeDamage(new DamageInfo(def.damage, Target.transform.position + Vector3.up * 1.2f,
                                                                Flat(d).normalized, gameObject, def.zombieId));
                        AttacksLanded++;
                    }
                }
            }

            if (stateTime >= def.attackDuration)
            {
                SetState(State.Chasing);
                Play(LocomotionHash, 0.2f);
                Think();
            }
        }

        // ================================================================== damage

        private void OnDamaged(DamageInfo info, float left)
        {
            if (IsDead) return;
            bool fire = info.WeaponId == ZombieWaves.Weapons.ThrowablesConfig.FireWeaponId;
            if (left > 0f && !fire) Award(info.Source, PlayerPoints.HitPoints, "hit", false); // burning pays on the kill only

            if (left > 0f && !fire && !IsStunned && info.Amount >= def.staggerDamage && Time.time >= nextStaggerAllowed && state != State.Vaulting)
            {
                nextStaggerAllowed = Time.time + def.staggerCooldown;
                if (state == State.Tearing && !tearLanded) tearLanded = true; // the swing is cancelled
                stunned = false;
                staggerDuration = def.staggerTime;
                SetState(State.Staggered);
                Play(HitHash, 0.05f);
            }
        }

        /// <summary>
        /// Flashbang: the zombie flinches and stands there dazed for this long (no attacking). Zombies climbing
        /// in through a window, still rising out of the ground, or dead aren't affected. True if it took.
        /// </summary>
        public bool Stun(float seconds)
        {
            if (IsDead || state == State.Spawning || state == State.Vaulting || seconds <= 0f) return false;
            if (puppet) { StunForward?.Invoke(this, seconds); return true; } // the host decides
            if (IsStunned && StunTimeLeft >= seconds) return true;
            if (state == State.Tearing && !tearLanded) tearLanded = true; // the swing at the boards is cancelled
            stunned = true;
            stunIdle = false;
            staggerDuration = seconds;
            SetState(State.Staggered);
            Play(HitHash, 0.05f);
            return true;
        }

        private void OnDied(DamageInfo info)
        {
            if (state == State.Dead || state == State.Inactive) return;
            bool knife = info.WeaponId == DamageInfo.KnifeWeaponId;
            Award(info.Source, knife ? PlayerPoints.KnifeKillPoints : PlayerPoints.KillPoints, knife ? "knife kill" : "kill", true);

            if (state == State.Vaulting && vaultStarted && barricade != null && !(climb != null && climb.Active))
            {
                // A placeholder died half-way through the window: drop on the inside.
                // (Animated zombies go limp right where they are, in the window.)
                transform.position = barricade.PlayerRepairPoint.position;
            }
            vaultStarted = false;
            if (climb != null) climb.End();
            if (agent.enabled && agent.isOnNavMesh) { agent.isStopped = true; agent.velocity = Vector3.zero; }
            agent.enabled = false;
            foreach (var c in colliders) if (c != null) c.enabled = false; // bodies don't block players or bullets
            SetState(State.Dead);
            despawnAt = Time.time + despawnDelay;
            if (ragdoll != null && ragdoll.Activate(info, gore != null ? gore.FrameDamage : info.Amount))
            {
                if (gore != null) gore.OnKilled(info);
            }
            else Play(DeathHash, 0.05f);
            Killed?.Invoke(this, info);
            if (spawner != null) spawner.NotifyKilled(this, info);
        }

        private static void Award(GameObject source, int amount, string reason, bool kill)
        {
            if (source == null) return;
            var points = source.GetComponentInParent<PlayerPoints>();
            if (points == null) return;
            points.Add(amount, reason);
            if (kill) points.AddKill();
        }

        /// <summary>Back to the pool (or destroyed if this zombie wasn't spawned by a spawner).</summary>
        public void Despawn()
        {
            state = State.Inactive;
            if (climb != null) climb.End();
            if (agent.enabled) agent.enabled = false;
            // Whole again and in the rest pose before going back to the pool: the ragdoll joints are
            // rebuilt from this pose when the zombie is re-used.
            if (gore != null) gore.Clear();
            if (ragdoll != null) ragdoll.ResetToRest();
            if (spawner != null) spawner.Return(this);
            else Destroy(gameObject);
        }

        // ================================================================== helpers

        private void FaceTowards(Vector3 worldPoint, float dt)
        {
            Vector3 d = Flat(worldPoint - transform.position);
            if (d.sqrMagnitude < 0.0001f) return;
            transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(d), def.turnSpeed * dt);
        }

        private static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }
        private static float Smooth(float t) => t * t * (3f - 2f * t);

        /// <summary>Used by the zombie builder to wire up clip timings.</summary>
        public void ConfigureAnimation(Animator anim, float attackImpact, float attackLength, float walkSpeed, float runSpeed, float hitLength, Transform placeholder)
        {
            animator = anim;
            attackClipImpact = attackImpact;
            attackClipLength = attackLength;
            walkClipSpeed = walkSpeed;
            runClipSpeed = runSpeed;
            hitClipLength = hitLength;
            placeholderBody = placeholder;
        }
    }
}
