# Gather Rates: Harmony mod for Rust

Sets how much players gather: with tools, from the ground, from plants, quarries, excavators and survey charges. Does the job of the GatherManager plugin, but is written from scratch and has its own commands and settings. Works without uMod.

## Installation

In the panel, open the server, go to the **Plugins** tab and click **Upload .dll**. Or put `GatherRates.dll` into the `HarmonyMods` folder next to `RustDedicated.exe`, then restart the server or enter `harmony.load GatherRates` in the console.

## Commands

| Command | Where | What it does |
|---|---|---|
| `/gather` | chat | show the rates |
| `gather.rate` | console | show the rates |
| `gather.rate tool * 3` | console | tools give three times more of everything |
| `gather.rate pickup wood 2` | console | twice as much wood from the ground |
| `gather.rate pickup wood default` | console | remove the rate of one item |

The sources are `tool`, `pickup`, `crop`, `quarry`, `excavator` and `survey`. `*` means all items. An item's own rate replaces the `*` rate.

## Permissions

| Permission | What it allows |
|---|---|
| `gatherrates.admin` | change rates from the game console (server admins can do it without the permission) |
| `gatherrates.vip` | bonus multiplier from `config.json`; it is 1 at first, so it gives nothing until you change it |

You can add more bonus permissions in `config.json`. If a player has several, the biggest one counts.

Permissions are granted in the console and are shared by all Rust Server Manager PRO mods:

```
perms.grant user 76561198000000000 gatherrates.admin
perms.grant group admin gatherrates.admin
perms.show
```

The `default` group is all players, `admin` is the server owners (`ownerid`).

## Files

The files are in the `HarmonyConfig/GatherRates` folder next to `RustDedicated.exe`:

- `config.json`: rates and bonuses. The commands save their changes here too.

To change texts, create `lang/en.json` in the same folder and add only the lines you want to change. After changing files by hand, turn the mod off and on again in the panel.

## Differences from GatherManager

- GatherManager settings are not imported.
- Fractions are given by chance: 1 item with the rate 1.5 is sometimes 1 and sometimes 2. The result is never less than 1.

## Building

```powershell
mods\build.cmd "C:\path\to\server\RustDedicated_Data\Managed" GatherRates
```

After major Rust updates, the mod may need to be rebuilt.

## License

Written from scratch by the Rust Server Manager PRO project. [MIT license](LICENSE).
