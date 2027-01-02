# Server Rewards: Harmony mod for Rust

A store with reward points (RP): items, kits and commands. Players can also sell items and exchange points for money. Works without uMod.

Based on the [Server Rewards](https://umod.org/plugins/server-rewards) 2.0.9 plugin for uMod (by k1lly0u, MIT license).

## Installation

In the panel, open the server, go to the **Plugins** tab and click **Upload .dll**. Or put `ServerRewards.dll` into the `HarmonyMods` folder next to `RustDedicated.exe`, then restart the server or enter `harmony.load ServerRewards` in the console.

If the server has the same plugin for uMod, remove it first: both would do the same work.

## Commands

| Command | What it does |
|---|---|
| `/s` | open the store; admins can also edit it there |
| `/rp add player 100` | give points |
| `/rp take player 100` | take points |
| `/rp clear player` | reset the points of a player |
| `/rp check player` | show the points of a player |
| `sr.sellable` | console: which items can be sold and for how much |
| `sr.convert` | console: convert the data of version 1 again |

`rp` works in the console too. `*` instead of a player means everybody.

## Permissions

| Permission | What it allows |
|---|---|
| `serverrewards.admin` | edit the store and points |

A product can have its own permission, which is set in the store editor.

Permissions are granted in the console and are shared by all Rust Server Manager PRO mods:

```
perms.grant user 76561198000000000 serverrewards.admin
perms.grant group admin serverrewards.admin
perms.show
```

The `default` group is all players, `admin` is the server owners (`ownerid`).

## Files

The files are in the `HarmonyConfig/ServerRewards` folder next to `RustDedicated.exe`:

- `config.json`: names of the commands, tabs of the store, exchange rate, colors;
- `data/ServerRewards`: points, products, prices and cooldowns.

The exchange tab needs the Economics mod, kits in the store need the Kits mod.

To change texts, create `lang/en.json` in the same folder and add only the lines you want to change. After changing files by hand, turn the mod off and on again in the panel.

## Moving from uMod

When the mod starts for the first time (there is no `HarmonyConfig/ServerRewards` folder yet), it copies `oxide/config/ServerRewards.json`, `oxide/data/ServerRewards.json` and the `oxide/data/ServerRewards` folder, if they exist. Permissions, groups and changed texts are not copied.

## Differences from the uMod version

- `/srnpc` and stores of NPCs need HumanNPC, points for time on the server need PlaytimeTracker. There are no such mods here.
- The check of paid skins needs PlayerDLCAPI, so it does not work. Do not sell paid skins: this is against the Rust rules for servers.
- Images of the menu are loaded by the mod itself; the ImageLibrary plugin is not needed.

## Building

```powershell
mods\build.cmd "C:\path\to\server\RustDedicated_Data\Managed" ServerRewards
```

After major Rust updates, the mod may need to be rebuilt.

## License

MIT, see [LICENSE](LICENSE). Original plugin: k1lly0u. Harmony port: Rust Server Manager PRO project.
