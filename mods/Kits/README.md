# Kits: Harmony mod for Rust

Item kits for Rust players. Works without uMod. Based on the [Kits](https://umod.org/plugins/rust-kits) 4.4.10 plugin (by k1lly0u, MIT license).

## Installation

In the panel, open the server, go to the **Plugins** tab, click **Install from GitHub** and enter `digclout-lab/RustServerManagerPRO`: the panel will then watch for updates. Or download `Kits.dll` from the [latest release](../../../../releases/latest) and click **Upload .dll**. You do not need to restart the server.

If the server has the Kits plugin for uMod, disable it first: both use the `/kit` command. When the mod starts for the first time, it copies the kits, settings and counters of the uMod version.

## How to create a kit

1. Become the server owner: enter `ownerid <your SteamID>` in the console, then `server.writecfg`, and rejoin the server.
2. Put the items that should be in the kit into your inventory.
3. Type `/kit new` in the chat, enter a name, click **Copy items from my inventory**, then **Save**.

## Languages

The menu and messages are shown in the language the player has selected in the game. All game languages are supported, translated with DeepL. For Pirate English (en-PT), regular English is shown.

## Chat commands

| Command | What it does |
|---|---|
| `/kit` | open the kit menu |
| `/kit name` | claim a kit (put names with spaces in quotation marks) |
| `/kit new`, `/kit edit name`, `/kit delete name` | create, edit or delete a kit |
| `/kit list` | list the kits |
| `/kit give player name` | give a kit to a player |
| `/kit givenpc name` | give a kit to the NPC you are looking at |
| `/kit resetuses player name`, `/kit reset` | reset the counters of one player or of all players |
| `/kit autokit` | turn the kit after respawn on or off for yourself, if the settings allow it |

The panel console supports `kit list`, `kit give`, `kit delete`, `kit reset` and `kit resetuses`.

## Permissions

Server owners (`ownerid`) can manage kits right away. Other permissions are granted in the console. All Rust Server Manager PRO mods share the same permissions and groups:

```
perms.grant user 76561198000000000 kits.vip
perms.revoke user 76561198000000000 kits.vip
perms.usergroup add 76561198000000000 vip
perms.grant group vip kits.vip
perms.show
```

The `default` group applies to all players. The `kits.admin` permission allows managing kits. The old commands (`kits.grant`, `kits.revoke`, `kits.usergroup`, `kits.perms`) still work. Permissions from version 4.5 are moved to the shared list at the first start.

## Payment and buildings

- `Currency` in `config.json` can be `Scrap`, `Economics` or `ServerRewards`. The last two need the mod with that name.
- A kit can also place a building saved with the CopyPaste mod. If the building can not be placed, the player gets no kit and the money is returned.

## Files

The files are in the `HarmonyConfig/Kits` folder next to `RustDedicated.exe`:

- `config.json`: command, kits after respawn, cooldowns after a wipe, menu colors;
- `kits_data.json`: kits;
- `player_data.json`: player counters;

- `lang`: your own texts. Create a language file, for example `lang/en.json`, and add only the lines you want to change: `{ "UI.Title": "My kits" }`. The line names are in `mods/Kits/lang/en.json`.

After changing the files manually, turn the mod off and on again in the panel.

## Differences from the uMod version

- ServerRewards, Economics and CopyPaste work as Rust Server Manager PRO mods, not as uMod plugins.
- The menu does not open from HumanNPC on its own.
- Very old data (versions before 4.0) is not converted.
- The mod has its own permissions and groups; uMod groups are not read.
- Paid skins that the player does not own are replaced with default ones. The game checks this itself, so the PlayerDLCAPI plugin is not needed.

## Building

```powershell
mods\build.cmd "C:\path\to\server\RustDedicated_Data\Managed" Kits
```

After major Rust updates, the mod may need to be rebuilt.
