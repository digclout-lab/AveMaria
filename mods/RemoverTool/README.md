# Remover Tool: Harmony mod for Rust

Lets players remove their buildings and items, with a price and a refund. Works without uMod.

Based on the [Remover Tool](https://umod.org/plugins/remover-tool) 4.3.48 plugin for uMod (by Reneb, Fuji, Arainrr and Tryhard, MIT license).

## Installation

In the panel, open the server, go to the **Plugins** tab and click **Upload .dll**. Or put `RemoverTool.dll` into the `HarmonyMods` folder next to `RustDedicated.exe`, then restart the server or enter `harmony.load RemoverTool` in the console.

If the server has the same plugin for uMod, remove it first: both would do the same work.

## Commands

| Command | What it does |
|---|---|
| `/remove` | turn the tool on or off; `/remove 60` sets the time in seconds |
| `/remove admin` | remove anything |
| `/remove all` | remove everything connected at once |
| `/remove structure` | remove a building |
| `/remove external` | remove external walls |
| `/remove help` | help |
| `remove.toggle` | game console: the same as `/remove`, for a key bind |
| `remove.target normal player 60` | console: turn the tool on for a player; `disable` turns it off |
| `remove.allow true` | console: allow or forbid the tool for everybody |
| `remove.building price 60` | console: prices of building blocks in percent; also `refund`, `priceP`, `refundP` |
| `remove.playerentity all id` | console: remove everything of a player; also `building` and `cupboard` |

## Permissions

| Permission | What it allows |
|---|---|
| `removertool.normal` | `/remove`. Needed by everybody: `perms.grant group default removertool.normal` |
| `removertool.admin`, `removertool.all`, `removertool.structure`, `removertool.external` | the mode with the same name |
| `removertool.target` | `remove.target` |
| `removertool.override` | `remove.allow` |

You can add your own permissions with other limits in `config.json`.

Permissions are granted in the console and are shared by all Rust Server Manager PRO mods:

```
perms.grant user 76561198000000000 removertool.admin
perms.grant group admin removertool.admin
perms.show
```

The `default` group is all players, `admin` is the server owners (`ownerid`).

## Files

The files are in the `HarmonyConfig/RemoverTool` folder next to `RustDedicated.exe`:

- `config.json`: prices, refunds and limits. For `removertool.normal`: 300 seconds at most, 50 objects, 60 seconds cooldown, 3 metres. At first, a building block costs 60% of its resources and returns 40%; an item returns itself.

To change texts, create `lang/en.json` in the same folder and add only the lines you want to change. After changing files by hand, turn the mod off and on again in the panel.

## Moving from uMod

When the mod starts for the first time (there is no `HarmonyConfig/RemoverTool` folder yet), it copies `oxide/config/RemoverTool.json`, `oxide/data/RemoverTool.json` and the `oxide/data/RemoverTool` folder, if they exist. Permissions, groups and changed texts are not copied.

## Differences from the uMod version

- The plugin code is unchanged; only the base under it is different.
- Images of the menu are loaded by the mod itself; the ImageLibrary plugin is not needed.

## Building

```powershell
mods\build.cmd "C:\path\to\server\RustDedicated_Data\Managed" RemoverTool
```

After major Rust updates, the mod may need to be rebuilt.

## License

MIT, see [LICENSE](LICENSE). Original plugin: Reneb, Fuji, Arainrr and Tryhard. Harmony port: Rust Server Manager PRO project.
