using UnityEngine;

namespace ZombieWaves.Zombies
{
    /// <summary>
    /// Climbing in through a broken window. The zombie grabs the sill with both hands, steps up and
    /// crouches in the opening, then steps down on the inside, lands and stands up.
    ///
    /// The Vault animator state plays a climb clip (spine, head and arm shapes); this component puts
    /// the body, hands and feet exactly where they must be for this window with IK, so the hands sit
    /// on the sill, the feet on the ground, sill and floor, and nothing passes through the wall.
    /// Lives on the same object as the zombie's Animator (OnAnimatorIK is only called there).
    /// </summary>
    [RequireComponent(typeof(Animator))]
    public class ZombieWindowClimb : MonoBehaviour
    {
        /// <summary>Standing hips height for a body of human scale 1.</summary>
        public const float HipsPerHumanScale = 0.92f;

        private enum Surface { Outside, Sill, Inside }

        /// <summary>One pose of the climb. Positions are in the window's frame: x to the right,
        /// y up from the sill top, z into the room (negative is outside).</summary>
        private struct Key
        {
            public float u;
            public float hipsZ; public Surface hipsOn; public float hipsH; // hips height in standing-hips units
            public float hipsCap;                                          // highest the hips go above the sill (0 = no cap)
            public float hipsMin;                                          // lowest the hips go relative to the sill (0 = none)
            public float pitch;                                            // forward lean of the pelvis, degrees
            public Vector3 lHand, rHand; public float handW;
            public Vector3 lFoot, rFoot; public Surface lFootOn, rFootOn; public float footW;
        }

        // Start (u = 0) and end (u = 1) take the hips and feet from where the zombie actually is.
        private static readonly Key[] Keys =
        {
            new Key { u = 0f,    hipsZ = -1.00f, hipsOn = Surface.Outside, hipsH = 1.00f, pitch = 10f,
                      lHand = new Vector3(-0.27f, 0.03f, -0.10f), rHand = new Vector3(0.27f, 0.03f, -0.10f), handW = 0f,
                      lFoot = new Vector3(-0.11f, 0f, -1.00f), rFoot = new Vector3(0.11f, 0f, -1.00f), lFootOn = Surface.Outside, rFootOn = Surface.Outside, footW = 0f },
            // Reach: steps up to the wall and puts both hands on the sill.
            new Key { u = 0.17f, hipsZ = -0.68f, hipsOn = Surface.Outside, hipsH = 0.94f, hipsCap = 0.10f, pitch = 34f,
                      lHand = new Vector3(-0.27f, 0.03f, -0.09f), rHand = new Vector3(0.27f, 0.03f, -0.09f), handW = 1f,
                      lFoot = new Vector3(-0.12f, 0f, -0.72f), rFoot = new Vector3(0.12f, 0f, -0.66f), lFootOn = Surface.Outside, rFootOn = Surface.Outside, footW = 1f },
            // Pushes up on the hands and puts the right foot on the sill.
            new Key { u = 0.36f, hipsZ = -0.52f, hipsOn = Surface.Outside, hipsH = 1.08f, hipsCap = 0.20f, hipsMin = 0.10f, pitch = 48f,
                      lHand = new Vector3(-0.27f, 0.03f, -0.03f), rHand = new Vector3(0.27f, 0.03f, -0.03f), handW = 1f,
                      lFoot = new Vector3(-0.12f, 0f, -0.64f), rFoot = new Vector3(0.12f, 0f, -0.05f), lFootOn = Surface.Outside, rFootOn = Surface.Sill, footW = 1f },
            // Crouched on the sill, bent forward under the top of the window.
            new Key { u = 0.52f, hipsZ = -0.02f, hipsOn = Surface.Sill, hipsH = 0.46f, pitch = 58f,
                      lHand = new Vector3(-0.30f, 0.03f, 0.11f), rHand = new Vector3(0.30f, 0.03f, 0.11f), handW = 0.55f,
                      lFoot = new Vector3(-0.12f, 0f, -0.06f), rFoot = new Vector3(0.12f, 0f, -0.01f), lFootOn = Surface.Sill, rFootOn = Surface.Sill, footW = 1f },
            // Steps down: right foot to the floor inside, left still on the sill.
            new Key { u = 0.68f, hipsZ = 0.40f, hipsOn = Surface.Inside, hipsH = 1.00f, pitch = 34f,
                      lHand = new Vector3(-0.30f, 0.03f, 0.13f), rHand = new Vector3(0.30f, 0.03f, 0.13f), handW = 0.2f,
                      lFoot = new Vector3(-0.12f, 0f, 0.02f), rFoot = new Vector3(0.12f, 0f, 0.44f), lFootOn = Surface.Sill, rFootOn = Surface.Inside, footW = 1f },
            // Lands with both feet, knees bent.
            new Key { u = 0.84f, hipsZ = 0.62f, hipsOn = Surface.Inside, hipsH = 0.78f, pitch = 26f,
                      lHand = new Vector3(-0.30f, 0.03f, 0.13f), rHand = new Vector3(0.30f, 0.03f, 0.13f), handW = 0f,
                      lFoot = new Vector3(-0.12f, 0f, 0.56f), rFoot = new Vector3(0.12f, 0f, 0.68f), lFootOn = Surface.Inside, rFootOn = Surface.Inside, footW = 1f },
            // Stands up and walks on.
            new Key { u = 1f,    hipsZ = 0.86f, hipsOn = Surface.Inside, hipsH = 1.00f, pitch = 10f,
                      lHand = new Vector3(-0.30f, 0.03f, 0.13f), rHand = new Vector3(0.30f, 0.03f, 0.13f), handW = 0f,
                      lFoot = new Vector3(-0.11f, 0f, 0.84f), rFoot = new Vector3(0.11f, 0f, 0.88f), lFootOn = Surface.Inside, rFootOn = Surface.Inside, footW = 0f },
        };

