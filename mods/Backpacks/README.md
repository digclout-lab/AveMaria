# Backpacks: Harmony mod for Rust

A backpack for every player, with pages, automatic gathering of items and different sizes. Works without uMod.

Based on the [Backpacks](https://umod.org/plugins/backpacks) 3.17.10 plugin for uMod (by WhiteThunder, MIT license).

## Installation

In the panel, open the server, go to the **Plugins** tab and click **Upload .dll**. Or put `Backpacks.dll` into the `HarmonyMods` folder next to `RustDedicated.exe`, then restart the server or enter `harmony.load Backpacks` in the console.

If the server has the same plugin for uMod, remove it first: both would do the same work.

## Commands

| Command | What it does |
|---|---|
| `/backpack` | open your backpack |
| `/backpackgui` | show or hide the backpack button |
| `/viewbackpack player` | open the backpack of another player |
| `backpack.open`, `backpack.next`, `backpack.previous` | game console: open, next page, previous page; can be bound to a key |
| `backpack.fetch wood 1000` | game console: take items from the backpack |
| `backpack.setgathermode mode page` | game console: gathering mode of a page |
| `backpack.addsize player 6`, `backpack.setsize player 12` | change the size of a backpack |
| `backpack.erase id`, `backpack.wipeall` | server console only: delete one backpack, delete all |

## Permissions

| Permission | What it allows |
|---|---|
| `backpacks.use` | have a backpack. Needed by everybody: `perms.grant group default backpacks.use` |
| `backpacks.gui` | the backpack button |
| `backpacks.size.12` | size of the backpack: 6, 12, 18, 24, 30, 36, 42, 48, 96 or 144 |
| `backpacks.fetch` | `backpack.fetch` |
| `backpacks.gather` | gather items into the backpack |
| `backpacks.retrieve` | use items from the backpack for building and crafting |
| `backpacks.keepondeath` | keep the backpack after death |
| `backpacks.nofoodspoiling` | food does not spoil |
| `backpacks.admin` | everything for admins; parts: `.view`, `.edit`, `.resize`, `.debug`, `.protected` |

The settings also add permissions for item rules (`backpacks.restrictions.<name>`), for keeping items after a wipe (`backpacks.keeponwipe.<name>`) and for growing backpacks (`backpacks.size.profile.<name>`).

Permissions are granted in the console and are shared by all Rust Server Manager PRO mods:

```
perms.grant user 76561198000000000 backpacks.admin
perms.grant group admin backpacks.admin
perms.show
```

The `default` group is all players, `admin` is the server owners (`ownerid`).

## Files

The files are in the `HarmonyConfig/Backpacks` folder next to `RustDedicated.exe`:

- `config.json`: default size (6), slots per page (48), drop on death (on), despawn time and rules for items;
- `data/Backpacks`: one file per player;
- `data/Backpacks.json`: buttons and preferences of players;
- `data/BackpacksCapacity.json`: sizes changed with commands.

To change texts, create `lang/en.json` in the same folder and add only the lines you want to change. After changing files by hand, turn the mod off and on again in the panel.

## Moving from uMod

When the mod starts for the first time (there is no `HarmonyConfig/Backpacks` folder yet), it copies `oxide/config/Backpacks.json`, `oxide/data/Backpacks.json` and the `oxide/data/Backpacks` folder, if they exist. Permissions, groups and changed texts are not copied.

Sizes changed with `backpack.addsize` or `backpack.setsize` (`BackpacksCapacity.json`) are imported too.

## Differences from the uMod version

- An open backpack stays visible while the player moves thanks to a patch of the mod itself, not a uMod hook.

## Building

```powershell
mods\build.cmd "C:\path\to\server\RustDedicated_Data\Managed" Backpacks
```

After major Rust updates, the mod may need to be rebuilt.

## License

MIT, see [LICENSE](LICENSE). Original plugin: WhiteThunder. Harmony port: Rust Server Manager PRO project.
