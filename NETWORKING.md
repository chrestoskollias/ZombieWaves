# Online co-op: how it works

Two players, over the internet, joined with a 6-character code. No rented server: one player hosts.

| Decision | Choice |
| --- | --- |
| Packages | Netcode for GameObjects 3.3.1, Unity Transport 6.7.0, Multiplayer Services 2.4.1 (Sessions + Relay) |
| Topology | Client-hosted (listen server) over Unity Relay, trusted friends, max 2 players |
| Why | Small co-op game, no router setup, no server costs |

## Who decides what (one writer per value)

| Thing | Decided by | How the other PC gets it |
| --- | --- | --- |
| Zombies (movement, attacks, health, gore cuts), rounds, power-up drops | Host | Snapshots 15 times a second, reliable messages for spawn, animation and death |
| Doors, barricades, mystery box, who is on the .50 cal | Host | NetworkVariables on `NetWorld` |
| A player's movement, view, guns, ammo, health, points, perks | That player's own PC | `NetPlayer`: movement 30 times a second, a `PlayerCond` NetworkVariable for the rest |
| Bullets, knife, grenades, rockets, fire | The PC of the player who fired | Damage to a zombie is sent to the host. The other PC shows a copy that does no damage |

`Health.Forward` is the single place damage is redirected: a zombie on the guest's PC, or the other
player's body, never changes its own health, it passes the hit to whoever owns it.

## Rules for changing gameplay code

- Offline play must stay on the original code path. Started from the menu there is a NetworkManager that is not
  listening; pressing Play directly in Arena01 there is none. Test with `Online.Active`
  ("is there a session"), not "am I the host".
- The local player is always the Player placed in Arena01. The other player is a second copy of the same prefab
  set up by `NetPuppet` (no input, camera or HUD), driven from the network.
- World objects are found by their order in a list sorted by name, so names in Arena01 must be unique per kind.
- Never call `NetworkManager.StartHost/StartClient`: the session starts and stops it.