        private const float BlendIn = 0.12f, BlendOut = 0.10f; // of the climb, from / back to the natural pose

        private Animator animator;
        private Vector3 origin, fwd, right;
        private float yOutside, yInside, hips, ankle;
        private float startX, startZ, startYaw;
        private Quaternion frameRot;
        private Transform hipsBone;
        private Vector3 comOffset;          // body centre (what IK moves) from the hip joint, in body space
        private Vector3 setBodyPos; private Quaternion setBodyRot; private bool bodySet;
        private float setU, lastU = -1f, prevU = -1f; private Vector3 lastOff, prevOff; // offset history, to predict this frame's

        public bool Active { get; private set; }
        /// <summary>0..1 through the climb.</summary>
        public float Progress { get; set; }
        /// <summary>Largest gap seen between the game's and the clip's climb clocks (for tests).</summary>
        public float DebugLag { get; private set; }
        private static readonly int ClimbStateHash = Animator.StringToHash("Vault");
        /// <summary>Where the climb ends, on the inside floor.</summary>
        public Vector3 EndPoint => Point(0f, yInside, Keys[Keys.Length - 1].hipsZ);
        public Quaternion EndRotation => frameRot;
        /// <summary>Where the climb wants the hip joint this frame (for tests).</summary>
        public Vector3 HipsTarget { get; private set; }

        private void Awake() => animator = GetComponent<Animator>();

        /// <summary>Starts the climb through the window whose sill-top centre is <paramref name="window"/>
        /// (its forward points outside), from the zombie's current position.</summary>
        public void Begin(Transform window, float outsideFloorY, float insideFloorY, Transform zombie)
        {
            if (animator == null) animator = GetComponent<Animator>();
            origin = window.position;
            fwd = Vector3.ProjectOnPlane(-window.forward, Vector3.up).normalized;
            right = Vector3.Cross(Vector3.up, fwd);
            frameRot = Quaternion.LookRotation(fwd, Vector3.up);
            yOutside = outsideFloorY - origin.y;
            yInside = insideFloorY - origin.y;
            float scale = animator.humanScale * zombie.lossyScale.y;
            hips = HipsPerHumanScale * scale;
            ankle = 0.095f * scale;
            Vector3 d = zombie.position - origin;
            startX = Vector3.Dot(d, right);
            startZ = Mathf.Min(Vector3.Dot(d, fwd), Resolve(1).hipsZ - 0.05f);
            startYaw = Mathf.DeltaAngle(0f, zombie.eulerAngles.y - frameRot.eulerAngles.y);
            hipsBone = animator.GetBoneTransform(HumanBodyBones.Hips);
            comOffset = hipsBone != null ? Quaternion.Inverse(animator.bodyRotation) * (animator.bodyPosition - hipsBone.position) : Vector3.zero;
            bodySet = false;
            lastU = prevU = -1f;
            Progress = 0f;
            DebugLag = 0f;
            // Off screen the animator would skip the IK pass and leave the bones where they were while
            // the zombie moves on, so the first frame back on screen shows it off its path. The climb is
            // short: keep it fully animated for its length.
            if (!Active) savedCulling = animator.cullingMode;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            Active = true;
        }

