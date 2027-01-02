# GUIShop: Harmony mod for Rust

A shop menu where players buy and sell items, vehicles, kits and commands. Works without uMod.

Based on the [GUIShop](https://umod.org/plugins/gui-shop) 2.4.50 plugin for uMod (by Khan; originally by Reneb and Nogrod, later Default, MIT license).

## Installation

In the panel, open the server, go to the **Plugins** tab and click **Upload .dll**. Or put `GUIShop.dll` into the `HarmonyMods` folder next to `RustDedicated.exe`, then restart the server or enter `harmony.load GUIShop` in the console.

If the server has the same plugin for uMod, remove it first: both would do the same work.

## Commands

| Command | What it does |
|---|---|
| `/shop` | open the shop |
| `/shopgui` | show or hide the shop button on the screen |
| `/cleardata`, `/update`, `/updateold`, `/resetconditions` | for admins: clear the menu settings of players, fill in missing item conditions, remove old image links, reset item conditions |
| `limits.clear`, `transactions.clear` | game console of an admin: reset limits, reset cooldowns |
| `guishop.reset` | console: **replace the whole config with the default one** |

After `/update`, `/updateold` and `/resetconditions` turn the mod off and on in the panel or enter `harmony.load GUIShop`.

## Permissions

| Permission | What it allows |
|---|---|
| `guishop.use` | use the shop. Needed by everybody: `perms.grant group default guishop.use` |
| `guishop.button` | the shop button on the screen |
| `guishop.color` | change the colors of the menu |
| `guishop.blockbypass` | use the shop where the player can not build |
| `guishop.admin` | commands for admins |

A category can have its own permission: a value `vip` in the config means `guishop.vip`.

Permissions are granted in the console and are shared by all Rust Server Manager PRO mods:

```
perms.grant user 76561198000000000 guishop.admin
perms.grant group admin guishop.admin
perms.show
```

The `default` group is all players, `admin` is the server owners (`ownerid`).

## Files

The files are in the `HarmonyConfig/GUIShop` folder next to `RustDedicated.exe`:

- `config.json`: categories, items, prices, currency and the look of the menu. The currency is Economics; ServerRewards or an item can be chosen instead;
- `data/GUIShop`: purchases, limits, cooldowns and settings of players.

The shop needs the mod of its currency. After a start, it opens only when its images are downloaded.

To change texts, create `lang/en.json` in the same folder and add only the lines you want to change. After changing files by hand, turn the mod off and on again in the panel.

## Moving from uMod

When the mod starts for the first time (there is no `HarmonyConfig/GUIShop` folder yet), it copies `oxide/config/GUIShop.json`, `oxide/data/GUIShop.json` and the `oxide/data/GUIShop` folder, if they exist. Permissions, groups and changed texts are not copied.

## Differences from the uMod version

- Permissions of groups are read in a different way, because uMod is not there.
- Names of items are not translated: this needs LangAPI.
- Images of the menu are loaded by the mod itself; the ImageLibrary plugin is not needed.

## Building

```powershell
mods\build.cmd "C:\path\to\server\RustDedicated_Data\Managed" GUIShop
```

After major Rust updates, the mod may need to be rebuilt.

## License

MIT, see [LICENSE](LICENSE). Original plugin: Khan; originally by Reneb and Nogrod, later Default. Harmony port: Rust Server Manager PRO project.
