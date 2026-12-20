using UnityEngine;
using ZombieWaves.Player;
using ZombieWaves.Weapons;

namespace ZombieWaves.Interaction
{
    /// <summary>
    /// A wall buy for grenades (COD style): fills that kind up to the most you can carry.
    /// Molotovs and frag grenades share the lethal slot, so buying one swaps out the other.
    /// The name plate only shows when the player is close, like the wall guns.
    /// </summary>
    public class ThrowableBuy : MonoBehaviour, IInteractable
    {
        [SerializeField] private ThrowableKind kind;
        [SerializeField] private ThrowablesConfig config;
        [SerializeField] private TextMesh nameLabel;
        [SerializeField] private float showNameDistance = 1.8f;

        private float labelAlpha;

        public ThrowableKind Kind => kind;
        public int Cost => config != null ? config.PriceFor(kind) : 500;
        public bool NameVisible => nameLabel != null && nameLabel.gameObject.activeSelf && labelAlpha > 0.5f;
        public bool IsHoldRepeat => false;
        public float RepeatInterval => 0f;
        public int Purchases { get; private set; }

        private void Awake() { if (nameLabel != null) SetLabelAlpha(0f); }

        private void Update()
        {
            if (nameLabel == null) return;
            var cam = Camera.main;
            bool near = false;
            if (cam != null)
            {
                Vector3 d = cam.transform.position - transform.position;
                d.y = 0f;
                near = d.sqrMagnitude <= showNameDistance * showNameDistance;
            }
            float target = near ? 1f : 0f;
            if (!Mathf.Approximately(labelAlpha, target))
                SetLabelAlpha(Mathf.MoveTowards(labelAlpha, target, Time.deltaTime / 0.15f));
        }

        private void SetLabelAlpha(float a)
        {
            labelAlpha = a;
            var c = nameLabel.color; c.a = a; nameLabel.color = c;
            nameLabel.gameObject.SetActive(a > 0f);
        }

        public bool CanInteract(PlayerController player)
        {
            var inv = player.GetComponent<ThrowableInventory>();
            var points = player.GetComponent<PlayerPoints>();
            if (inv == null || points == null) return false;
            if (inv.IsFull(kind)) return false;
            return points.Points >= Cost;
        }

        public string GetPrompt(PlayerController player)
        {
            var inv = player.GetComponent<ThrowableInventory>();
            if (inv == null) return null;
            string name = ThrowablesConfig.DisplayName(kind);
            if (inv.IsFull(kind)) return $"{name} full";
            return $"Press F to buy {name} [Cost: {Cost}]";
        }

        public void Interact(PlayerController player)
        {
            if (!CanInteract(player)) return;
            var points = player.GetComponent<PlayerPoints>();
            if (!points.TrySpend(Cost)) return;
            player.GetComponent<ThrowableInventory>().Fill(kind);
            Purchases++;
        }
    }
}