        public void End()
        {
            if (Active && animator != null) animator.cullingMode = savedCulling;
            Active = false; Progress = 0f;
        }
        private AnimatorCullingMode savedCulling = AnimatorCullingMode.CullUpdateTransforms;

        /// <summary>Where the zombie's root goes at this point of the climb (under the hips).</summary>
        public void RootPose(float u, out Vector3 position, out Quaternion rotation)
        {
            Sample(u, out var k);
            position = Point(Mathf.Lerp(startX, 0f, Ease(u / Keys[2].u)), HipsY(k) - hips, k.hipsZ);
            rotation = frameRot * Quaternion.Euler(0f, Mathf.Lerp(startYaw, 0f, Ease(u / Keys[1].u)), 0f);
        }

        // ================================================================== IK

        private void OnAnimatorIK(int layerIndex)
        {
            if (!Active || layerIndex != 0) return;
            float u = Mathf.Clamp01(Progress);
            // Follow the clip's own clock, so the keys match the pose the animator just evaluated
            // (the game's clock can be a frame apart from it, which matters on long frames).
            var st = animator.GetCurrentAnimatorStateInfo(0);
            if (st.shortNameHash == ClimbStateHash) u = Mathf.Clamp01(st.normalizedTime);
            else if (animator.IsInTransition(0))
            {
                var next = animator.GetNextAnimatorStateInfo(0);
                if (next.shortNameHash == ClimbStateHash) u = Mathf.Clamp01(next.normalizedTime);
            }
            DebugLag = Mathf.Max(DebugLag, Mathf.Abs(u - Mathf.Clamp01(Progress)));
            Sample(u, out var k);
            float x = Mathf.Lerp(startX, 0f, Ease(u / Keys[2].u));
            Quaternion yaw = frameRot * Quaternion.Euler(0f, Mathf.Lerp(startYaw, 0f, Ease(u / Keys[1].u)), 0f);

            // Body: blend from the natural pose at the start and back to it at the end.
            float bodyW = Ease(u / BlendIn) * Ease((1f - u) / BlendOut);
            // The keys place the hip joint; IK moves the body centre, which sits a little ahead of it.
            Vector3 hipsPos = Point(x, HipsY(k), k.hipsZ);
            Quaternion bodyRot = yaw * Quaternion.Euler(k.pitch, 0f, 0f);
            Vector3 bodyPos = hipsPos + bodyRot * PredictOffset(u);
            HipsTarget = hipsPos;
            setBodyRot = Quaternion.Slerp(animator.bodyRotation, bodyRot, bodyW);
            setBodyPos = Vector3.Lerp(animator.bodyPosition, bodyPos, bodyW);
            animator.bodyPosition = setBodyPos;
            animator.bodyRotation = setBodyRot;
            bodySet = true;
            setU = u;

            // Feet on the ground, sill and floor; knees point forward.
            Vector3 lFoot = Point(k.lFoot.x + x * (1f - k.footW), k.lFoot.y + ankle, k.lFoot.z);
            Vector3 rFoot = Point(k.rFoot.x + x * (1f - k.footW), k.rFoot.y + ankle, k.rFoot.z);
            Goal(AvatarIKGoal.LeftFoot, AvatarIKHint.LeftKnee, lFoot, yaw, k.footW, KneeHint(hipsPos, lFoot, -1f));
            Goal(AvatarIKGoal.RightFoot, AvatarIKHint.RightKnee, rFoot, yaw, k.footW, KneeHint(hipsPos, rFoot, 1f));

            // Hands flat on the sill, fingers forward.
            Vector3 lHand = Point(k.lHand.x, k.lHand.y, k.lHand.z);
            Vector3 rHand = Point(k.rHand.x, k.rHand.y, k.rHand.z);
            Goal(AvatarIKGoal.LeftHand, AvatarIKHint.LeftElbow, lHand, frameRot * Quaternion.Euler(0f, 90f, 0f), k.handW, ElbowHint(hipsPos, -1f));
            Goal(AvatarIKGoal.RightHand, AvatarIKHint.RightElbow, rHand, frameRot * Quaternion.Euler(0f, -90f, 0f), k.handW, ElbowHint(hipsPos, 1f));

            // Eyes stay on the room.
            animator.SetLookAtWeight(0.7f * bodyW, 0f, 0.6f, 1f, 0.5f);
            animator.SetLookAtPosition(Point(0f, yInside + hips * 1.6f, 3f));
        }

