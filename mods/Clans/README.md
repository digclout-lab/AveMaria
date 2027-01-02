# Clans: Harmony mod for Rust

Clans with tags, invites, roles, alliances and a clan chat. Works without uMod.

Based on the [Clans](https://umod.org/plugins/clans) 0.2.10 plugin for uMod (by k1lly0u, MIT license).

## Installation

In the panel, open the server, go to the **Plugins** tab and click **Upload .dll**. Or put `Clans.dll` into the `HarmonyMods` folder next to `RustDedicated.exe`, then restart the server or enter `harmony.load Clans` in the console.

If the server has the same plugin for uMod, remove it first: both would do the same work.

## Commands

| Command | What it does |
|---|---|
| `/clan` | about your clan |
| `/clan create TAG "description"` | create a clan |
| `/clan invite player`, `/clan withdraw player` | invite a player, take the invite back |
| `/clan accept TAG`, `/clan reject TAG` | answer an invite |
| `/clan promote player`, `/clan demote player`, `/clan kick player` | manage members |
| `/clan tagcolor ff0000`, `/clan tagcolor reset` | color of the tag, if the settings allow it |
| `/clan leave`, `/clan disband forever` | leave or delete the clan |
| `/ally invite TAG`, `/ally withdraw TAG`, `/ally accept TAG`, `/ally reject TAG`, `/ally revoke TAG` | alliances |
| `/c text`, `/a text` | write to the clan, to the clan and its allies |
| `/cinfo TAG` | about another clan |
| `/clanhelp` | help |

## Permissions

There are no permissions: every player can use clans.

## Files

The files are in the `HarmonyConfig/Clans` folder next to `RustDedicated.exe`:

- `config.json`: members (8), moderators (2), alliances (on, up to 2), tag length (2 to 5), deleting inactive clans (after 14 days), custom tag colors (off);
- `data/clan_data.json`: clans.

Tags in the chat are shown by the BetterChat mod.

To change texts, create `lang/en.json` in the same folder and add only the lines you want to change. After changing files by hand, turn the mod off and on again in the panel.

## Moving from uMod

When the mod starts for the first time (there is no `HarmonyConfig/Clans` folder yet), it copies `oxide/config/Clans.json`, `oxide/data/clan_data.json` (all clans), if they exist. Permissions, groups and changed texts are not copied.

## Differences from the uMod version

- `/clan kick`, `promote`, `demote` and `tagcolor` answer players without a clan instead of failing with an error. Otherwise the plugin code is unchanged; only the base under it is different.

## Building

```powershell
mods\build.cmd "C:\path\to\server\RustDedicated_Data\Managed" Clans
```

After major Rust updates, the mod may need to be rebuilt.

## License

MIT, see [LICENSE](LICENSE). Original plugin: k1lly0u. Harmony port: Rust Server Manager PRO project.
