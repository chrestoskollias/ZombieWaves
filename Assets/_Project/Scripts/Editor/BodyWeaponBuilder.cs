using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using ZombieWaves.Player;
using ZombieWaves.Weapons;

namespace ZombieWaves.EditorTools
{
    /// <summary>
    /// Gives the player's body a gun in its right hand (BodyWeaponHolder).
    /// The grip is measured from the gun-holding clips: in each pose the gun sits in the palm and
    /// points the way the body faces, so the stance clips aim it straight ahead.
    /// Runs as part of the player prefab build (PlayerPrefabExtensions).
    /// </summary>
    public static class BodyWeaponBuilder
    {
        public const string GunRootName = "HandGun";

        public static void ApplyBodyWeapon(GameObject root)
        {
            var bodyAnim = root.GetComponent<PlayerBodyAnimator>();
            var animator = bodyAnim != null ? bodyAnim.Animator : null;
            if (animator == null || !animator.isHuman) { Debug.LogError("[BodyWeaponBuilder] Player has no humanoid body"); return; }

            var hand = animator.GetBoneTransform(HumanBodyBones.RightHand);
            var old = hand.Find(GunRootName);
            if (old != null) Object.DestroyImmediate(old.gameObject);
            var gunRoot = new GameObject(GunRootName).transform;
            gunRoot.SetParent(hand, false);
            Vector3 hs = hand.lossyScale; // keep the gun at its real size whatever the rig's bone scale
            gunRoot.localScale = new Vector3(1f / hs.x, 1f / hs.y, 1f / hs.z);
            gunRoot.gameObject.layer = ProjectLayers.Layer("Player");

            var holder = root.GetComponent<BodyWeaponHolder>();
            if (holder == null) holder = root.AddComponent<BodyWeaponHolder>();
            var so = new SerializedObject(holder);
            so.FindProperty("body").objectReferenceValue = bodyAnim;
            so.FindProperty("weapons").objectReferenceValue = root.GetComponent<WeaponController>();
            so.FindProperty("melee").objectReferenceValue = root.GetComponent<MeleeController>();
            so.FindProperty("look").objectReferenceValue = root.GetComponent<PlayerLook>();
            so.FindProperty("gunRoot").objectReferenceValue = gunRoot;

            void Grip(string clipPath, string posField, string rotField)
            {
                Measure(animator, PlayerBodyBuilder.FbxClip(clipPath), out Vector3 p, out Quaternion r);
                so.FindProperty(posField).vector3Value = p;
                so.FindProperty(rotField).quaternionValue = r;
            }
            Grip(PlayerBodyBuilder.RifleHipClipPath, "rifleHipPos", "rifleHipRot");
            Grip(PlayerBodyBuilder.RifleAimClipPath, "rifleAimPos", "rifleAimRot");
            Grip(PlayerBodyBuilder.PistolHipClipPath, "pistolHipPos", "pistolHipRot");
            Grip(PlayerBodyBuilder.PistolAimClipPath, "pistolAimPos", "pistolAimRot");
            so.FindProperty("rifleReloadLength").floatValue = PlayerBodyBuilder.FbxClip(PlayerBodyBuilder.RifleReloadClipPath).length;
            so.FindProperty("pistolReloadLength").floatValue = PlayerBodyBuilder.FbxClip(PlayerBodyBuilder.PistolReloadClipPath).length;
            so.ApplyModifiedPropertiesWithoutUndo();

            var vm = root.GetComponentInChildren<WeaponViewmodel>(true);
            if (vm != null) PlayerPrefabBuilder.Set(vm, "bodyGun", holder);
        }

        /// <summary>
        /// Poses the body in the middle of the clip and returns, relative to the right hand, the grip frame:
        /// in the palm, forward = the way the body faces, up = the body's up.
        /// The body is put back exactly as it was afterwards.
        /// </summary>
        public static void Measure(Animator animator, AnimationClip clip, out Vector3 localPos, out Quaternion localRot)
        {
            var saved = new List<(Transform t, Vector3 p, Quaternion r, Vector3 s)>();
            foreach (var t in animator.GetComponentsInChildren<Transform>(true)) saved.Add((t, t.localPosition, t.localRotation, t.localScale));

            var graph = PlayableGraph.Create("BodyWeaponMeasure");
            try
            {
                graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                var output = AnimationPlayableOutput.Create(graph, "out", animator);
                var cp = AnimationClipPlayable.Create(graph, clip);
                cp.SetApplyFootIK(false);
                cp.SetTime(clip.length * 0.5f);
                output.SetSourcePlayable(cp);
                graph.Evaluate(0f);

                var body = animator.transform;
                var hand = animator.GetBoneTransform(HumanBodyBones.RightHand);
                var middle = animator.GetBoneTransform(HumanBodyBones.RightMiddleProximal);
                Vector3 fingers = (middle.position - hand.position).normalized;
                Vector3 palm = hand.position + fingers * 0.05f;
                Quaternion frame = Quaternion.LookRotation(body.forward, body.up);
                localPos = hand.InverseTransformPoint(palm);
                localRot = Quaternion.Inverse(hand.rotation) * frame;
            }
            finally
            {
                graph.Destroy();
                foreach (var s in saved) { s.t.localPosition = s.p; s.t.localRotation = s.r; s.t.localScale = s.s; }
            }
        }
    }

    public static partial class PlayerPrefabExtensions
    {
        static partial void ApplyBodyWeapon(GameObject root) => BodyWeaponBuilder.ApplyBodyWeapon(root);
    }
}
