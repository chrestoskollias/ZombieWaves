using UnityEngine;

namespace ZombieWaves.Level
{
    /// <summary>
    /// Marks a place where a player or a zombie can appear.
    /// Zombie spawn points belong to an area; the wave system (a later phase)
    /// only uses points whose area the players have opened.
    /// </summary>
    public class SpawnPoint : MonoBehaviour
    {
        public enum SpawnKind { Zombie, Player }

        public SpawnKind kind = SpawnKind.Zombie;
        [Tooltip("Area this point feeds, e.g. StartRoom, Room2, Street, Square.")]
        public string area = "StartRoom";

        private void OnDrawGizmos()
        {
            Gizmos.color = kind == SpawnKind.Zombie ? new Color(0.9f, 0.2f, 0.2f, 0.8f) : new Color(0.2f, 0.6f, 1f, 0.8f);
            Gizmos.DrawWireSphere(transform.position + Vector3.up * 0.9f, 0.5f);
            Gizmos.DrawLine(transform.position, transform.position + Vector3.up * 1.8f);
            Gizmos.DrawLine(transform.position + Vector3.up * 0.9f, transform.position + Vector3.up * 0.9f + transform.forward);
        }
    }
}
