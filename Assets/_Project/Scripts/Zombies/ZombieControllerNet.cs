using System;
using System.Collections.Generic;
using UnityEngine;
using ZombieWaves.Combat;
using ZombieWaves.Level;
using ZombieWaves.Net;

namespace ZombieWaves.Zombies
{
    /// <summary>
    /// Online: the guest's copy of one of the host's zombies ("puppet"). It doesn't think, walk or bite:
    /// it follows the positions, animations and death the host sends. Its hits go to the host (Health.Forward).
    /// </summary>
    public partial class ZombieController
    {
        private const double PlaybackDelay = 0.12;

        private bool puppet, puppetClimbing;
        private float puppetSpeed;
        private Vector3 puppetLast;
        private readonly PoseBuffer poses = new PoseBuffer();
        private Hitbox[] hitboxes;

        public bool IsPuppet => puppet;
        /// <summary>Host: an animation started (zombie, state, fade), so it can be shown on the guest's PC.</summary>
        public event Action<ZombieController, int, float> AnimPlayed;
        /// <summary>Guest: a flashbang caught this copy, the host has to stun the real one.</summary>
        public event Action<ZombieController, float> StunForward;

        public static bool IsVaultAnim(int stateHash) => stateHash == VaultHash;

        /// <summary>The zombie's hitboxes in an order that is the same on both PCs.</summary>
        public Hitbox[] Hitboxes => hitboxes ??= GetComponentsInChildren<Hitbox>(true);
        public int HitboxIndex(Hitbox h) => h != null ? Array.IndexOf(Hitboxes, h) : -1;
        public Hitbox HitboxAt(int i) => i >= 0 && i < Hitboxes.Length ? Hitboxes[i] : null;

        public void InitPuppet(ZombieDefinition definition, ZombieSpawner owner, Vector3 position, Quaternion rotation, float moveSpeed)
        {
            puppet = true;
            puppetClimbing = false;
            puppetSpeed = 0f;
            puppetLast = position;
            poses.Clear();
            def = definition;
            spawner = owner;
            _ = Hitboxes;
            if (gore != null) gore.Clear();
            if (ragdoll != null) { ragdoll.ResetToRest(); ragdoll.SetSize(def.scale); }
            transform.SetPositionAndRotation(position, rotation);
            transform.localScale = Vector3.one * def.scale;
            health.SetMax(def.maxHealth, true);
            if (health.IsDead) health.Revive(1f);
            foreach (var c in colliders) if (c != null) c.enabled = true;
            agent.enabled = false;
            MoveSpeed = moveSpeed;
            barricade = null;
            Target = null;
            stunned = false;
            vaultStarted = false;
            if (climb != null) climb.End();
            if (animator != null)
            {
                animator.Rebind();
                animator.Update(0f);
                animator.SetFloat(GaitId, def.runs ? 1f : 0f);
                animator.Play(LocomotionHash, 0, UnityEngine.Random.value);
            }
            if (placeholderBody != null) placeholderBody.localRotation = placeholderRest;
            state = State.Chasing;
            stateTime = 0f;
        }

        public void PuppetPose(double time, Vector3 pos, float yaw) => poses.Add(time, pos, yaw, 0f, Vector3.zero);

        /// <summary>The host's zombie started an animation. Climbing in through a window is played out here, from the same spot.</summary>
        public void PuppetAnim(int stateHash, float fade, Barricade window, Vector3 pos, float yaw)
        {
            if (!puppet || IsDead) return;
            if (puppetClimbing) EndPuppetClimb();
            if (stateHash == VaultHash && window != null && ClimbAnimated)
            {
                transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
                climb.Begin(window.transform, window.ZombieAttackPoint.position.y, window.PlayerRepairPoint.position.y, transform);
                animator.SetFloat(ClimbRateId, 1f / Mathf.Max(0.1f, def.vaultTime));
                puppetClimbing = true;
                state = State.Vaulting;
                stateTime = 0f;
            }
            Play(stateHash, fade);
        }

        private void EndPuppetClimb()
        {
            puppetClimbing = false;
            if (climb != null) climb.End();
            state = State.Chasing;
            puppetLast = transform.position;
        }

        private void UpdatePuppet()
        {
            float dt = Time.deltaTime;
            if (puppetClimbing)
            {
                float u = Mathf.Clamp01(stateTime / def.vaultTime);
                climb.Progress = u;
                climb.RootPose(u, out var p, out var r);
                transform.SetPositionAndRotation(p, r);
                if (stateTime > def.vaultTime + 1f) EndPuppetClimb(); // the "back to walking" message got lost with the connection
            }
            else if (Online.Active && poses.Sample(Online.ReceiveTime - PlaybackDelay, out var pos, out float yaw, out _, out _))
            {
                transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
                Vector3 d = pos - puppetLast; d.y = 0f;
                puppetLast = pos;
                float speed = dt > 0f && d.sqrMagnitude < 4f ? d.magnitude / dt : 0f;
                puppetSpeed = Mathf.Lerp(puppetSpeed, speed, 1f - Mathf.Exp(-12f * dt));
            }
            UpdateAnimatorParams();
        }

        /// <summary>The host's zombie died: goes limp with the same killing blow and loses the same limbs.</summary>
        public void KillPuppet(DamageInfo info, float frameDamage, List<GoreCut> cuts)
        {
            if (!puppet || IsDead) return;
            if (puppetClimbing) EndPuppetClimb();
            health.RemoteSet(0f, health.Max, true);
            foreach (var c in colliders) if (c != null) c.enabled = false;
            state = State.Dead;
            stateTime = 0f;
            despawnAt = Time.time + despawnDelay;
            if (ragdoll != null && ragdoll.Activate(info, frameDamage))
            {
                if (gore != null) foreach (var c in cuts) gore.Apply(c, info);
            }
            else Play(DeathHash, 0.05f);
            if (spawner != null) spawner.CountPuppetKill();
        }
    }
}