        private void LateUpdate()
        {
            // Measure where the body centre ended up relative to the hip joint in this pose, so next
            // frame's keyed hip position is hit exactly even though the climb bends the body.
            if (!Active || !bodySet || hipsBone == null) return;
            bodySet = false; // only measure frames whose IK pass ran (an off-screen animator skips it)
            Vector3 off = Quaternion.Inverse(setBodyRot) * (setBodyPos - hipsBone.position);
            comOffset = off; // depends only on the pose, so no smoothing (it would only lag)
            prevU = lastU; prevOff = lastOff;
            lastU = setU; lastOff = off;
        }

        /// <summary>The offset changes with the pose as the climb goes on: carry the last change forward
        /// so a long frame (big step in the climb) still puts the hips where they belong.</summary>
        private Vector3 PredictOffset(float u)
        {
            if (lastU < 0f) return comOffset;
            if (prevU < 0f || lastU - prevU < 0.0005f) return lastOff;
            float ratio = Mathf.Clamp((u - lastU) / (lastU - prevU), 0f, 4f);
            return lastOff + (lastOff - prevOff) * ratio;
        }

        private void Goal(AvatarIKGoal goal, AvatarIKHint hint, Vector3 pos, Quaternion rot, float w, Vector3 hintPos)
        {
            animator.SetIKPositionWeight(goal, w);
            animator.SetIKRotationWeight(goal, w);
            animator.SetIKPosition(goal, pos);
            animator.SetIKRotation(goal, rot);
            animator.SetIKHintPositionWeight(hint, w);
            animator.SetIKHintPosition(hint, hintPos);
        }

        private Vector3 KneeHint(Vector3 hipsPos, Vector3 foot, float side)
        {
            // Standing: knees point forward. Foot lifted high (stepping up onto the sill): the knee
            // comes up towards the chest instead, over the sill rather than into the wall below it.
            float lift = Mathf.Clamp01((foot.y - (hipsPos.y - 0.85f * hips)) / (0.6f * hips));
            return (hipsPos + foot) * 0.5f + fwd * (0.45f * hips * (1f - 0.5f * lift)) + Vector3.up * (0.5f * hips * lift)
                   + right * (side * 0.12f * hips);
        }

        private Vector3 ElbowHint(Vector3 body, float side) =>
            body + Vector3.up * (0.45f * hips) + right * (side * 0.45f * hips) - fwd * (0.15f * hips);

        // ================================================================== keys

        private float SurfaceY(Surface s) => s == Surface.Outside ? yOutside : s == Surface.Inside ? yInside : 0f;
        // Big bodies keep their hips (and so their shoulders) low enough for the hands to reach the sill.
        // High outside sills: it pulls itself up on its arms so the knee clears the sill.
        private float HipsY(Key k)
        {
            float y = SurfaceY(k.hipsOn) + k.hipsH * hips;
            if (k.hipsMin != 0f) y = Mathf.Max(y, k.hipsMin);
            return k.hipsCap > 0f ? Mathf.Min(y, k.hipsCap) : y;
        }
        private Vector3 Point(float x, float y, float z) => origin + right * x + Vector3.up * y + fwd * z;

