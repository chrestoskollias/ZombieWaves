using UnityEngine;

namespace ZombieWaves.Weapons
{
    /// <summary>Which hand.</summary>
    public enum Side { Left = 0, Right = 1 }

    /// <summary>How a hand's fingers are bent.</summary>
    public enum HandShape
    {
        Relaxed,    // fingers loosely open
        Grip,       // wrapped round a pistol grip, index finger on the trigger
        Wrap,       // all four fingers wrapped round a handguard, pump or tube
        Hold,       // holding a magazine, shell or rocket: fingers and thumb closed on it
        Pinch,      // fingertips on a small part (charging handle, slide serrations)
        Flat,       // open hand (slapping a magazine home, pushing a cover shut)
        Cradle,     // support hand under a handguard: fingers up its far side to the top edge, thumb lying along the near side
    }

    /// <summary>
    /// Poses a humanoid arm (the Survivalist skeleton: upperarm/lowerarm/hand/fingers): two-bone IK puts the
    /// palm on a target with the elbow bent toward a hint, the forearm twist shares the wrist's roll,
    /// and the fingers curl into a shape. Works on the first-person arms (no Animator: they start from the
    /// bind pose every frame) and on the third-person body (on top of the animated pose).
    /// A hand target is a "palm frame": position = middle of the palm, rotation forward = along the fingers,
    /// up = out of the palm (the palm faces +up).
    /// </summary>
    public class ArmRig
    {
        private class Arm
        {
            public Transform upper, lower, twist, hand;
            public Quaternion upperBind, lowerBind, twistBind, handBind;
            public Vector3 palmLocal;            // palm centre in the hand's space
            public Quaternion frameToHand;       // palm frame -> hand rotation
            public Vector3 lowerAxisLocal;       // forearm direction (elbow -> wrist) in the lower arm's space
            public Finger[] fingers;
        }

        private class Finger
        {
            public Transform[] bones;
            public Quaternion[] bind;
            public Vector3[] axis;               // curl axis in each bone's local space
            public bool thumb, index;
        }

        private readonly Arm[] arms = new Arm[2];
        public bool Valid { get; private set; }

        /// <summary>
        /// Finds the arm bones under root. Call while the rig is in its bind pose (or at least its
        /// fingers are): the curl axes and palm frame are measured from it.
        /// </summary>
        public ArmRig(Transform root)
        {
            Valid = true;
            for (int s = 0; s < 2; s++)
            {
                string x = s == 0 ? "_l" : "_r";
                var a = new Arm
                {
                    upper = Find(root, "upperarm" + x),
                    lower = Find(root, "lowerarm" + x),
                    twist = Find(root, "lowerarm_twist_01" + x),
                    hand = Find(root, "hand" + x),
                };
                if (a.upper == null || a.lower == null || a.hand == null) { Valid = false; return; }
                a.upperBind = a.upper.localRotation; a.lowerBind = a.lower.localRotation; a.handBind = a.hand.localRotation;
                if (a.twist != null) a.twistBind = a.twist.localRotation;
                a.lowerAxisLocal = a.lower.InverseTransformDirection(a.hand.position - a.lower.position).normalized;

                var middle = Find(a.hand, "middle_01" + x);
                var index = Find(a.hand, "index_01" + x);
                var pinky = Find(a.hand, "pinky_01" + x);
                var thumb2 = Find(a.hand, "thumb_02" + x);
                if (middle == null || index == null || pinky == null || thumb2 == null) { Valid = false; return; }
                Vector3 f = (middle.position - a.hand.position).normalized;
                Vector3 across = Vector3.ProjectOnPlane(index.position - pinky.position, f).normalized;
                Vector3 p = Vector3.Cross(f, across).normalized;
                Vector3 knuckles = (index.position + pinky.position) * 0.5f;
                if (Vector3.Dot(thumb2.position - knuckles, p) < 0f) p = -p; // the thumb sits on the palm side
                a.palmLocal = a.hand.InverseTransformPoint(a.hand.position + f * 0.05f + p * 0.018f);
                Quaternion frame = Quaternion.LookRotation(f, p);
                a.frameToHand = Quaternion.Inverse(frame) * a.hand.rotation;

                string[] names = { "thumb", "index", "middle", "ring", "pinky" };
                a.fingers = new Finger[names.Length];
                for (int i = 0; i < names.Length; i++)
                {
                    var fi = new Finger { bones = new Transform[3], bind = new Quaternion[3], axis = new Vector3[3], thumb = i == 0, index = i == 1 };
                    for (int j = 0; j < 3; j++)
                    {
                        var b = Find(a.hand, $"{names[i]}_0{j + 1}{x}");
                        if (b == null) { Valid = false; return; }
                        fi.bones[j] = b;
                        fi.bind[j] = b.localRotation;
                    }
                    for (int j = 0; j < 3; j++)
                    {
                        var b = fi.bones[j];
                        Vector3 dir = j < 2 ? fi.bones[j + 1].position - b.position : b.position - fi.bones[j - 1].position;
                        // bend toward the palm; the thumb folds across it toward the little finger
                        Vector3 toward = fi.thumb ? (p * 0.6f - across * 0.8f).normalized : p;
                        Vector3 axisW = Vector3.Cross(dir.normalized, toward).normalized;
                        fi.axis[j] = Quaternion.Inverse(b.rotation) * axisW;
                    }
                    a.fingers[i] = fi;
                }
                arms[s] = a;
            }
        }

