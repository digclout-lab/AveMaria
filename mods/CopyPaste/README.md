# Copy Paste: Harmony mod for Rust

Saves a building to a file and builds it again anywhere. The RaidableBases and Kits mods use it to place buildings. Works without uMod.

Based on the [Copy Paste](https://umod.org/plugins/copy-paste) 4.3.3 plugin for uMod (by misticos, MIT license).

## Installation

In the panel, open the server, go to the **Plugins** tab and click **Upload .dll**. Or put `CopyPaste.dll` into the `HarmonyMods` folder next to `RustDedicated.exe`, then restart the server or enter `harmony.load CopyPaste` in the console.

If the server has the same plugin for uMod, remove it first: both would do the same work.

## Commands

| Command | What it does |
|---|---|
| `/copy name` | save the building you are looking at |
| `/paste name` | build it where you are looking |
| `/pasteback name` | build it where it was copied |
| `/undo` | remove your last paste |
| `/copylist` | list the saved buildings |

Options go after the name in pairs, for example `/copy base radius 5 method building` or `/paste base height 2 auth true`. A command without a name shows all options.

## Permissions

`copypaste.copy`, `copypaste.paste`, `copypaste.pasteback`, `copypaste.undo`, `copypaste.list`: one for each command.

Permissions are granted in the console and are shared by all Rust Server Manager PRO mods:

```
perms.grant user 76561198000000000 copypaste.paste
perms.grant group admin copypaste.paste
perms.show
```

The `default` group is all players, `admin` is the server owners (`ownerid`).

## Files

The files are in the `HarmonyConfig/CopyPaste` folder next to `RustDedicated.exe`:

- `config.json`: default options, how many objects are copied or placed at once, forbidden prefabs;
- `data/copypaste`: buildings, one `.json` file each. Put buildings from other servers here. All mods read them from this folder.

To change texts, create `lang/en.json` in the same folder and add only the lines you want to change. After changing files by hand, turn the mod off and on again in the panel.

## Moving from uMod

When the mod starts for the first time (there is no `HarmonyConfig/CopyPaste` folder yet), it copies `oxide/config/CopyPaste.json`, `oxide/data/CopyPaste.json` and the `oxide/data/CopyPaste` folder, if they exist. Permissions, groups and changed texts are not copied.

## Differences from the uMod version

- Other mods can paste a building without a player.

## Building

```powershell
mods\build.cmd "C:\path\to\server\RustDedicated_Data\Managed" CopyPaste
```

After major Rust updates, the mod may need to be rebuilt.

## License

MIT, see [LICENSE](LICENSE). Original plugin: misticos. Harmony port: Rust Server Manager PRO project.

The original source also thanks Orange, UIP88, bsdinis, nivex, bmgjet, DezLife, Wulf and MediocratyItself.