        /// <summary>The pose at <paramref name="u"/>, hips height already resolved into k.hipsH (via hipsOn = Sill).</summary>
        private void Sample(float u, out Key k)
        {
            int i = 0;
            while (i < Keys.Length - 2 && u > Keys[i + 1].u) i++;
            Key a = Resolve(i), b = Resolve(i + 1);
            float t = Mathf.Clamp01((u - a.u) / Mathf.Max(0.0001f, b.u - a.u));

            k = default;
            k.u = u;
            // Going up: rise first, then move forward. Going down: move forward first, then drop.
            Vector2 h = Step(new Vector2(a.hipsZ, HipsY(a)), new Vector2(b.hipsZ, HipsY(b)), t, 0f);
            k.hipsZ = h.x; k.hipsOn = Surface.Sill; k.hipsH = h.y / hips;
            k.pitch = Mathf.Lerp(a.pitch, b.pitch, Ease(t));
            float ht = Ease(t);
            k.lHand = Vector3.Lerp(a.lHand, b.lHand, ht); k.rHand = Vector3.Lerp(a.rHand, b.rHand, ht);
            k.handW = Mathf.Lerp(a.handW, b.handW, ht);
            k.lFoot = Foot(a.lFoot, SurfaceY(a.lFootOn), b.lFoot, SurfaceY(b.lFootOn), t);
            k.rFoot = Foot(a.rFoot, SurfaceY(a.rFootOn), b.rFoot, SurfaceY(b.rFootOn), t);
            k.lFootOn = k.rFootOn = Surface.Sill; // y already resolved
            k.footW = Mathf.Lerp(a.footW, b.footW, ht);
        }

        /// <summary>Key i with the zombie's real start and end filled in.</summary>
        private Key Resolve(int i)
        {
            var k = Keys[i];
            if (i == 1 || i == 2)
            {
                // Bigger bodies stand further back from the wall before stepping up, so the rising
                // knee stays clear of it.
                float size = hips / (HipsPerHumanScale * 1.041f);
                k.hipsZ *= size;
                if (k.lFootOn == Surface.Outside) k.lFoot.z *= size;
                if (k.rFootOn == Surface.Outside) k.rFoot.z *= size;
            }
            if (i == 0)
            {
                k.hipsZ = startZ;
                k.lFoot.z = startZ - 0.04f; k.rFoot.z = startZ + 0.04f;
                k.lFoot.x += startX; k.rFoot.x += startX;
            }
            return k;
        }

        private static Vector3 Foot(Vector3 a, float ay, Vector3 b, float by, float t)
        {
            Vector2 p = Step(new Vector2(a.z, ay), new Vector2(b.z, by), t, 0.07f, 0.55f);
            return new Vector3(Mathf.Lerp(a.x, b.x, Ease(t)), p.y, p.x);
        }

        /// <summary>From a to b (x = forward, y = up). A rise goes up before forward and a drop goes
        /// forward before down, so feet and hips clear the sill's edges. Feet also lift a little.</summary>
        private static Vector2 Step(Vector2 a, Vector2 b, float t, float lift, float split = 0.65f)
        {
            float dy = b.y - a.y, moved = Vector2.Distance(a, b);
            float tz, ty, rest = 1f - split;
            if (dy > 0.15f) { ty = Ease(t / split); tz = Ease((t - rest) / split); }
            else if (dy < -0.15f) { tz = Ease(t / split); ty = Ease((t - rest) / split); }
            else tz = ty = Ease(t);
            float arc = moved > 0.08f ? lift * Mathf.Sin(Mathf.Clamp01(t) * Mathf.PI) : 0f;
            return new Vector2(Mathf.Lerp(a.x, b.x, tz), Mathf.Lerp(a.y, b.y, ty) + arc);
        }

        private static float Ease(float t) { t = Mathf.Clamp01(t); return t * t * (3f - 2f * t); }
    }
}
