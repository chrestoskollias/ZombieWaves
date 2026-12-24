#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Text;
using Unity.Netcode;
using UnityEngine;
using ZombieWaves.Combat;
using ZombieWaves.Input;
using ZombieWaves.Interaction;
using ZombieWaves.Level;
using ZombieWaves.Player;
using ZombieWaves.PowerUps;
using ZombieWaves.Rounds;
using ZombieWaves.Weapons;
using ZombieWaves.Zombies;

namespace ZombieWaves.Net
{
    /// <summary>
    /// Testing only (not in release builds): lets a second copy of the game be driven from a folder.
    /// Started with "-agent folder": runs the lines of cmd.txt in that folder and writes state.txt twice a second.
    /// </summary>
    public class NetTestAgent : MonoBehaviour
    {
        private string dir;
        private float nextDump;
        private bool running;
        private readonly StringBuilder log = new StringBuilder();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            string d = OnlineSession.Argument("-agent");
            if (d == null || Application.isEditor) return;
            var go = new GameObject("NetTestAgent");
            DontDestroyOnLoad(go);
            go.AddComponent<NetTestAgent>().dir = d;
            Application.logMessageReceived += (m, s, t) =>
            {
                if (t == LogType.Error || t == LogType.Exception || t == LogType.Assert) File.AppendAllText(Path.Combine(d, "errors.txt"), t + ": " + m + "\n" + s + "\n");
            };
        }

        private void Update()
        {
            if (dir == null) return;
            try
            {
                string cmd = Path.Combine(dir, "cmd.txt");
                if (!running && File.Exists(cmd))
                {
                    var lines = File.ReadAllLines(cmd);
                    File.Delete(cmd);
                    StartCoroutine(Run(lines));
                }
                if (Time.unscaledTime >= nextDump)
                {
                    nextDump = Time.unscaledTime + 0.5f;
                    File.WriteAllText(Path.Combine(dir, "state.txt"), Dump() + "agent running=" + running + "\n" + log);
                }
            }
            catch (IOException) { }
        }

        private IEnumerator Run(string[] lines)
        {
            running = true;
            log.Clear();
            foreach (var l in lines)
            {
                if (string.IsNullOrWhiteSpace(l)) continue;
                IEnumerator e = null;
                try { e = Do(l.Trim()); } catch (Exception ex) { log.AppendLine("FAILED " + l + ": " + ex.Message); }
                if (e != null) yield return StartCoroutine(e);
                log.AppendLine("did " + l);
            }
            running = false;
        }

        public static PlayerController Me
        {
            get { foreach (var p in PlayerHealth.All) if (p != null && !p.Remote) return p.GetComponent<PlayerController>(); return null; }
        }

