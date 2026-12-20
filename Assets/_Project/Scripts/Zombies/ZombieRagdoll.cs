using System;
using System.Collections.Generic;
using UnityEngine;
using ZombieWaves.Combat;

namespace ZombieWaves.Zombies
{
    /// <summary>One physics body of the ragdoll (built by the gore builder from the zombie's hitboxes).</summary>
    [Serializable]
    public class RagdollBone
    {
        public string name;
        public Transform bone;
        public Rigidbody body;
        [Tooltip("Index of the body this one hangs from (-1 = the hips).")]
        public int parent = -1;
        public float mass = 1f;
        [Tooltip("Joint set-up in the bone's local space, measured from the rest pose.")]
        public Vector3 axis = Vector3.right, swingAxis = Vector3.forward;
        public float lowTwist, highTwist, swing1, swing2;

        [NonSerialized] public CharacterJoint joint;
        [NonSerialized] public Vector3 prevPos, lastPos;
        [NonSerialized] public bool cut;
        /// <summary>Torn off at this joint: the limb below is loose but still a ragdoll.</summary>
        [NonSerialized] public bool detached;
        /// <summary>The body's own spin braking (gore raises it on torn-off limbs; put back on re-use).</summary>
        [NonSerialized] public float baseAngularDamping;
    }