        private static Transform Find(Transform root, string name)
        {
            if (root.name == name) return root;
            foreach (Transform c in root)
            {
                var r = Find(c, name);
                if (r != null) return r;
            }
            return null;
        }

        public Transform Hand(Side s) => arms[(int)s].hand;
        public Transform Upper(Side s) => arms[(int)s].upper;
        public Transform Lower(Side s) => arms[(int)s].lower;

        /// <summary>Where the middle of the palm is now.</summary>
        public Vector3 PalmPosition(Side s) { var a = arms[(int)s]; return a.hand.TransformPoint(a.palmLocal); }
        /// <summary>The palm frame now (forward along the fingers, up out of the palm).</summary>
        public Quaternion PalmRotation(Side s) { var a = arms[(int)s]; return a.hand.rotation * Quaternion.Inverse(a.frameToHand); }
        /// <summary>Full arm length, shoulder to wrist.</summary>
        public float Reach(Side s)
        {
            var a = arms[(int)s];
            return (a.lower.position - a.upper.position).magnitude + (a.hand.position - a.lower.position).magnitude;
        }

        /// <summary>Back to the bind pose (the first-person arms have no Animator to do it).</summary>
        public void ResetToBind()
        {
            foreach (var a in arms)
            {
                a.upper.localRotation = a.upperBind; a.lower.localRotation = a.lowerBind; a.hand.localRotation = a.handBind;
                if (a.twist != null) a.twist.localRotation = a.twistBind;
                foreach (var f in a.fingers) for (int j = 0; j < 3; j++) f.bones[j].localRotation = f.bind[j];
            }
        }

        /// <summary>
        /// Puts the palm on palmPos/palmRot, the elbow bent toward hint. weight 0..1 blends from the current pose.
        /// </summary>
        public void Solve(Side s, Vector3 palmPos, Quaternion palmRot, Vector3 hint, float weight = 1f)
        {
            if (weight <= 0.0001f) return;
            var a = arms[(int)s];
            if (weight < 1f)
            {
                palmPos = Vector3.Lerp(PalmPosition(s), palmPos, weight);
                palmRot = Quaternion.Slerp(PalmRotation(s), palmRot, weight);
            }
            Quaternion handRot = palmRot * a.frameToHand;
            Vector3 wrist = palmPos - handRot * Vector3.Scale(a.palmLocal, a.hand.lossyScale);

            Vector3 root = a.upper.position;
            float la = (a.lower.position - root).magnitude;
            float lb = (a.hand.position - a.lower.position).magnitude;
            Vector3 toT = wrist - root;
            float d = Mathf.Clamp(toT.magnitude, Mathf.Abs(la - lb) + 0.001f, la + lb - 0.0005f);
            Vector3 dir = toT.sqrMagnitude > 1e-8f ? toT.normalized : a.upper.forward;
            Vector3 bendNormal = Vector3.Cross(dir, hint - root);
            if (bendNormal.sqrMagnitude < 1e-8f) bendNormal = Vector3.Cross(dir, Vector3.down);
            bendNormal.Normalize();
            float cosA = Mathf.Clamp((la * la + d * d - lb * lb) / (2f * la * d), -1f, 1f);
            Vector3 elbow = root + Quaternion.AngleAxis(Mathf.Acos(cosA) * Mathf.Rad2Deg, bendNormal) * dir * la;
            Vector3 end = root + dir * d;

            a.upper.rotation = Quaternion.FromToRotation(a.lower.position - root, elbow - root) * a.upper.rotation;
            a.lower.rotation = Quaternion.FromToRotation(a.hand.position - a.lower.position, end - elbow) * a.lower.rotation;

            // roll the forearm with the wrist: the lower arm takes half the roll, the twist bone a bit more,
            // so the sleeve and glove cuff don't screw round like a candy wrapper
            Quaternion rel = Quaternion.Inverse(a.lower.rotation) * handRot;
            Quaternion delta = rel * Quaternion.Inverse(a.handBind);
            Vector3 ax = a.lowerAxisLocal;
            Vector3 v = new Vector3(delta.x, delta.y, delta.z);
            Vector3 proj = Vector3.Project(v, ax);
            Quaternion twist = new Quaternion(proj.x, proj.y, proj.z, delta.w);
            if (twist.x * twist.x + twist.y * twist.y + twist.z * twist.z + twist.w * twist.w > 1e-8f)
            {
                twist = Normalize(twist);
                a.lower.localRotation = a.lower.localRotation * Quaternion.Slerp(Quaternion.identity, twist, 0.45f);
                if (a.twist != null) a.twist.localRotation = a.twistBind * Quaternion.Slerp(Quaternion.identity, twist, 0.3f);
            }
            a.hand.rotation = handRot;
        }

