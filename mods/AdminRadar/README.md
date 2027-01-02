# Admin Radar: Harmony mod for Rust

Shows admins where players, loot, NPCs and other objects are, through walls. Works without uMod.

Based on the Admin Radar 5.4.4 plugin for uMod (by nivex, GPL-3 license).

## Installation

In the panel, open the server, go to the **Plugins** tab and click **Upload .dll**. Or put `AdminRadar.dll` into the `HarmonyMods` folder next to `RustDedicated.exe`, then restart the server or enter `harmony.load AdminRadar` in the console.

If the server has the same plugin for uMod, remove it first: both would do the same work.

## Commands

| Command | What it does |
|---|---|
| `/radar` | turn the radar on or off |
| `/radar 1 1000 box loot stash` | refresh every second, up to 1000 metres, only these filters |
| `/radar 0.5 400 all` | everything within 400 metres |
| `/radar f` | use the previous filters |
| `/radar ui` | show or hide the menu |
| `/radar move`, `/radar reset` | move the menu, return it to its place |
| `/radar online`, `/radar vision`, `/radar ext` | boxes of online players only, where players look, more about players |
| `/radar buildings`, `/radar drops`, `/radar find name`, `/radar findbyid id` | show buildings, dropped items, objects by name, objects of a player |
| `/radar list` | who is using the radar |
| `/radar help` | all filters |

## Permissions

Admins and moderators of the server can use the radar without a permission. If `config.json` has a list of Steam IDs, only the players on it can.

| Permission | What it allows |
|---|---|
| `adminradar.allowed` | use the radar |
| `adminradar.auto` | the radar turns on by itself when the admin wakes up |
| `adminradar.list` | `/radar list` |

Permissions are granted in the console and are shared by all Rust Server Manager PRO mods:

```
perms.grant user 76561198000000000 adminradar.allowed
perms.grant group admin adminradar.allowed
perms.show
```

The `default` group is all players, `admin` is the server owners (`ownerid`).

## Files

The files are in the `HarmonyConfig/AdminRadar` folder next to `RustDedicated.exe`:

- `config.json`: distance (500 metres), refresh time (5 seconds), turning off when inactive (300 seconds), limits of filters, colors and the command;
- `data/AdminRadar.json`: filters and menu position of every admin.

To change texts, create `lang/en.json` in the same folder and add only the lines you want to change. After changing files by hand, turn the mod off and on again in the panel.

## Moving from uMod

When the mod starts for the first time (there is no `HarmonyConfig/AdminRadar` folder yet), it copies `oxide/config/AdminRadar.json`, `oxide/data/AdminRadar.json` and the `oxide/data/AdminRadar` folder, if they exist. Permissions, groups and changed texts are not copied.

## Differences from the uMod version

- The plugin code is unchanged; only the base under it is different.

## Building

```powershell
mods\build.cmd "C:\path\to\server\RustDedicated_Data\Managed" AdminRadar
```

After major Rust updates, the mod may need to be rebuilt.

## License

GPL-3, see [LICENSE](LICENSE). Original plugin: nivex. Harmony port: Rust Server Manager PRO project.