    /// <summary>
    /// Turns a dead zombie into a physics ragdoll.
    ///
    /// While the zombie is alive the bone bodies are kinematic and follow the animation (the bone
    /// colliders are still the hitboxes). On death the animator stops and gravity takes over:
    ///   - each limb has its own weight (about 70 kg in total, more for the Brute),
    ///   - joints only bend the way a body does (knees and elbows one way, limited neck, spine, hips, shoulders),
    ///   - the body keeps the speed it had (a running zombie tumbles forward),
    ///   - the killing hit pushes the limb it struck, harder for bigger hits (shotgun, upgraded guns).
    /// Bodies are on the "Ragdoll" layer: they rest on the floor and on each other, but players and
    /// living zombies walk through them and bullets pass through them.
    ///
    /// The joint limits are measured from the rest pose, so the bones are put back in the rest pose
    /// before the zombie goes back to the pool (joints are rebuilt from that pose when it is re-used).
    /// </summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public class ZombieRagdoll : MonoBehaviour
    {
        public const string LayerName = "Ragdoll";

        [SerializeField] private Animator animator;
        [SerializeField] private RagdollBone[] bones = Array.Empty<RagdollBone>();
        [Tooltip("Hand and foot colliders that only exist on the ragdoll (they aren't hitboxes).")]
        [SerializeField] private Collider[] ragdollOnlyColliders = Array.Empty<Collider>();

        [Header("Feel")]
        [Tooltip("Push given to the struck limb per point of damage (N·s).")]
        [SerializeField] private float impulsePerDamage = 0.22f;
        [SerializeField] private float minImpulse = 6f;
        [SerializeField] private float maxImpulse = 55f;
        [Tooltip("Share of the push that also moves the whole body.")]
        [SerializeField] private float bodyPushShare = 0.25f;
        [SerializeField] private float maxInheritedSpeed = 7f;

        private Transform[] all;
        private Vector3[] restPos;
        private Quaternion[] restRot;
        private Vector3[] restScale;
        private Collider[] bodyColliders;
        private int[] bodyColliderLayers;
        private readonly HashSet<Collider> extraSet = new HashSet<Collider>();
        private float lastDt = 1f / 60f;
        private float massScale = 1f;
        private int ragdollLayer = -1;

        public IReadOnlyList<RagdollBone> Bones => bones;
        public bool Active { get; private set; }
        public bool Sinking { get; private set; }
        public float TotalMass { get { float m = 0f; foreach (var b in bones) if (b.body != null) m += b.body.mass; return m; } }

        /// <summary>True for the ragdoll-only colliders (they must stay off while the zombie is alive).</summary>
        /// <summary>All the ragdoll's body colliders (hitboxes plus the hand and foot ones).</summary>
        private readonly List<(Collider, Collider)> ignoredPairs = new List<(Collider, Collider)>();

        public IReadOnlyList<Collider> BodyColliders => bodyColliders ?? Array.Empty<Collider>();

        public bool IsRagdollOnly(Collider c) => c != null && Array.IndexOf(ragdollOnlyColliders, c) >= 0; // safe before Awake

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void SetupLayerCollisions()
        {
            int rag = LayerMask.NameToLayer(LayerName);
            if (rag < 0) return;
            foreach (var other in new[] { "Player", "Viewmodel", "Enemy", "Interactable", "Ignore Raycast", "UI" })
            {
                int l = LayerMask.NameToLayer(other);
                if (l >= 0) Physics.IgnoreLayerCollision(rag, l, true);
            }
            Physics.IgnoreLayerCollision(rag, rag, false);
        }

        private void Awake()
        {
            if (animator == null) animator = GetComponentInChildren<Animator>();
            ragdollLayer = LayerMask.NameToLayer(LayerName);
            foreach (var c in ragdollOnlyColliders) if (c != null) { extraSet.Add(c); c.enabled = false; }

            // Rest pose of every bone, to put the skeleton back before the zombie is re-used.
            all = (animator != null ? animator.transform : transform).GetComponentsInChildren<Transform>(true);
            restPos = new Vector3[all.Length];
            restRot = new Quaternion[all.Length];
            restScale = new Vector3[all.Length];
            for (int i = 0; i < all.Length; i++)
            {
                restPos[i] = all[i].localPosition;
                restRot[i] = all[i].localRotation;
                restScale[i] = all[i].localScale;
            }

            var bodies = new HashSet<Rigidbody>();
            foreach (var b in bones)
            {
                if (b.body == null) continue;
                bodies.Add(b.body);
                b.baseAngularDamping = b.body.angularDamping;
                b.body.isKinematic = true;
                b.body.interpolation = RigidbodyInterpolation.None;
            }
            var cols = new List<Collider>();
            foreach (var c in GetComponentsInChildren<Collider>(true))
                if (c.attachedRigidbody != null && bodies.Contains(c.attachedRigidbody)) cols.Add(c);
            // Disabled colliders report no attached body: add the ragdoll-only ones explicitly.
            foreach (var c in ragdollOnlyColliders) if (c != null && !cols.Contains(c)) cols.Add(c);
            bodyColliders = cols.ToArray();
            bodyColliderLayers = new int[bodyColliders.Length];
            for (int i = 0; i < bodyColliders.Length; i++) bodyColliderLayers[i] = bodyColliders[i].gameObject.layer;

            for (int i = 0; i < bones.Length; i++) EnsureJoint(i);
        }

        private void LateUpdate()
        {
            if (Active) return;
            // Remember where each bone was over the last two frames, so a dying body keeps its speed.
            lastDt = Mathf.Max(0.0001f, Time.deltaTime);
            foreach (var b in bones)
            {
                if (b.bone == null) continue;
                b.prevPos = b.lastPos;
                b.lastPos = b.bone.position;
            }
        }

        private void EnsureJoint(int i)
        {
            var b = bones[i];
            if (b.parent < 0 || b.body == null || b.joint != null) return;
            var parentBody = bones[b.parent].body;
            if (parentBody == null) return;
            var j = b.body.gameObject.AddComponent<CharacterJoint>();
            j.connectedBody = parentBody;
            j.anchor = Vector3.zero;
            j.autoConfigureConnectedAnchor = true;
            j.axis = b.axis;
            j.swingAxis = b.swingAxis;
            j.lowTwistLimit = new SoftJointLimit { limit = b.lowTwist };
            j.highTwistLimit = new SoftJointLimit { limit = b.highTwist };
            j.swing1Limit = new SoftJointLimit { limit = b.swing1 };
            j.swing2Limit = new SoftJointLimit { limit = b.swing2 };
            j.enableProjection = true;
            j.projectionDistance = 0.02f;
            j.projectionAngle = 5f;
            j.enablePreprocessing = false;
            j.enableCollision = false;
            b.joint = j;
        }

        private void RebuildJoints()
        {
            Physics.SyncTransforms();
            foreach (var b in bones)
                if (b.joint != null) { DestroyImmediate(b.joint); b.joint = null; }
            for (int i = 0; i < bones.Length; i++) EnsureJoint(i);
        }

        /// <summary>
        /// Joint limits are measured from the pose a joint is made in (and Unity measures again whenever a
        /// pooled zombie is switched back on). So at the moment of death every joint is rebuilt from the exact
        /// rest pose, and the body is put straight back into the pose it died in: every corpse gets the same,
        /// correct knee and elbow limits however often it has been re-used.
        /// </summary>
        private void RebuildJointsFromRest()
        {
            if (all == null) return;
            if (posePos == null || posePos.Length != all.Length)
            {
                posePos = new Vector3[all.Length]; poseRot = new Quaternion[all.Length]; poseScale = new Vector3[all.Length];
            }
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] == null) continue;
                posePos[i] = all[i].localPosition; poseRot[i] = all[i].localRotation; poseScale[i] = all[i].localScale;
                all[i].localPosition = restPos[i]; all[i].localRotation = restRot[i]; all[i].localScale = restScale[i];
            }
            RebuildJoints();
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] == null) continue;
                all[i].localPosition = posePos[i]; all[i].localRotation = poseRot[i]; all[i].localScale = poseScale[i];
            }
            Physics.SyncTransforms();
        }

        private Vector3[] posePos, poseScale;
        private Quaternion[] poseRot;

        /// <summary>Weight scales with the zombie's size (the Brute is 1.25x tall).</summary>
        public void SetSize(float scale)
        {
            massScale = Mathf.Pow(Mathf.Max(0.1f, scale), 3f);
            foreach (var b in bones) if (b.body != null) b.body.mass = b.mass * massScale;
        }

        /// <summary>Called when the zombie dies. Returns false if there is no ragdoll to switch to.</summary>
        public bool Activate(DamageInfo killingBlow, float frameDamage)
        {
            if (Active || bones.Length == 0) return Active;
            Active = true;
            Sinking = false;
            if (animator != null) animator.enabled = false;
            RebuildJointsFromRest();

            for (int i = 0; i < bodyColliders.Length; i++)
            {
                var c = bodyColliders[i];
                if (c == null) continue;
                if (ragdollLayer >= 0) c.gameObject.layer = ragdollLayer;
                c.enabled = true;
            }

            foreach (var b in bones)
            {
                if (b.body == null) continue;
                var rb = b.body;
                rb.mass = b.mass * massScale;
                rb.isKinematic = false;
                rb.useGravity = true;
                rb.linearDamping = 0.05f;
                rb.angularDamping = 0.6f;
                rb.solverIterations = 15;
                rb.solverVelocityIterations = 5;
                rb.maxDepenetrationVelocity = 3f;
                rb.interpolation = RigidbodyInterpolation.Interpolate;
                rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
                Vector3 v = (b.lastPos - b.prevPos) / lastDt;
                if (b.prevPos == Vector3.zero || float.IsNaN(v.x)) v = Vector3.zero;
                rb.linearVelocity = Vector3.ClampMagnitude(v, maxInheritedSpeed);
                rb.angularVelocity = Vector3.zero;
                rb.WakeUp();
            }

            // The killing hit pushes the limb it struck (and a little of the whole body).
            Vector3 dir = killingBlow.Direction;
            if (dir.sqrMagnitude > 0.0001f)
            {
                dir.Normalize();
                float impulse = Mathf.Clamp(Mathf.Max(frameDamage, killingBlow.Amount) * impulsePerDamage, minImpulse, maxImpulse);
                var struck = BodyFor(killingBlow.HitPart != null ? killingBlow.HitPart.transform : null) ?? bones[0].body;
                if (struck != null)
                {
                    // Applied straight to the velocities (not queued for the next physics step), so the gore
                    // can see and limit the final speed of a limb it tears off in this same frame.
                    ApplyImpulseNow(struck, dir * impulse * (1f - bodyPushShare), killingBlow.Point);
                    float total = Mathf.Max(1f, TotalMass);
                    foreach (var b in bones)
                        if (b.body != null) b.body.linearVelocity += dir * impulse * bodyPushShare / total;
                }
            }
            return true;
        }

        /// <summary>An impulse at a point, applied to the body's velocities right away.</summary>
        private static void ApplyImpulseNow(Rigidbody rb, Vector3 impulse, Vector3 point)
        {
            rb.linearVelocity += impulse / Mathf.Max(0.01f, rb.mass);
            Vector3 torque = Vector3.Cross(point - rb.worldCenterOfMass, impulse);
            Quaternion q = rb.rotation * rb.inertiaTensorRotation;
            Vector3 local = Quaternion.Inverse(q) * torque;
            Vector3 inertia = rb.inertiaTensor;
            local = new Vector3(inertia.x > 1e-6f ? local.x / inertia.x : 0f, inertia.y > 1e-6f ? local.y / inertia.y : 0f, inertia.z > 1e-6f ? local.z / inertia.z : 0f);
            rb.angularVelocity += q * local;
        }

        /// <summary>The ragdoll body that a bone (or anything under it) moves with.</summary>
        public Rigidbody BodyFor(Transform t)
        {
            for (var x = t; x != null && x != transform; x = x.parent)
                foreach (var b in bones)
                    if (b.bone == x) return b.body;
            return null;
        }

        public int IndexOf(Transform bone)
        {
            for (int i = 0; i < bones.Length; i++) if (bones[i].bone == bone) return i;
            return -1;
        }

        /// <summary>
        /// A limb was torn off at this bone: it stops taking part in the physics (it is shrunk to nothing
        /// by the gore and its piece flies off on its own). Bodies further down the limb go with it.
        /// </summary>
        public void CutAt(Transform bone)
        {
            if (bone == null) return;
            for (int i = 0; i < bones.Length; i++)
            {
                var b = bones[i];
                if (b.bone == null || b.cut || !(b.bone == bone || b.bone.IsChildOf(bone))) continue;
                b.cut = true;
                if (b.joint != null) { Destroy(b.joint); b.joint = null; }
                if (b.body != null)
                {
                    if (!b.body.isKinematic) { b.body.linearVelocity = Vector3.zero; b.body.angularVelocity = Vector3.zero; }
                    b.body.isKinematic = true; // now just follows its parent bone in the hierarchy
                    b.body.interpolation = RigidbodyInterpolation.None;
                }
            }
            foreach (var c in bodyColliders)
                if (c != null && (c.transform == bone || c.transform.IsChildOf(bone))) c.enabled = false;
        }

        /// <summary>True if the limb at this bone can still be torn off at its joint (it has its own body).</summary>
        public bool CanDetach(Transform bone)
        {
            int i = IndexOf(bone);
            if (i < 0) return false;
            var b = bones[i];
            return Active && !Sinking && b.body != null && b.parent >= 0 && !b.detached && !b.cut;
        }

        /// <summary>
        /// Tears the limb off at this bone's joint. It stays a ragdoll (an arm still bends at the elbow,
        /// legs still fold at the knees) and flies off on its own. Returns the limb's top body.
        /// </summary>
        public Rigidbody Detach(Transform bone)
        {
            if (!CanDetach(bone)) return null;
            var b = bones[IndexOf(bone)];
            b.detached = true;
            if (b.joint != null) { Destroy(b.joint); b.joint = null; }
            // The joint kept these two from colliding; they start overlapping, so keep it that way.
            var parentBody = bones[b.parent].body;
            foreach (var c in bodyColliders)
            {
                if (c == null || !c.enabled || !(c.transform == bone || c.transform.IsChildOf(bone))) continue;
                foreach (var p in bodyColliders)
                {
                    if (p == null || !p.enabled || p.attachedRigidbody != parentBody) continue;
                    Physics.IgnoreCollision(c, p, true);
                    ignoredPairs.Add((c, p));
                }
            }
            return b.body;
        }

        /// <summary>The loose bodies of the limb at this bone (the bone's own body and those below it).</summary>
        public void BodiesUnder(Transform bone, List<Rigidbody> result)
        {
            result.Clear();
            foreach (var b in bones)
                if (b.body != null && b.bone != null && !b.cut && (b.bone == bone || b.bone.IsChildOf(bone))) result.Add(b.body);
        }

        /// <summary>Last second before the body is removed: physics off, it sinks into the floor.</summary>
        public void BeginSink()
        {
            if (Sinking) return;
            Sinking = true;
            foreach (var b in bones)
            {
                if (b.body == null) continue;
                if (!b.body.isKinematic) { b.body.linearVelocity = Vector3.zero; b.body.angularVelocity = Vector3.zero; }
                b.body.interpolation = RigidbodyInterpolation.None;
                b.body.isKinematic = true;
            }
            foreach (var c in bodyColliders) if (c != null) c.enabled = false;
        }

        /// <summary>
        /// Back to a living, animated zombie: bodies kinematic, colliders back on the Enemy layer,
        /// the skeleton in its rest pose and any cut joints rebuilt.
        /// </summary>
        public void ResetToRest()
        {
            foreach (var b in bones)
            {
                if (b.body == null) continue;
                if (!b.body.isKinematic) { b.body.linearVelocity = Vector3.zero; b.body.angularVelocity = Vector3.zero; }
                b.body.interpolation = RigidbodyInterpolation.None;
                b.body.isKinematic = true;
                b.body.angularDamping = b.baseAngularDamping;
                b.cut = false;
                b.detached = false;
                b.prevPos = b.lastPos = Vector3.zero;
            }
            foreach (var (a, c2) in ignoredPairs) if (a != null && c2 != null) Physics.IgnoreCollision(a, c2, false);
            ignoredPairs.Clear();
            for (int i = 0; i < bodyColliders.Length; i++)
            {
                var c = bodyColliders[i];
                if (c == null) continue;
                c.gameObject.layer = bodyColliderLayers[i];
                c.enabled = !extraSet.Contains(c);
            }
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] == null) continue;
                all[i].localPosition = restPos[i];
                all[i].localRotation = restRot[i];
                all[i].localScale = restScale[i];
            }
            RebuildJoints();
            if (animator != null) animator.enabled = true;
            Active = false;
            Sinking = false;
        }

        /// <summary>Used by the gore builder.</summary>
        public void Configure(Animator anim, RagdollBone[] boneSetup, Collider[] extras)
        {
            animator = anim;
            bones = boneSetup;
            ragdollOnlyColliders = extras;
        }
    }
}
