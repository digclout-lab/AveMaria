# Stack Size Controller: Harmony mod for Rust

Changes how many items fit into one stack: for all items, for a category or for one item. Works without uMod.

Based on the [Stack Size Controller](https://umod.org/plugins/stack-size-controller) 4.1.3 plugin for uMod (by AnExiledDev, patched by chrome, MIT license).

## Installation

In the panel, open the server, go to the **Plugins** tab and click **Upload .dll**. Or put `StackSizeController.dll` into the `HarmonyMods` folder next to `RustDedicated.exe`, then restart the server or enter `harmony.load StackSizeController` in the console.

If the server has the same plugin for uMod, remove it first: both would do the same work.

## Commands

The commands work in the chat with `/` and in the server console without it.

| Command | What it does |
|---|---|
| `stacksizecontroller.setstack wood 5000` | set the stack size of one item; `10x` instead of a number sets a multiplier |
| `stacksizecontroller.setstackcat Resources 5` | multiplier of a category |
| `stacksizecontroller.setallstacks 5` | the same multiplier for all categories |
| `stacksizecontroller.itemsearch wood` | find an item |
| `stacksizecontroller.listcategories` | list the categories |
| `stacksizecontroller.listcategoryitems Resources` | list the items of a category with their stack sizes |
| `stacksizecontroller.vd` | save the stack sizes of the game itself to a data file |

Multipliers in the commands are whole numbers. The multiplier of an item is stronger than the one of its category, and the category is stronger than the global one.

## Permissions

Every command needs the permission with the same name, for example `stacksizecontroller.setstack`. All at once: `perms.grant group admin stacksizecontroller.*`.

Permissions are granted in the console and are shared by all Rust Server Manager PRO mods:

```
perms.grant user 76561198000000000 stacksizecontroller.setstack
perms.grant group admin stacksizecontroller.setstack
perms.show
```

The `default` group is all players, `admin` is the server owners (`ownerid`).

## Files

The files are in the `HarmonyConfig/StackSizeController` folder next to `RustDedicated.exe`:

- `config.json`: all multipliers and sizes. Everything is 1 at first. `RevertStackSizesToVanillaOnUnload` returns the usual sizes when the mod is turned off (on);
- `data/StackSizeController_vanilla-defaults.json`: made by the `vd` command.

To change texts, create `lang/en.json` in the same folder and add only the lines you want to change. After changing files by hand, turn the mod off and on again in the panel.

## Moving from uMod

When the mod starts for the first time (there is no `HarmonyConfig/StackSizeController` folder yet), it copies `oxide/config/StackSizeController.json`, `oxide/data/StackSizeController.json` and the `oxide/data/StackSizeController` folder, if they exist. Permissions, groups and changed texts are not copied.

## Differences from the uMod version

- The usual stack sizes are read from the game itself. The original downloads the list from GitHub.
- The item search does not stop at items without a name.

## Building

```powershell
mods\build.cmd "C:\path\to\server\RustDedicated_Data\Managed" StackSizeController
```

After major Rust updates, the mod may need to be rebuilt.

## License

MIT, see [LICENSE](LICENSE). Original plugin: AnExiledDev, patched by chrome. Harmony port: Rust Server Manager PRO project.