        private static Quaternion Normalize(Quaternion q)
        {
            float m = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
            return new Quaternion(q.x / m, q.y / m, q.z / m, q.w / m);
        }

        // curl per joint (base, middle, tip) in degrees
        private static readonly Vector3 CurlRelaxed = new Vector3(12f, 18f, 10f);
        private static readonly Vector3 CurlGrip = new Vector3(62f, 78f, 40f);   // round a slim pistol grip
        private static readonly Vector3 CurlWrap = new Vector3(42f, 52f, 32f);   // round a thick handguard or tube
        private static readonly Vector3 CurlHold = new Vector3(50f, 60f, 35f);
        private static readonly Vector3 CurlPinch = new Vector3(40f, 55f, 30f);
        private static readonly Vector3 CurlFlat = new Vector3(4f, 4f, 2f);
        private static readonly Vector3 CurlCradle = new Vector3(34f, 40f, 22f); // a lighter wrap: the tips stop at the top edge, not over it
        private static readonly Vector3 CurlTrigger = new Vector3(22f, 38f, 18f);
        private static readonly Vector3 ThumbRelaxed = new Vector3(5f, 8f, 5f);
        private static readonly Vector3 ThumbWrap = new Vector3(25f, 22f, 20f);
        private static readonly Vector3 ThumbHold = new Vector3(30f, 25f, 20f);
        private static readonly Vector3 ThumbFlat = new Vector3(0f, 0f, 0f);
        private static readonly Vector3 ThumbCradle = new Vector3(10f, 12f, 8f);

        private static Vector3 CurlFor(HandShape shape, Finger f)
        {
            switch (shape)
            {
                case HandShape.Grip: return f.thumb ? ThumbWrap : f.index ? CurlTrigger : CurlGrip;
                case HandShape.Wrap: return f.thumb ? ThumbWrap : CurlWrap;
                case HandShape.Hold: return f.thumb ? ThumbHold : CurlHold;
                case HandShape.Pinch: return f.thumb ? ThumbHold : f.index ? CurlPinch : CurlPinch + new Vector3(15f, 15f, 10f);
                case HandShape.Flat: return f.thumb ? ThumbFlat : CurlFlat;
                case HandShape.Cradle: return f.thumb ? ThumbCradle : CurlCradle;
                default: return f.thumb ? ThumbRelaxed : CurlRelaxed;
            }
        }

        /// <summary>Bends the fingers from their bind pose into a shape, blending between two shapes by t.</summary>
        public void SetFingers(Side s, HandShape from, HandShape to, float t, float trigger = 0f)
        {
            var a = arms[(int)s];
            foreach (var f in a.fingers)
            {
                Vector3 c = Vector3.Lerp(CurlFor(from, f), CurlFor(to, f), t);
                if (f.index && trigger > 0f) c += new Vector3(10f, 14f, 6f) * trigger; // squeeze the trigger
                for (int j = 0; j < 3; j++)
                    f.bones[j].localRotation = f.bind[j] * Quaternion.AngleAxis(c[j], f.axis[j]);
            }
        }
    }
}
