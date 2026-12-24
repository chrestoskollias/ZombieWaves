using UnityEngine;
using UnityEngine.InputSystem;
using ZombieWaves.Combat;
using ZombieWaves.Level;

namespace ZombieWaves.Player
{
    /// <summary>
    /// Test keys, only in the editor and development builds:
    /// K = take 60 damage, L = revive, B = break the nearest barricade's boards,
    /// V = third-person view (to watch your own body's animations, e.g. going prone).
    /// </summary>
    public class PlayerDebugKeys : MonoBehaviour
    {
        private Health health;
        private PlayerHealth playerHealth;
        private PlayerBodyAnimator body;
        private PlayerLook look;
        private bool thirdPerson;
        private static readonly Vector3 ThirdPersonOffset = new Vector3(0.5f, 0.3f, -2.6f);

        private void Awake()
        {
            health = GetComponent<Health>();
            playerHealth = GetComponent<PlayerHealth>();
            body = GetComponent<PlayerBodyAnimator>();
            look = GetComponent<PlayerLook>();
        }

        /// <summary>Debug only: pulls the camera back behind the player and shows the whole body.</summary>
        public void SetThirdPerson(bool on)
        {
            thirdPerson = on;
            if (body != null) body.ThirdPersonVisible = on;
            if (look != null && look.Camera != null)
            {
                look.Camera.transform.localPosition = on ? ThirdPersonOffset : Vector3.zero;
                foreach (var cam in look.Camera.GetComponentsInChildren<Camera>(true))
                    if (cam != look.Camera) cam.enabled = !on; // hide the first-person gun
            }
        }

        public bool ThirdPerson => thirdPerson;

        private void OnDisable() { if (thirdPerson) SetThirdPerson(false); }

        private void Update()
        {
            if (!Debug.isDebugBuild) return; // editor and development builds only
            var kb = Keyboard.current;
            if (kb == null) return;
            if (kb.kKey.wasPressedThisFrame && health != null)
                health.TakeDamage(new DamageInfo(60f, transform.position, -transform.forward, null, "debug"));
            if (kb.lKey.wasPressedThisFrame && playerHealth != null) playerHealth.Revive();
            if (kb.vKey.wasPressedThisFrame) SetThirdPerson(!thirdPerson);
            if (kb.bKey.wasPressedThisFrame && !Net.Online.IsGuest)
            {
                Barricade nearest = null; float best = float.MaxValue;
                foreach (var b in FindObjectsByType<Barricade>(FindObjectsInactive.Exclude))
                {
                    float d = (b.transform.position - transform.position).sqrMagnitude;
                    if (d < best) { best = d; nearest = b; }
                }
                if (nearest != null) nearest.TearAllBoards();
            }
        }
    }
}
