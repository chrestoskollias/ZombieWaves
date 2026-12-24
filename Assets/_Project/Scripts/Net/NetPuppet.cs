using UnityEngine;
using ZombieWaves.Interaction;
using ZombieWaves.Player;
using ZombieWaves.UI;
using ZombieWaves.Weapons;

namespace ZombieWaves.Net
{
    /// <summary>Builds the other player's body: the normal Player prefab without its input, camera, HUD and first-person hands.</summary>
    public static class NetPuppet
    {
        public static PlayerController Create(PlayerController prefab, string name, Vector3 position, UnityEngine.SceneManagement.Scene scene)
        {
            // made under a switched-off parent, so nothing wakes up before the local-only parts are gone
            var holder = new GameObject("~PuppetHolder");
            holder.SetActive(false);
            var pc = Object.Instantiate(prefab, position, Quaternion.identity, holder.transform);
            pc.name = name;
            Strip<PlayerHUD>(pc);
            Strip<PlayerDebugKeys>(pc);
            Strip<ThrowTrajectory>(pc);
            Strip<PlayerInteractor>(pc);
            Strip<ZombieWaves.Input.PlayerInputReader>(pc);
            pc.enabled = false; // the other PC runs their input, movement and guns
            foreach (var cam in pc.GetComponentsInChildren<Camera>(true)) cam.gameObject.SetActive(false);
            pc.GetComponent<PlayerBodyAnimator>().MakeRemote();
            pc.GetComponent<PlayerHealth>().MakeRemote();
            pc.GetComponent<WeaponController>().RemoteWeapon(null, false);

            pc.transform.SetParent(null, true);
            if (scene.IsValid()) UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(pc.gameObject, scene);
            Object.Destroy(holder);
            return pc;
        }

        private static void Strip<T>(Component root) where T : Component
        {
            var c = root.GetComponent<T>();
            if (c != null) Object.DestroyImmediate(c);
        }
    }
}
