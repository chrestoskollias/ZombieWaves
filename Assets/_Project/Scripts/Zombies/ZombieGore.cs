using System;
using System.Collections.Generic;
using UnityEngine;
using ZombieWaves.Combat;

namespace ZombieWaves.Zombies
{
    /// <summary>Which piece of the split body-part model a renderer belongs to.</summary>
    public enum GoreRegion { Head, Torso, UpperArmL, ForeArmL, HandL, UpperArmR, ForeArmR, HandR, ThighL, LowerLegL, FootL, ThighR, LowerLegR, FootR }

    /// <summary>Ways a zombie can come apart when it dies.</summary>
    public enum GoreCut { None, Head, HandL, HandR, ForeArmL, ForeArmR, ArmL, ArmR, FootL, FootR, LowerLegL, LowerLegR, LegL, LegR, Half }

    [Serializable]
    public class GorePart
    {
        public SkinnedMeshRenderer renderer;
        public GoreRegion region;
    }

    /// <summary>
    /// Dismemberment when a zombie is killed.
    ///
    /// Each zombie carries a second, hidden copy of its body made of the zombie pack's split body parts
    /// (head, upper arms, forearms, hands, thighs, lower legs, feet, torso), which have bloody wound ends.
    /// When a killing hit is strong enough, the body swaps to the split parts, the struck limb is torn off
    /// at the nearest joint and flies away as a loose piece, and blood sprays from the stump.
    ///
    /// What comes off depends on where the zombie was hit and how hard (all damage taken in the killing
    /// frame counts, so a close shotgun blast adds up all its pellets):
    ///   - head: decapitation,
    ///   - upper arm: whole arm; forearm: forearm, or just the hand near the wrist,
    ///   - thigh: whole leg; shin: lower leg, or just the foot near the ankle,
    ///   - body: cut in half (the legs come off) for very big hits,
    ///   - huge overkill (point-blank shotgun) can tear off a second limb too.
    /// The knife can take off heads, arms and legs; the Arc Caster's lightning never cuts.
    /// Gore is only a visual: it changes nothing about points or rounds.
    /// </summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public class ZombieGore : MonoBehaviour
    {
        /// <summary>Master switch (a future settings menu can turn gore off).</summary>
        public static bool GoreEnabled = true;

        /// <summary>Raised for every limb torn off (zombie, cut).</summary>
        public static event Action<ZombieGore, GoreCut> Severed;

        [SerializeField] private ZombieRagdoll ragdoll;
        [Tooltip("The normal single-piece body.")]
        [SerializeField] private Renderer[] wholeBody = Array.Empty<Renderer>();
        [Tooltip("The split body-part copy, hidden until the zombie comes apart.")]
        [SerializeField] private GorePart[] parts = Array.Empty<GorePart>();

        [Header("Bones (filled in by the gore builder)")]
        [SerializeField] private Transform head;
        [SerializeField] private Transform upperArmL, lowerArmL, handL, upperArmR, lowerArmR, handR;
        [SerializeField] private Transform thighL, calfL, footL, thighR, calfR, footR;

        [Header("Look")]
        [SerializeField] private Material bloodParticle;
        [SerializeField] private Material bloodSplat;
        [SerializeField] private PhysicsMaterial gibPhysics;

        private Health health;
        private float frameDamage;
        private int frameDamageFrame = -1;
        private bool split;
        private readonly List<GoreCut> cuts = new List<GoreCut>();
        private readonly List<Rigidbody> gibs = new List<Rigidbody>();   // solid pieces (hands, feet)
        private readonly List<Rigidbody> pieces = new List<Rigidbody>(); // every torn-off piece (its top body)
        private readonly List<GameObject> spawned = new List<GameObject>();
        private readonly List<Mesh> bakedMeshes = new List<Mesh>();
        private int ragdollLayer = -1;
        // Skin pieces whose bone list was changed at a cut (restored when the zombie is re-used).
        private readonly Dictionary<SkinnedMeshRenderer, Transform[]> originalBones = new Dictionary<SkinnedMeshRenderer, Transform[]>();
        private readonly List<SkinnedMeshRenderer> boundsChanged = new List<SkinnedMeshRenderer>();

        public IReadOnlyList<GoreCut> Cuts => cuts;
        public IReadOnlyList<Rigidbody> Gibs => gibs;
        public IReadOnlyList<Rigidbody> Pieces => pieces;
        public IReadOnlyList<GorePart> Parts => parts;
        public bool IsSplit => split;
        public int PartCount => parts.Length;
        /// <summary>All damage taken in the current frame (the killing frame, when read on death).</summary>
        public float FrameDamage => frameDamageFrame == Time.frameCount ? frameDamage : 0f;

        public const string KnifeId = DamageInfo.KnifeWeaponId;
        public const string NoGoreWeaponId = "arc_caster";

        private void Awake()
        {
            health = GetComponent<Health>();
            if (ragdoll == null) ragdoll = GetComponent<ZombieRagdoll>();
            ragdollLayer = LayerMask.NameToLayer(ZombieRagdoll.LayerName);
            foreach (var p in parts) if (p.renderer != null) p.renderer.enabled = false;
        }

        private void OnEnable() { if (health != null) health.Damaged += OnDamaged; }
        private void OnDisable() { if (health != null) health.Damaged -= OnDamaged; }

        private void OnDamaged(DamageInfo info, float left)
        {
            if (frameDamageFrame != Time.frameCount) { frameDamageFrame = Time.frameCount; frameDamage = 0f; }
            frameDamage += info.Amount;
        }

        // ================================================================== deciding

        /// <summary>The cuts the killing hit made (online: the host sends these to the other player).</summary>
        public readonly List<GoreCut> LastCuts = new List<GoreCut>();

        /// <summary>Called by the zombie after its ragdoll has switched on.</summary>
        public void OnKilled(DamageInfo info)
        {
            LastCuts.Clear();
            if (!GoreEnabled || parts.Length == 0) return;
            foreach (var c in Decide(info, FrameDamage, UnityEngine.Random.value, UnityEngine.Random.value, UnityEngine.Random.value))
            {
                Apply(c, info);
                LastCuts.Add(c);
            }
        }

        /// <summary>
        /// The cuts a killing hit causes. Rolls are random numbers 0..1 (passed in so tests can choose them).
        /// </summary>
        public List<GoreCut> Decide(DamageInfo info, float damageThisFrame, float roll, float extraRoll, float extraPick)
        {
            var result = new List<GoreCut>();
            if (info.HitPart == null || info.WeaponId == NoGoreWeaponId) return result;
            float f = Mathf.Max(damageThisFrame, info.Amount);
            bool knife = info.WeaponId == KnifeId;
            Transform hit = info.HitPart.transform;

            GoreCut cut = CutForHit(hit, info.Point);
            float chance;
            if (cut == GoreCut.Head) chance = knife ? 0.4f : Mathf.Clamp01((f - 30f) / 90f);
            else if (cut == GoreCut.Half) chance = knife ? 0f : Mathf.Clamp01((f - 110f) / 80f);
            else chance = knife ? 0.5f : Mathf.Clamp01((f - 15f) / 60f);
            if (roll < chance) result.Add(cut);

            // Point-blank overkill: something else comes off too.
            if (!knife && f >= 180f && extraRoll < 0.5f)
            {
                GoreCut[] extras = { GoreCut.ArmL, GoreCut.ArmR, GoreCut.ForeArmL, GoreCut.ForeArmR, GoreCut.Head, GoreCut.LowerLegL, GoreCut.LowerLegR };
                var extra = extras[Mathf.Clamp((int)(extraPick * extras.Length), 0, extras.Length - 1)];
                if (!result.Contains(extra)) result.Add(extra);
            }
            return result;
        }

        /// <summary>Which cut fits a hit on this bone at this point.</summary>
        public GoreCut CutForHit(Transform bone, Vector3 point)
        {
            if (bone == null) return GoreCut.None;
            if (bone == head) return GoreCut.Head;
            if (bone == upperArmL) return GoreCut.ArmL;
            if (bone == upperArmR) return GoreCut.ArmR;
            if (bone == lowerArmL) return Along(lowerArmL, handL, point) > 0.7f ? GoreCut.HandL : GoreCut.ForeArmL;
            if (bone == lowerArmR) return Along(lowerArmR, handR, point) > 0.7f ? GoreCut.HandR : GoreCut.ForeArmR;
            if (bone == thighL) return GoreCut.LegL;
            if (bone == thighR) return GoreCut.LegR;
            if (bone == calfL) return Along(calfL, footL, point) > 0.8f ? GoreCut.FootL : GoreCut.LowerLegL;
            if (bone == calfR) return Along(calfR, footR, point) > 0.8f ? GoreCut.FootR : GoreCut.LowerLegR;
            return GoreCut.Half; // chest / hips
        }

        private static float Along(Transform a, Transform b, Vector3 p)
        {
            if (a == null || b == null) return 0f;
            Vector3 ab = b.position - a.position;
            float len2 = ab.sqrMagnitude;
            return len2 < 1e-6f ? 0f : Vector3.Dot(p - a.position, ab) / len2;
        }

        private void Spec(GoreCut cut, List<Transform> bones, List<GoreRegion> regions, out float gibMass)
        {
            bones.Clear(); regions.Clear();
            gibMass = 1f;
            switch (cut)
            {
                case GoreCut.Head: bones.Add(head); regions.Add(GoreRegion.Head); gibMass = 5f; break;
                case GoreCut.HandL: bones.Add(handL); regions.Add(GoreRegion.HandL); gibMass = 0.5f; break;
                case GoreCut.HandR: bones.Add(handR); regions.Add(GoreRegion.HandR); gibMass = 0.5f; break;
                case GoreCut.ForeArmL: bones.Add(lowerArmL); regions.AddRange(new[] { GoreRegion.ForeArmL, GoreRegion.HandL }); gibMass = 1.8f; break;
                case GoreCut.ForeArmR: bones.Add(lowerArmR); regions.AddRange(new[] { GoreRegion.ForeArmR, GoreRegion.HandR }); gibMass = 1.8f; break;
                case GoreCut.ArmL: bones.Add(upperArmL); regions.AddRange(new[] { GoreRegion.UpperArmL, GoreRegion.ForeArmL, GoreRegion.HandL }); gibMass = 4f; break;
                case GoreCut.ArmR: bones.Add(upperArmR); regions.AddRange(new[] { GoreRegion.UpperArmR, GoreRegion.ForeArmR, GoreRegion.HandR }); gibMass = 4f; break;
                case GoreCut.FootL: bones.Add(footL); regions.Add(GoreRegion.FootL); gibMass = 1f; break;
                case GoreCut.FootR: bones.Add(footR); regions.Add(GoreRegion.FootR); gibMass = 1f; break;
                case GoreCut.LowerLegL: bones.Add(calfL); regions.AddRange(new[] { GoreRegion.LowerLegL, GoreRegion.FootL }); gibMass = 5f; break;
                case GoreCut.LowerLegR: bones.Add(calfR); regions.AddRange(new[] { GoreRegion.LowerLegR, GoreRegion.FootR }); gibMass = 5f; break;
                case GoreCut.LegL: bones.Add(thighL); regions.AddRange(new[] { GoreRegion.ThighL, GoreRegion.LowerLegL, GoreRegion.FootL }); gibMass = 13f; break;
                case GoreCut.LegR: bones.Add(thighR); regions.AddRange(new[] { GoreRegion.ThighR, GoreRegion.LowerLegR, GoreRegion.FootR }); gibMass = 13f; break;
                case GoreCut.Half:
                    bones.Add(thighL); bones.Add(thighR);
                    regions.AddRange(new[] { GoreRegion.ThighL, GoreRegion.LowerLegL, GoreRegion.FootL, GoreRegion.ThighR, GoreRegion.LowerLegR, GoreRegion.FootR });
                    gibMass = 26f;
                    break;
            }
        }

        // ================================================================== cutting

        private static readonly List<Transform> TmpBones = new List<Transform>();
        private static readonly List<GoreRegion> TmpRegions = new List<GoreRegion>();
        private static readonly List<SkinnedMeshRenderer> TmpRenderers = new List<SkinnedMeshRenderer>();

        private static readonly List<Rigidbody> TmpBodies = new List<Rigidbody>();
        private const float MaxTornSpeed = 4f;
        private const float MinTornPush = 1.6f;

        /// <summary>
        /// Tears this piece off. A limb that has its own ragdoll body (head, arm, forearm, leg, lower leg,
        /// both legs for a cut in half) breaks off at the joint and keeps flopping as a ragdoll; a hand or a
        /// foot is cut into a solid piece. Returns false if it is already gone (or there is nothing to cut).
        /// </summary>
        public bool Apply(GoreCut cut, DamageInfo info)
        {
            if (cut == GoreCut.None || parts.Length == 0) return false;
            Spec(cut, TmpBones, TmpRegions, out float gibMass);
            if (TmpBones.Exists(b => b == null)) return false;
            bool tear = ragdoll != null && TmpBones.TrueForAll(b => ragdoll.CanDetach(b));

            if (!tear)
            {
                TmpRenderers.Clear();
                foreach (var p in parts)
                    if (p.renderer != null && (p.renderer.enabled || !split) && TmpRegions.Contains(p.region)) TmpRenderers.Add(p.renderer);
                if (TmpRenderers.Count == 0) return false;
                foreach (var b in TmpBones) if (b.lossyScale.x < 0.01f) return false; // already cut off
            }
            if (!split) SwitchToParts();
            // Before anything moves: each skin piece now follows only its own side of the cut.
            SplitSkin(TmpBones, TmpRegions);

            // Where it comes off, and how fast the body was moving there.
            Vector3 cutPoint = Vector3.zero;
            foreach (var b in TmpBones) cutPoint += b.position;
            cutPoint /= TmpBones.Count;
            Vector3 dir = info.Direction.sqrMagnitude > 0.0001f ? info.Direction.normalized : -transform.forward;
            float f = Mathf.Max(FrameDamage, info.Amount);
            float push = Mathf.Clamp(f * 0.025f, 1.2f, 5f);
            Rigidbody piece;

            if (tear)
            {
                // Break the joint(s). The whole limb gets the push; heavy limbs fly less far.
                float mass = 0f;
                foreach (var b in TmpBones) { ragdoll.BodiesUnder(b, TmpBodies); foreach (var rb in TmpBodies) mass += rb.mass; }
                float scale = Mathf.Clamp(Mathf.Sqrt(4f / Mathf.Max(0.5f, mass)), 0.4f, 1f);
                Vector3 kick = dir * push * scale + Vector3.up * UnityEngine.Random.Range(0.6f, 1.4f) * scale;
                // Even a heavy limb (a Brute's leg) must visibly come away from its stump, not drop in place.
                float along = Vector3.Dot(kick, dir);
                if (along < MinTornPush) kick += dir * (MinTornPush - along);
                // Cut in half: the blast throws the upper body (the ragdoll's own push); the legs mostly just drop.
                if (cut == GoreCut.Half) kick = dir * 0.4f + Vector3.up * 0.2f;
                Vector3 spin = UnityEngine.Random.insideUnitSphere * 4f;
                piece = null;
                foreach (var b in TmpBones)
                {
                    var top = ragdoll.Detach(b);
                    if (piece == null) piece = top;
                    ragdoll.BodiesUnder(b, TmpBodies);
                    foreach (var rb in TmpBodies)
                    {
                        // The killing hit already pushed the limb it struck; together they must not launch it.
                        rb.linearVelocity = Vector3.ClampMagnitude(rb.linearVelocity + kick, MaxTornSpeed);
                        // A head or limb is not a ball: it tumbles, then stops instead of rolling away.
                        rb.angularDamping = Mathf.Max(rb.angularDamping, b == head ? 6f : 3f);
                        rb.WakeUp();
                    }
                    if (top != null) top.angularVelocity += spin;
                }
                foreach (var b in TmpBones)
                {
                    // Blood pumps from the torn end of the limb, back towards where it was attached.
                    Vector3 back = b.parent != null ? b.parent.position - b.position : -dir;
                    spawned.Add(GoreFX.Spurt(bloodParticle, b, b.position, back, 1.1f, 30f));
                }
            }
            else
            {
                Vector3 baseVel = Vector3.zero;
                if (ragdoll != null)
                {
                    var body = ragdoll.BodyFor(TmpBones[0]);
                    if (body != null && !body.isKinematic) baseVel = body.linearVelocity;
                }
                piece = BakeGib(cut, TmpRenderers, cutPoint, TmpBones[0].rotation, gibMass);
                // The body loses the piece: it shrinks to nothing at the joint and stops taking part in physics.
                foreach (var r in TmpRenderers) r.enabled = false;
                foreach (var b in TmpBones)
                {
                    if (ragdoll != null) ragdoll.CutAt(b);
                    b.localScale = Vector3.one * 0.0001f;
                }
                // Fling the piece: the body's speed, plus the push of the hit, plus a little lift and spin.
                piece.linearVelocity = baseVel + dir * push + Vector3.up * UnityEngine.Random.Range(1.0f, 2.4f) + UnityEngine.Random.insideUnitSphere * 0.6f;
                piece.angularVelocity = UnityEngine.Random.insideUnitSphere * 7f;
                spawned.Add(GoreFX.Spurt(bloodParticle, piece.transform, cutPoint, -dir + Vector3.up * 0.3f, 1.1f, 30f));
            }
            if (piece != null) pieces.Add(piece);

            // Blood: a burst where it tore, a spray from the stump, a pool on the floor.
            GoreFX.Burst(bloodParticle, cutPoint, dir, cut == GoreCut.Half || cut == GoreCut.Head ? 70 : 40);
            foreach (var b in TmpBones)
            {
                Transform stumpParent = b.parent;
                Vector3 outward = stumpParent != null ? (b.position - stumpParent.position) : dir;
                if (cut == GoreCut.Half) outward = -transform.up;
                if (stumpParent != null) spawned.Add(GoreFX.Spurt(bloodParticle, stumpParent, b.position, outward, 1.8f, 55f));
            }
            GoreFX.Splat(bloodSplat, cutPoint, cut == GoreCut.Half ? 1.3f : 0.8f);

            cuts.Add(cut);
            Severed?.Invoke(this, cut);
            return true;
        }

        private static readonly Dictionary<(Transform, Transform), Transform> TmpPins = new Dictionary<(Transform, Transform), Transform>();

        /// <summary>
        /// The split parts are skinned with soft weights across the joints: the neck skin partly follows the
        /// head, the top of an arm partly follows the chest, the hips partly follow the thighs. Left like that,
        /// a torn-off piece would drag a long strip of skin behind it. At the cut, every bone a skin piece uses
        /// from the other side is swapped for a pin that sits exactly where that bone is now, fixed to this
        /// side; nothing visibly moves at the cut, and afterwards each piece stays whole on its own side.
        /// </summary>
        private void SplitSkin(List<Transform> cutBones, List<GoreRegion> pieceRegions)
        {
            TmpPins.Clear();
            foreach (var p in parts)
            {
                var smr = p.renderer;
                if (smr == null) continue;
                bool onPiece = pieceRegions.Contains(p.region);
                Transform home = null; // the cut bone a piece-side skin hangs from
                if (onPiece)
                {
                    var own = RegionBone(p.region);
                    foreach (var c in cutBones) if (own != null && own.IsChildOf(c)) { home = c; break; }
                    if (home == null) home = cutBones[0];
                }
                Transform[] bones = smr.bones;
                bool[] used = UsedBones(smr.sharedMesh, bones.Length);
                bool changed = false;
                for (int i = 0; i < bones.Length; i++)
                {
                    var t = bones[i];
                    if (t == null || !used[i]) continue; // a bone with no skin on it moves nothing
                    Transform under = null;
                    foreach (var c in cutBones) if (t.IsChildOf(c)) { under = c; break; }
                    Transform target;
                    if (onPiece) { if (under == home) continue; target = home; }
                    else { if (under == null || under.parent == null) continue; target = under.parent; }
                    if (!originalBones.ContainsKey(smr)) originalBones[smr] = smr.bones;
                    bones[i] = Pin(t, target);
                    changed = true;
                }
                if (changed) smr.bones = bones;
                // A piece that flies away must not be hidden by the body's on-screen box.
                if (onPiece && !smr.updateWhenOffscreen) { smr.updateWhenOffscreen = true; boundsChanged.Add(smr); }
            }
            TmpPins.Clear();
        }

        private static readonly Dictionary<Mesh, bool[]> UsedBoneCache = new Dictionary<Mesh, bool[]>();

        /// <summary>Which of a mesh's bones actually carry skin (worked out once per mesh).</summary>
        private static bool[] UsedBones(Mesh mesh, int count)
        {
            if (mesh != null && UsedBoneCache.TryGetValue(mesh, out var cached) && cached.Length == count) return cached;
            var used = new bool[count];
            if (mesh == null) { for (int i = 0; i < count; i++) used[i] = true; return used; }
            // Every weight of every vertex (not just the top four), in case skinning uses more.
            var all = mesh.GetAllBoneWeights();
            for (int i = 0; i < all.Length; i++)
                if (all[i].weight > 0f && all[i].boneIndex >= 0 && all[i].boneIndex < count) used[all[i].boneIndex] = true;
            UsedBoneCache[mesh] = used;
            return used;
        }

        private Transform Pin(Transform bone, Transform holder)
        {
            if (TmpPins.TryGetValue((bone, holder), out var pin)) return pin;
            var go = new GameObject("SkinPin_" + bone.name);
            pin = go.transform;
            pin.SetParent(holder, false);
            pin.SetPositionAndRotation(bone.position, bone.rotation);
            Vector3 hs = holder.lossyScale, bs = bone.lossyScale;
            pin.localScale = new Vector3(bs.x / Mathf.Max(1e-6f, hs.x), bs.y / Mathf.Max(1e-6f, hs.y), bs.z / Mathf.Max(1e-6f, hs.z));
            spawned.Add(go);
            TmpPins[(bone, holder)] = pin;
            return pin;
        }

        private Transform RegionBone(GoreRegion r)
        {
            switch (r)
            {
                case GoreRegion.Head: return head;
                case GoreRegion.UpperArmL: return upperArmL;
                case GoreRegion.ForeArmL: return lowerArmL;
                case GoreRegion.HandL: return handL;
                case GoreRegion.UpperArmR: return upperArmR;
                case GoreRegion.ForeArmR: return lowerArmR;
                case GoreRegion.HandR: return handR;
                case GoreRegion.ThighL: return thighL;
                case GoreRegion.LowerLegL: return calfL;
                case GoreRegion.FootL: return footL;
                case GoreRegion.ThighR: return thighR;
                case GoreRegion.LowerLegR: return calfR;
                case GoreRegion.FootR: return footR;
                default: return null;
            }
        }

        /// <summary>How many skin pins the cuts made (tests).</summary>
        public int SkinPinCount
        {
            get { int n = 0; foreach (var go in spawned) if (go != null && go.name.StartsWith("SkinPin_", StringComparison.Ordinal)) n++; return n; }
        }

        private void SwitchToParts()
        {
            split = true;
            foreach (var r in wholeBody) if (r != null) r.enabled = false;
            foreach (var p in parts) if (p.renderer != null) p.renderer.enabled = true;
        }

        private Rigidbody BakeGib(GoreCut cut, List<SkinnedMeshRenderer> renderers, Vector3 pivot, Quaternion rotation, float mass)
        {
            var go = new GameObject("Gib_" + cut);
            if (ragdollLayer >= 0) go.layer = ragdollLayer;
            go.transform.SetPositionAndRotation(pivot, rotation);
            spawned.Add(go);

            bool any = false;
            Bounds local = default;
            foreach (var smr in renderers)
            {
                var mesh = new Mesh { name = "Gib_" + smr.name };
                smr.BakeMesh(mesh, true);
                mesh.RecalculateBounds(); // the baked bounds come from the moving skeleton and can be far too big
                bakedMeshes.Add(mesh);
                var piece = new GameObject(smr.name);
                if (ragdollLayer >= 0) piece.layer = ragdollLayer;
                piece.transform.SetPositionAndRotation(smr.transform.position, smr.transform.rotation);
                piece.transform.SetParent(go.transform, true);
                piece.transform.localScale = Vector3.one; // the bake already includes the zombie's size
                piece.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = piece.AddComponent<MeshRenderer>();
                mr.sharedMaterials = smr.sharedMaterials;
                mr.shadowCastingMode = smr.shadowCastingMode;

                var mb = mesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    Vector3 p = go.transform.InverseTransformPoint(piece.transform.TransformPoint(corner));
                    if (!any) { local = new Bounds(p, Vector3.zero); any = true; }
                    else local.Encapsulate(p);
                }
            }

            var box = go.AddComponent<BoxCollider>();
            box.center = local.center;
            box.size = Vector3.Max(local.size * 0.9f, Vector3.one * 0.05f);
            if (gibPhysics != null) box.sharedMaterial = gibPhysics;

            var rb = go.AddComponent<Rigidbody>();
            rb.mass = mass * (transform.lossyScale.x * transform.lossyScale.x * transform.lossyScale.x);
            rb.linearDamping = 0.05f;
            rb.angularDamping = 0.4f;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            rb.maxDepenetrationVelocity = 3f;
            go.AddComponent<GibPiece>();
            // A torn piece starts inside its own stump: never let the two push each other apart.
            if (ragdoll != null)
                foreach (var c in ragdoll.BodyColliders) if (c != null) Physics.IgnoreCollision(box, c, true);
            foreach (var other in gibs) if (other != null) Physics.IgnoreCollision(box, other.GetComponent<Collider>(), true);
            gibs.Add(rb);
            return rb;
        }

