# Quick Smelt: Harmony mod for Rust

Faster furnaces, refineries, campfires and other ovens, with settings for every type of oven. Works without uMod.

Based on the [Quick Smelt](https://umod.org/plugins/quick-smelt) 5.1.5 plugin for uMod (by misticos, MIT license).

## Installation

In the panel, open the server, go to the **Plugins** tab and click **Upload .dll**. Or put `QuickSmelt.dll` into the `HarmonyMods` folder next to `RustDedicated.exe`, then restart the server or enter `harmony.load QuickSmelt` in the console.

If the server has the same plugin for uMod, remove it first: both would do the same work.

## Commands

There are no commands. Everything is set in `config.json`.

## Permissions

| Permission | What it allows |
|---|---|
| `quicksmelt.use` | the settings apply to ovens of this player |

The mod checks the owner of the oven or the player who turns it on. To speed up ovens for everybody, use `perms.grant group default quicksmelt.use` or set `Use Permission` to `false`.

Permissions are granted in the console and are shared by all Rust Server Manager PRO mods:

```
perms.grant user 76561198000000000 quicksmelt.use
perms.grant group admin quicksmelt.use
perms.show
```

The `default` group is all players, `admin` is the server owners (`ownerid`).

## Files

The files are in the `HarmonyConfig/QuickSmelt` folder next to `RustDedicated.exe`:

- `config.json`: speed, fuel use, output multipliers, allowed and forbidden items, smelting frequency.

**All multipliers are 1 at first, so nothing changes until you edit them.** The key `global` applies to all ovens; the short prefab name of an oven sets a value only for that type.

To change texts, create `lang/en.json` in the same folder and add only the lines you want to change. After changing files by hand, turn the mod off and on again in the panel.

## Moving from uMod

When the mod starts for the first time (there is no `HarmonyConfig/QuickSmelt` folder yet), it copies `oxide/config/QuickSmelt.json`, `oxide/data/QuickSmelt.json` and the `oxide/data/QuickSmelt` folder, if they exist. Permissions, groups and changed texts are not copied.

## Differences from the uMod version

- One line is changed to match the current version of the game.

## Building

```powershell
mods\build.cmd "C:\path\to\server\RustDedicated_Data\Managed" QuickSmelt
```

After major Rust updates, the mod may need to be rebuilt.

## License

MIT, see [LICENSE](LICENSE). Original plugin: misticos. Harmony port: Rust Server Manager PRO project.
