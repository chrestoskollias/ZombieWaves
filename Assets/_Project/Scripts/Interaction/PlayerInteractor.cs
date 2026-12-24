using UnityEngine;
using ZombieWaves.Input;
using ZombieWaves.Player;

namespace ZombieWaves.Interaction
{
    /// <summary>
    /// Finds the interactable the player is near and looking towards, shows its
    /// prompt (through the HUD) and uses it when Interact is pressed or held.
    /// </summary>
    public class PlayerInteractor : MonoBehaviour, IPlayerTickable, IRunsWhileMounted
    {
        [SerializeField] private Transform viewOrigin;
        [SerializeField] private float radius = 1.8f;
        [SerializeField] private LayerMask interactableMask = ~0;
        [Tooltip("How directly you must look at it (dot product, 1 = dead centre).")]
        [SerializeField] private float minLookDot = 0.3f;

        private readonly Collider[] buffer = new Collider[16];
        private float nextRepeat;
        private PlayerHealth playerHealth;

        public int TickOrder => 20;
        public IInteractable Focus { get; private set; }
        public string Prompt { get; private set; }
        /// <summary>0..1 progress towards the next repeat while holding.</summary>
        public float HoldProgress { get; private set; }
        public int InteractCount { get; private set; }

        private void Awake() => playerHealth = GetComponent<PlayerHealth>();

        public void Tick(PlayerController player, in PlayerInputFrame input, float dt)
        {
            // on a mounted gun the only thing to use is the gun itself (Interact lets go of it)
            Focus = playerHealth != null && playerHealth.IsDowned ? null
                  : player.Mount is IInteractable mount ? mount
                  : FindBest(player);
            Prompt = Focus?.GetPrompt(player);
            if (Focus == null || !Focus.CanInteract(player)) { HoldProgress = 0f; return; }

            if (Focus.IsHoldRepeat)
            {
                if (input.InteractPressed) nextRepeat = Time.time + Focus.RepeatInterval;
                if (input.InteractHeld)
                {
                    HoldProgress = 1f - Mathf.Clamp01((nextRepeat - Time.time) / Mathf.Max(0.01f, Focus.RepeatInterval));
                    if (Time.time >= nextRepeat)
                    {
                        Use(player);
                        InteractCount++;
                        nextRepeat = Time.time + Focus.RepeatInterval;
                    }
                    if (Focus is IHoldProgress own) HoldProgress = own.GetHoldProgress(player);
                }
                else HoldProgress = 0f;
            }
            else if (input.InteractPressed)
            {
                Use(player);
                InteractCount++;
            }
        }

        /// <summary>Online, shared things (doors, boards, the box, the .50 cal) are asked of the host; everything else is used directly.</summary>
        private void Use(PlayerController player)
        {
            if (Net.NetWorld.Intercept(Focus, player)) return;
            Focus.Interact(player);
        }

        private IInteractable FindBest(PlayerController player)
        {
            Vector3 eye = viewOrigin != null ? viewOrigin.position : transform.position + Vector3.up * 1.6f;
            Vector3 fwd = viewOrigin != null ? viewOrigin.forward : transform.forward;
            int n = Physics.OverlapSphereNonAlloc(transform.position + Vector3.up * 0.9f, radius, buffer, interactableMask, QueryTriggerInteraction.Collide);
            IInteractable best = null;
            float bestScore = float.MinValue;
            for (int i = 0; i < n; i++)
            {
                var it = buffer[i].GetComponentInParent<IInteractable>();
                if (it == null) continue;
                Vector3 to = buffer[i].bounds.center - eye;
                float dot = Vector3.Dot(fwd, to.normalized);
                if (dot < minLookDot) continue;
                float score = dot - to.magnitude * 0.1f;
                if (score > bestScore) { bestScore = score; best = it; }
            }
            return best;
        }
    }
}
