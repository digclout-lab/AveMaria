# Raidable Bases: Harmony mod for Rust

Places bases with loot and NPC guards on the map. Players raid them for rewards. This is the free version of the plugin.

**Needs the CopyPaste mod and building files.** There are no buildings in this repository: put yours into `HarmonyConfig/CopyPaste/data/copypaste`.

Based on the Raidable Bases 3.2.8 plugin for uMod (by nivex, GPL-3 license).

## Installation

In the panel, open the server, go to the **Plugins** tab and click **Upload .dll**. Or put `RaidableBases.dll` into the `HarmonyMods` folder next to `RustDedicated.exe`, then restart the server or enter `harmony.load RaidableBases` in the console.

If the server has the same plugin for uMod, remove it first: both would do the same work.

## How to start

1. Install CopyPaste and RaidableBases.
2. Put the buildings into `HarmonyConfig/CopyPaste/data/copypaste`.
3. Add their names to the settings: `rb.config add name1 name2`.
4. Start one: `/rbe name1` in the chat, or `rbevent` in the console for a random one.
5. Turn on automatic bases: `rb.toggle maintained` (always keeps several bases) or `rb.toggle scheduled` (from time to time). Both are off at first.

## Commands

| Command | What it does |
|---|---|
| `/rb` | for players: the nearest bases, the next event and your wins |
| `/rb ladder`, `/rb lifetime` | the best raiders |
| `/rb invite player` | invite a player to your raid |
| `/rbe name` | start a base where you are looking |
| `/rbe despawn`, `/rbe despawnall` | remove the nearest base, all bases |
| `/rbe setowner player`, `/rbe clearowner` | change the owner of a raid |
| `rbevent`, `rbevent name` | start a base at a random place |
| `rb.config add`, `rb.config remove`, `rb.config list` | bases in the settings |
| `rb.toggle maintained`, `rb.toggle scheduled` | turn automatic bases on or off |
| `rb.populate all` | make a list of all items for the loot |
| `rb.reloadconfig`, `rb.reloadprofiles`, `rb.reloadtables` | read the files again after you change them |

## Permissions

| Permission | What it allows |
|---|---|
| `raidablebases.admin` | `/rbe` and `rbevent` |
| `raidablebases.config` | `rb.config`, `rb.populate` and `rb.toggle` |
| `raidablebases.setowner`, `raidablebases.clearowner` | the command with the same name |
| `raidablebases.mapteleport` | teleport with a map marker |
| `raidablebases.banned` | **forbids** raids to a player |

The source registers more of them; see `RegisterPermissions` in `RaidableBases.cs` or `perms.show` in the console.

Permissions are granted in the console and are shared by all Rust Server Manager PRO mods:

```
perms.grant user 76561198000000000 raidablebases.admin
perms.grant group admin raidablebases.admin
perms.show
```

The `default` group is all players, `admin` is the server owners (`ownerid`).

## Files

The files are in the `HarmonyConfig/RaidableBases` folder next to `RustDedicated.exe`:

- `config.json`: general settings, up to 3 automatic bases at a time;
- `data/RaidableBases/Profiles`: settings of every kind of base;
- `data/RaidableBases`: loot tables;
- `data/RaidableBases.json`: statistics.

To change texts, create `lang/en.json` in the same folder and add only the lines you want to change. After changing files by hand, turn the mod off and on again in the panel.

## Moving from uMod

When the mod starts for the first time (there is no `HarmonyConfig/RaidableBases` folder yet), it copies `oxide/config/RaidableBases.json`, `oxide/data/RaidableBases.json` and the `oxide/data/RaidableBases` folder, if they exist. Permissions, groups and changed texts are not copied.

Buildings are imported by the CopyPaste mod. Files of `SpawnsDatabase` are not imported.

## Differences from the uMod version

- The plugin code is unchanged; only the base under it is different.
- Options for mods that are not here, such as ZoneManager, Friends or SkillTree, do nothing.

## Building

```powershell
mods\build.cmd "C:\path\to\server\RustDedicated_Data\Managed" RaidableBases
```

After major Rust updates, the mod may need to be rebuilt.

## License

GPL-3, see [LICENSE](LICENSE). Original plugin: nivex. Harmony port: Rust Server Manager PRO project.