        /// <summary>Last second before the corpse is removed: the loose pieces sink with it.</summary>
        public void Sink(float metres)
        {
            foreach (var g in gibs)
            {
                if (g == null) continue;
                if (!g.isKinematic) { g.linearVelocity = Vector3.zero; g.angularVelocity = Vector3.zero; g.interpolation = RigidbodyInterpolation.None; g.isKinematic = true; }
                var col = g.GetComponent<Collider>();
                if (col != null) col.enabled = false;
                g.transform.position += Vector3.down * metres;
            }
        }

        /// <summary>Back to one whole body (before the zombie is re-used): pieces and blood are removed.</summary>
        public void Clear()
        {
            foreach (var kv in originalBones) if (kv.Key != null) kv.Key.bones = kv.Value;
            originalBones.Clear();
            foreach (var r in boundsChanged) if (r != null) r.updateWhenOffscreen = false;
            boundsChanged.Clear();
            foreach (var go in spawned) if (go != null) Destroy(go);
            spawned.Clear();
            foreach (var m in bakedMeshes) if (m != null) Destroy(m);
            bakedMeshes.Clear();
            gibs.Clear();
            pieces.Clear();
            cuts.Clear();
            if (split)
            {
                foreach (var r in wholeBody) if (r != null) r.enabled = true;
                foreach (var p in parts) if (p.renderer != null) p.renderer.enabled = false;
                split = false;
            }
        }

