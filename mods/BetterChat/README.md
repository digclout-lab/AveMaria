# Better Chat: Harmony mod for Rust

Titles, colors and text sizes in the chat for groups of players. Works without uMod.

Based on the [Better Chat](https://umod.org/plugins/better-chat) 5.2.15 plugin for uMod (by LaserHydra, MIT license).

## Installation

In the panel, open the server, go to the **Plugins** tab and click **Upload .dll**. Or put `BetterChat.dll` into the `HarmonyMods` folder next to `RustDedicated.exe`, then restart the server or enter `harmony.load BetterChat` in the console.

If the server has the same plugin for uMod, remove it first: both would do the same work.

## Commands

`/chat` in the chat, `chat` in the console.

| Command | What it does |
|---|---|
| `/chat group list` | list the groups |
| `/chat group add vip` | create a chat group |
| `/chat group remove vip` | delete it |
| `/chat group set vip TitleColor #ffaa00` | change one field of a group |
| `/chat user add player vip` | add a player to a group |
| `/chat user remove player vip` | remove a player from a group |

Fields: `Priority`, `Title`, `TitleColor`, `TitleSize`, `TitleHidden`, `TitleHiddenIfNotPrimary`, `UsernameColor`, `UsernameSize`, `MessageColor`, `MessageSize`, `ChatFormat`, `ConsoleFormat`.

Chat groups are the same groups as in `perms.group` and `perms.usergroup`.

## Permissions

| Permission | What it allows |
|---|---|
| `betterchat.admin` | use `/chat` |

Permissions are granted in the console and are shared by all Rust Server Manager PRO mods:

```
perms.grant user 76561198000000000 betterchat.admin
perms.grant group admin betterchat.admin
perms.show
```

The `default` group is all players, `admin` is the server owners (`ownerid`).

## Files

The files are in the `HarmonyConfig/BetterChat` folder next to `RustDedicated.exe`:

- `config.json`: number of titles shown (3), longest message (128 characters), order of the titles;
- `data/BetterChat.json`: chat groups.

To change texts, create `lang/en.json` in the same folder and add only the lines you want to change. After changing files by hand, turn the mod off and on again in the panel.

## Moving from uMod

When the mod starts for the first time (there is no `HarmonyConfig/BetterChat` folder yet), it copies `oxide/config/BetterChat.json`, `oxide/data/BetterChat.json` and the `oxide/data/BetterChat` folder, if they exist. Permissions, groups and changed texts are not copied.

## Differences from the uMod version

- The plugin code is unchanged; only the base under it is different.
- Members of uMod groups are not imported: add players to the groups again.

## Building

```powershell
mods\build.cmd "C:\path\to\server\RustDedicated_Data\Managed" BetterChat
```

After major Rust updates, the mod may need to be rebuilt.

## License

MIT, see [LICENSE](LICENSE). Original plugin: LaserHydra. Harmony port: Rust Server Manager PRO project.
