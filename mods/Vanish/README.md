# Vanish: Harmony mod for Rust

Lets admins become invisible to players and NPCs. Works without uMod.

Based on the [Vanish](https://umod.org/plugins/vanish) 2.1.6 plugin for uMod (by Whispers88, MIT license).

## Installation

In the panel, open the server, go to the **Plugins** tab and click **Upload .dll**. Or put `Vanish.dll` into the `HarmonyMods` folder next to `RustDedicated.exe`, then restart the server or enter `harmony.load Vanish` in the console.

If the server has the same plugin for uMod, remove it first: both would do the same work.

## Commands

| Command | What it does |
|---|---|
| `/vanish` | become invisible or visible; `/vanish true` and `/vanish false` also work |
| `/invspy player` | open the inventory of a player; without a name, of the player you are looking at |
| `/inv player` | the same as `/invspy` |
| `invis` | console: the same as `/vanish` |

## Permissions

| Permission | What it allows |
|---|---|
| `vanish.allow` | use `/vanish` |
| `vanish.unlock` | open locks while invisible |
| `vanish.damage` | deal damage while invisible |
| `vanish.permanent` | always invisible |
| `vanish.invviewer` | look into inventories |
| `vanish.teleport` | teleport while invisible: hold R and put a marker on the map |

Two settings mention `vanish.use`. It does not exist: the permission is `vanish.allow`.

Permissions are granted in the console and are shared by all Rust Server Manager PRO mods:

```
perms.grant user 76561198000000000 vanish.allow
perms.grant group admin vanish.allow
perms.show
```

The `default` group is all players, `admin` is the server owners (`ownerid`).

## Files

The files are in the `HarmonyConfig/Vanish` folder next to `RustDedicated.exe`:

- `config.json`: noclip together with vanish (on), sounds, messages, the icon on the screen, what happens on connect and disconnect;
- `data/VanishPlayers.json`: who was invisible.

To change texts, create `lang/en.json` in the same folder and add only the lines you want to change. After changing files by hand, turn the mod off and on again in the panel.

## Moving from uMod

When the mod starts for the first time (there is no `HarmonyConfig/Vanish` folder yet), it copies `oxide/config/Vanish.json`, `oxide/data/Vanish.json` and the `oxide/data/Vanish` folder, if they exist. Permissions, groups and changed texts are not copied.

`VanishPlayers.json` and the settings are imported.

## Differences from the uMod version

- The `debug.invis` console command is not replaced: the game now has its own command with this name. Use `invis`.

## Building

```powershell
mods\build.cmd "C:\path\to\server\RustDedicated_Data\Managed" Vanish
```

After major Rust updates, the mod may need to be rebuilt.

## License

MIT, see [LICENSE](LICENSE). Original plugin: Whispers88. Harmony port: Rust Server Manager PRO project.