        private static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);

        /// <summary>One command. Also used from the editor, so both copies are driven the same way.</summary>
        public static IEnumerator Do(string line)
        {
            var a = line.Split(' ');
            var me = Me;
            var idle = new PlayerInputFrame { SelectSlot = -1 };
            switch (a[0])
            {
                case "host": _ = OnlineSession.Instance.Host(); break;
                case "join": _ = OnlineSession.Instance.Join(a[1]); break;
                case "start": OnlineSession.Instance.StartGame(); break;
                case "alone": OnlineSession.Instance.PlayAlone(); break;
                case "leave": OnlineSession.Instance.Leave(); break;
                case "quit": Application.Quit(); break;
                case "wait": yield return new WaitForSeconds(F(a[1])); break;
                case "warp":
                    me.Motor.Teleport(new Vector3(F(a[1]), F(a[2]), F(a[3])), Quaternion.Euler(0f, F(a[4]), 0f));
                    me.Look.SetLookRotation(F(a[4]), a.Length > 5 ? F(a[5]) : 0f);
                    break;
                case "look": me.Look.SetLookRotation(F(a[1]), F(a[2])); break;
                case "points": me.GetComponent<PlayerPoints>().Add(int.Parse(a[1]), "test"); break;
                case "hurt": me.GetComponent<Health>().TakeDamage(new DamageInfo(F(a[1]), me.transform.position, Vector3.forward, null, "debug")); break;
                case "revive": me.GetComponent<PlayerHealth>().Revive(); break;
                case "god": { float hp = F(a[1]); me.GetComponent<Health>().SetMax(hp, true); break; }
                case "give": me.GetComponent<WeaponInventory>().Give(Array.Find(Resources.FindObjectsOfTypeAll<WeaponDefinition>(), w => w.name == a[1])); break;
                case "slot": yield return Hold(me, new PlayerInputFrame { SelectSlot = int.Parse(a[1]) }, 0f); break;
                case "throwables": me.GetComponent<ThrowableInventory>().Set((ThrowableKind)int.Parse(a[1]), 4, 3); break;
                case "use": // straight at an object by name, as if looking at it and pressing F
                {
                    var go = GameObject.Find(a[1]);
                    var it = go != null ? go.GetComponent<IInteractable>() : null;
                    if (it == null) throw new Exception("nothing to use called " + a[1]);
                    if (!NetWorld.Intercept(it, me)) it.Interact(me);
                    break;
                }
                case "hold": // hold <keys joined by +> <seconds>
                {
                    var f = idle;
                    foreach (var k in a[1].Split('+'))
                        switch (k)
                        {
                            case "fire": f.FireHeld = f.FirePressed = true; break;
                            case "aim": f.AimHeld = true; break;
                            case "reload": f.ReloadPressed = true; break;
                            case "interact": f.InteractHeld = f.InteractPressed = true; break;
                            case "sprint": f.SprintHeld = true; break;
                            case "crouch": f.CrouchPressed = true; break;
                            case "prone": f.PronePressed = true; break;
                            case "knife": f.MeleePressed = true; break;
                            case "lethal": f.LethalPressed = f.LethalHeld = true; break;
                            case "tactical": f.TacticalPressed = f.TacticalHeld = true; break;
                            case "jump": f.JumpPressed = true; break;
                            case "forward": f.Move.y = 1f; break;
                            case "back": f.Move.y = -1f; break;
                            case "left": f.Move.x = -1f; break;
                            case "right": f.Move.x = 1f; break;
                        }
                    yield return Hold(me, f, F(a[2]));
                    break;
                }
                case "aimz": // look at the nearest living zombie's chest (or head)
                {
                    ZombieController best = null; float bd = float.MaxValue;
                    foreach (var z in FindObjectsByType<ZombieController>(FindObjectsInactive.Exclude))
                    {
                        if (z.IsDead) continue;
                        float d = (z.transform.position - me.transform.position).sqrMagnitude;
                        if (d < bd) { bd = d; best = z; }
                    }
                    if (best == null) throw new Exception("no zombie");
                    var bone = best.Animator.GetBoneTransform(a.Length > 1 ? HumanBodyBones.Head : HumanBodyBones.Chest).position;
                    Vector3 v = bone - me.Look.CameraPivot.position;
                    me.Look.SetLookRotation(Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg, -Mathf.Asin(v.normalized.y) * Mathf.Rad2Deg);
                    break;
                }
                case "stoprounds": FindAnyObjectByType<RoundManager>().StopRounds(); break;
                case "round": FindAnyObjectByType<RoundManager>().SkipToRound(int.Parse(a[1])); break;
                case "restart": if (Online.IsGuest) NetWorld.AskRestart(); else FindAnyObjectByType<RoundManager>().Restart(); break;
                case "spawn": // spawn <type> <x> <y> <z>
                {
                    var sp = FindAnyObjectByType<ZombieSpawner>();
                    sp.Spawn(sp.FindType(a[1]), new Vector3(F(a[2]), F(a[3]), F(a[4])), Quaternion.identity);
                    break;
                }
                case "drop": FindAnyObjectByType<PowerUpManager>().Drop((PowerUpType)int.Parse(a[1]), new Vector3(F(a[2]), F(a[3]), F(a[4]))); break;
                case "third": me.GetComponent<PlayerDebugKeys>().SetThirdPerson(a[1] == "1"); break;
                case "pause": me.SetPaused(a[1] == "1"); break;
                case "shot": ScreenCapture.CaptureScreenshot(a[1]); yield return new WaitForSeconds(0.3f); break;
                default: throw new Exception("unknown command " + a[0]);
            }
        }

        /// <summary>Presses for the first frame, keeps holding for the time, then lets go of everything.</summary>
        private static IEnumerator Hold(PlayerController me, PlayerInputFrame f, float seconds)
        {
            me.ExternalInput = f;
            yield return null;
            f.FirePressed = f.ReloadPressed = f.InteractPressed = f.CrouchPressed = f.PronePressed = f.MeleePressed = f.LethalPressed = f.TacticalPressed = f.JumpPressed = false;
            f.SelectSlot = -1;
            float until = Time.time + seconds;
            while (Time.time < until) { me.ExternalInput = f; yield return null; }
            me.ExternalInput = new PlayerInputFrame { SelectSlot = -1 };
        }

        /// <summary>What this copy of the game believes, as text, to compare with the other copy's.</summary>
        public static string Dump()
        {
            var s = new StringBuilder();
            var c = CultureInfo.InvariantCulture;
            var os = OnlineSession.Instance;
            s.AppendLine($"scene={UnityEngine.SceneManagement.SceneManager.GetActiveScene().name} online={Online.Active} guest={Online.IsGuest} code={(os != null ? os.Code : null)} busy={(os != null && os.Busy)} players={(os != null ? os.PlayerCount : 0)} msg='{(os != null ? os.Message : "")}' rtt={Rtt()}");
            foreach (var p in PlayerHealth.All)
            {
                if (p == null) continue;
                var pc = p.GetComponent<PlayerController>(); var w = p.GetComponent<WeaponController>(); var pts = p.GetComponent<PlayerPoints>();
                var pos = p.transform.position;
                s.AppendLine(string.Format(c, "player {0} remote={1} pos={2:F2},{3:F2},{4:F2} yaw={5:F0} pitch={6:F0} stance={7} life={8} hp={9:F0}/{10:F0} pts={11} kills={12} gun={13} mag={14} aim={15:F1} reload={16} melee={17} throw={18} reviving={19} mounted={20} bleed={21:F1} body={22} vel={23:F1}",
                    p.name, p.Remote, pos.x, pos.y, pos.z, p.transform.eulerAngles.y, pc.Look.Pitch, pc.Motor.Stance, p.State, p.Health.Current, p.Health.Max, pts.Points, pts.Kills,
                    w.Current != null ? w.Current.Definition.name : "-", w.Current != null ? w.Current.AmmoInMagazine : 0, w.AimAmount, w.IsReloading, p.GetComponent<MeleeController>().IsAttacking,
                    p.GetComponent<ThrowController>().IsThrowing, p.GetComponent<PlayerReviveState>().IsReviving, w.Mounted != null, p.BleedOutRemaining, p.GetComponent<PlayerBodyAnimator>().State, pc.Motor.HorizontalSpeed));
            }
            var world = NetWorld.Instance;
            var rm = FindAnyObjectByType<RoundManager>();
            if (rm != null) s.AppendLine(string.Format(c, "round={0} phase={1} left={2}/{3} time={4:F1} killed={5}", rm.Round, rm.CurrentPhase, rm.ZombiesLeft, rm.ZombiesThisRound, rm.PhaseTimeLeft, rm.Spawner.TotalKilled));
            if (world != null)
                foreach (var kv in world.Zombies)
                    if (kv.Value != null) s.AppendLine(string.Format(c, "zombie {0} {1} pos={2:F2},{3:F2},{4:F2} state={5} anim={6}", kv.Key, kv.Value.Definition.zombieId, kv.Value.transform.position.x, kv.Value.transform.position.y, kv.Value.transform.position.z, kv.Value.CurrentState, AnimName(kv.Value.Animator)));
            foreach (var d in BuyableDoor.All) s.Append(d.name + "=" + d.IsOpen + " ");
            if (rm != null) foreach (var b in rm.Spawner.Barricades) s.Append(b.name + "=" + b.BoardMask + " ");
            s.AppendLine();
            foreach (var b in MysteryBox.All) s.AppendLine($"box {b.State} owner={(b.Owner != null ? b.Owner.name : "-")} result={(b.Result != null ? b.Result.name : "-")}");
            foreach (var g in MountedGun.All) s.AppendLine($"gun operator={(g.Operator != null ? g.Operator.name : "-")} ammo={g.Ammo.AmmoInMagazine}/{g.Ammo.ReserveAmmo}");
            var pu = FindAnyObjectByType<PowerUpManager>();
            if (pu != null)
            {
                s.Append(string.Format(c, "powerups double={0:F0} kill={1:F0} pickups=", pu.DoublePointsLeft, pu.InstantKillLeft));
                foreach (var p in pu.Pickups) if (p != null) s.Append(p.Type + " ");
                s.AppendLine();
            }
            return s.ToString();
        }

        private static ulong Rtt()
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsListening) return 0;
            if (!nm.IsServer) return nm.NetworkConfig.NetworkTransport.GetCurrentRtt(NetworkManager.ServerClientId);
            foreach (var id in nm.ConnectedClientsIds) if (id != NetworkManager.ServerClientId) return nm.NetworkConfig.NetworkTransport.GetCurrentRtt(id);
            return 0;
        }

        private static string AnimName(Animator a)
        {
            if (a == null) return "-";
            var st = a.GetCurrentAnimatorStateInfo(0);
            foreach (var n in new[] { "Locomotion", "Attack", "Tear", "Hit", "Death", "Vault" }) if (st.IsName(n)) return n;
            return "?";
        }
    }
}
#endif
