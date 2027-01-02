# Teleports: Harmony mod for Rust

Homes, teleports to other players, places of the server and peaceful towns. Does the job of the NTeleportation plugin, but is written from scratch and has its own settings. Works without uMod.

## Installation

In the panel, open the server, go to the **Plugins** tab and click **Upload .dll**. Or put `Teleports.dll` into the `HarmonyMods` folder next to `RustDedicated.exe`, then restart the server or enter `harmony.load Teleports` in the console.

## Commands

| Command | What it does |
|---|---|
| `/sethome name`, `/home name`, `/homes`, `/delhome name` | save a home, go home, list homes, forget a home |
| `/tpr player`, `/tpa`, `/tpc` | ask to teleport to a player, accept, cancel |
| `/warp`, `/warp name` | list the places of the server, go to one |
| `/outpost`, `/bandit` | go to a town |
| `/tpb` | go back |
| `/tp player`, `/tp player player`, `/tp x y z` | for admins: teleport at once |
| `/setwarp name`, `/delwarp name` | for admins: save or delete a place |

## Permissions

| Permission | What it allows |
|---|---|
| `teleports.home` | homes |
| `teleports.tpr` | `/tpr`, `/tpa`, `/tpc` |
| `teleports.warp` | `/warp` |
| `teleports.town` | `/outpost`, `/bandit` |
| `teleports.back` | `/tpb` |
| `teleports.vip` | better limits: 5 homes, 5 seconds of waiting, 300 seconds cooldown, 10 times a day |
| `teleports.admin` | commands for admins |

Players can not teleport until you grant it, for example `perms.grant group default teleports.home`.

Permissions are granted in the console and are shared by all Rust Server Manager PRO mods:

```
perms.grant user 76561198000000000 teleports.admin
perms.grant group admin teleports.admin
perms.show
```

The `default` group is all players, `admin` is the server owners (`ownerid`).

## Files

The files are in the `HarmonyConfig/Teleports` folder next to `RustDedicated.exe`:

- `config.json`: limits for every kind of teleport. At first: 15 seconds of waiting, 600 seconds cooldown, 5 times a day, free, 2 homes;
- `data/Teleports.json`: homes, places and use counters.

By default, homes can be saved only on foundations and floors, damage cancels a teleport, players can not teleport from or to a place where they can not build, and hostile players can not go to towns. After a wipe, homes **and places of the server** are forgotten.

A price needs the Economics mod. Without it, teleports are free.

To change texts, create `lang/en.json` in the same folder and add only the lines you want to change. After changing files by hand, turn the mod off and on again in the panel.

## Differences from NTeleportation

- Homes and settings of NTeleportation are not imported.

## For developers

- `CanTeleport(player, target)` is called before a teleport; return a text to refuse;
- `GetHomes(ulong)` and `IsTeleporting(ulong)` can be called from other mods.

## Building

```powershell
mods\build.cmd "C:\path\to\server\RustDedicated_Data\Managed" Teleports
```

After major Rust updates, the mod may need to be rebuilt.

## License

Written from scratch by the Rust Server Manager PRO project. [MIT license](LICENSE).
