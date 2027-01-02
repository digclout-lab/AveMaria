# No Escape: Harmony mod for Rust

Blocks some actions during a raid or a fight: teleports, trade, building, kits and others. Works without uMod.

Based on the [No Escape](https://umod.org/plugins/no-escape) 2.1.37 plugin for uMod (by Calytic, MIT license).

## Installation

In the panel, open the server, go to the **Plugins** tab and click **Upload .dll**. Or put `NoEscape.dll` into the `HarmonyMods` folder next to `RustDedicated.exe`, then restart the server or enter `harmony.load NoEscape` in the console.

If the server has the same plugin for uMod, remove it first: both would do the same work.

## Commands

There are no commands.

## Permissions

**A player is only blocked if they have the permission for that action.** Without permissions the mod blocks nothing.

| Permission | What it does |
|---|---|
| `noescape.raid.<action>block` | the action is blocked during a raid |
| `noescape.combat.<action>block` | the action is blocked during a fight |
| `noescape.disable` | the player is never raid or combat blocked |

Actions: `remove`, `tp`, `bank`, `trade`, `recycle`, `shop`, `bgrade`, `build`, `repair`, `upgrade`, `vend`, `kit`, `assignbed`, `craft`, `mailbox`, `backpack`.

For example, no teleports during a raid for everybody: `perms.grant group default noescape.raid.tpblock`.

Permissions are granted in the console and are shared by all Rust Server Manager PRO mods:

```
perms.grant user 76561198000000000 noescape.disable
perms.grant group admin noescape.disable
perms.show
```

The `default` group is all players, `admin` is the server owners (`ownerid`).

## Files

The files are in the `HarmonyConfig/NoEscape` folder next to `RustDedicated.exe`:

- `config.json`: raid block (on, 300 seconds, 100 metres), combat block (off, 180 seconds), what starts a block, messages and the icon on the screen.

To change texts, create `lang/en.json` in the same folder and add only the lines you want to change. After changing files by hand, turn the mod off and on again in the panel.

## Moving from uMod

When the mod starts for the first time (there is no `HarmonyConfig/NoEscape` folder yet), it copies `oxide/config/NoEscape.json`, `oxide/data/NoEscape.json` and the `oxide/data/NoEscape` folder, if they exist. Permissions, groups and changed texts are not copied.

## Differences from the uMod version

- Two checks (vending machines and sleeping bags) follow the parameter order of the current game.
- Options that need ZoneManager, Friends, GUIAnnouncements or LustyMap do nothing: there are no such mods here. Clan options need the Clans mod.

## Building

```powershell
mods\build.cmd "C:\path\to\server\RustDedicated_Data\Managed" NoEscape
```

After major Rust updates, the mod may need to be rebuilt.

## License

MIT, see [LICENSE](LICENSE). Original plugin: Calytic. Harmony port: Rust Server Manager PRO project.