        public bool RegionVisible(GoreRegion region)
        {
            foreach (var p in parts) if (p.renderer != null && p.region == region && p.renderer.enabled) return true;
            return false;
        }

        public bool WholeBodyVisible()
        {
            foreach (var r in wholeBody) if (r != null && r.enabled) return true;
            return false;
        }

        public Transform BoneFor(GoreCut cut)
        {
            Spec(cut, TmpBones, TmpRegions, out _);
            return TmpBones.Count > 0 ? TmpBones[0] : null;
        }

        /// <summary>Used by the gore builder.</summary>
        public void Configure(ZombieRagdoll rag, Renderer[] whole, GorePart[] splitParts, Transform[] b, Material particle, Material splat, PhysicsMaterial phys)
        {
            ragdoll = rag; wholeBody = whole; parts = splitParts;
            head = b[0]; upperArmL = b[1]; lowerArmL = b[2]; handL = b[3]; upperArmR = b[4]; lowerArmR = b[5]; handR = b[6];
            thighL = b[7]; calfL = b[8]; footL = b[9]; thighR = b[10]; calfR = b[11]; footR = b[12];
            bloodParticle = particle; bloodSplat = splat; gibPhysics = phys;
        }
    }

    /// <summary>A torn-off limb. Bullets and the knife pass through it, like a corpse.</summary>
    public class GibPiece : MonoBehaviour, IDamageable
    {
        public bool CanTakeDamage => false;
        public void TakeDamage(DamageInfo info) { }
    }

    /// <summary>Blood effects for the gore: bursts, stump sprays and pools on the floor.</summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public static class GoreFX
    {
        public const int MaxSplats = 40;
        private static Transform root;
        private static ParticleSystem burst;
        private static readonly Queue<GameObject> splats = new Queue<GameObject>();
        private static Mesh quad;
        private static MaterialPropertyBlock mpb;

        public static int SplatCount { get { Prune(); return splats.Count; } }
        public static Color BloodColor = new Color(0.42f, 0.02f, 0.02f, 1f);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            root = null; burst = null; splats.Clear(); quad = null; mpb = null;
        }

        private static Transform Root()
        {
            if (root == null) root = new GameObject("~GoreFX").transform;
            return root;
        }

        private static void Prune()
        {
            while (splats.Count > 0 && splats.Peek() == null) splats.Dequeue();
        }

        private static void SetupBlood(ParticleSystem ps, Material mat)
        {
            var main = ps.main;
            main.playOnAwake = false;
            main.startColor = new ParticleSystem.MinMaxGradient(BloodColor, new Color(0.25f, 0.0f, 0.0f, 1f));
            main.gravityModifier = 1f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 400;
            main.startSize = new ParticleSystem.MinMaxCurve(0.025f, 0.07f);
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.5f, 1.0f);
            var col = ps.collision;
            col.enabled = true;
            col.type = ParticleSystemCollisionType.World;
            col.mode = ParticleSystemCollisionMode.Collision3D;
            col.quality = ParticleSystemCollisionQuality.Low;
            col.collidesWith = 1; // Default: floors and walls
            col.dampen = 1f;
            col.bounce = 0f;
            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = mat;
            r.renderMode = ParticleSystemRenderMode.Billboard;
        }

        public static void Burst(Material mat, Vector3 at, Vector3 dir, int count)
        {
            if (mat == null) return;
            if (burst == null)
            {
                var go = new GameObject("GoreBurst");
                go.transform.SetParent(Root(), false);
                burst = go.AddComponent<ParticleSystem>();
                burst.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                SetupBlood(burst, mat);
                var main = burst.main;
                main.startSpeed = new ParticleSystem.MinMaxCurve(1.5f, 4.5f);
                var em = burst.emission; em.enabled = false;
                var sh = burst.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 35f; sh.radius = 0.05f;
            }
            burst.transform.SetPositionAndRotation(at, Quaternion.LookRotation(dir.sqrMagnitude > 0.0001f ? dir : Vector3.up));
            burst.Emit(count);
        }

        /// <summary>A short-lived spray from a stump, stuck to the bone (or piece) it comes out of.</summary>
        public static GameObject Spurt(Material mat, Transform parent, Vector3 at, Vector3 outward, float seconds, float rate)
        {
            var go = new GameObject("GoreSpurt");
            go.transform.SetParent(parent, true);
            go.transform.position = at;
            go.transform.rotation = Quaternion.LookRotation(outward.sqrMagnitude > 0.0001f ? outward.normalized : Vector3.up);
            if (mat == null) return go;
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            SetupBlood(ps, mat);
            var main = ps.main;
            main.duration = seconds;
            main.loop = false;
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.2f, 3.0f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.02f, 0.05f);
            var em = ps.emission;
            em.enabled = true;
            // Pumping: strong at first, dying away.
            var curve = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.15f, 0.55f), new Keyframe(0.3f, 0.9f), new Keyframe(0.5f, 0.4f), new Keyframe(0.7f, 0.6f), new Keyframe(1f, 0f));
            em.rateOverTime = new ParticleSystem.MinMaxCurve(rate, curve);
            var sh = ps.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 12f; sh.radius = 0.02f;
            ps.Play();
            return go;
        }

        /// <summary>A pool of blood on the floor under a point (the oldest ones are removed past 40).</summary>
        public static void Splat(Material mat, Vector3 above, float size)
        {
            if (mat == null) return;
            if (!Physics.Raycast(above + Vector3.up * 0.3f, Vector3.down, out var hit, 4f, 1, QueryTriggerInteraction.Ignore)) return;
            if (quad == null)
            {
                quad = new Mesh { name = "GoreSplatQuad" };
                quad.SetVertices(new[] { new Vector3(-0.5f, 0f, -0.5f), new Vector3(0.5f, 0f, -0.5f), new Vector3(-0.5f, 0f, 0.5f), new Vector3(0.5f, 0f, 0.5f) });
                quad.SetUVs(0, new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) });
                quad.SetNormals(new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up });
                quad.SetTriangles(new[] { 0, 2, 1, 1, 2, 3 }, 0);
                quad.RecalculateBounds();
            }
            if (mpb == null) mpb = new MaterialPropertyBlock();

            var go = new GameObject("GoreSplat");
            go.transform.SetParent(Root(), false);
            go.transform.position = hit.point + hit.normal * (0.004f + splats.Count * 0.0002f);
            go.transform.rotation = Quaternion.FromToRotation(Vector3.up, hit.normal) * Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f);
            float s = size * UnityEngine.Random.Range(0.75f, 1.25f);
            go.transform.localScale = new Vector3(s, 1f, s);
            go.AddComponent<MeshFilter>().sharedMesh = quad;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mpb.SetColor("_BaseColor", Color.Lerp(BloodColor, new Color(0.22f, 0f, 0f, 1f), UnityEngine.Random.value) * new Color(1f, 1f, 1f, 0.92f));
            mr.SetPropertyBlock(mpb);

            Prune();
            splats.Enqueue(go);
            while (splats.Count > MaxSplats)
            {
                var old = splats.Dequeue();
                if (old != null) UnityEngine.Object.Destroy(old);
            }
        }

        /// <summary>Removes every blood pool (new game).</summary>
        public static void ClearSplats()
        {
            while (splats.Count > 0) { var g = splats.Dequeue(); if (g != null) UnityEngine.Object.Destroy(g); }
        }
    }
}
