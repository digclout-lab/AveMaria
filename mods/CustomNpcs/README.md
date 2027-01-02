# CustomNpcs: Harmony mod for Rust

Armed NPCs at monuments, on roads, in random places and at points you choose. Does the job of plugins like BetterNPC, but is written from scratch and has its own settings. Works without uMod.

## Installation

In the panel, open the server, go to the **Plugins** tab and click **Upload .dll**. Or put `CustomNpcs.dll` into the `HarmonyMods` folder next to `RustDedicated.exe`, then restart the server or enter `harmony.load CustomNpcs` in the console.

NPCs appear when the server has finished building the paths they walk on. On a new map this can take several minutes.

## Commands

In the chat with `/` or in the server console. They need the `customnpcs.admin` permission: `perms.grant group admin customnpcs.admin`.

| Command | What it does |
|---|---|
| `customnpcs list` | groups and how many NPCs are alive |
| `customnpcs add group` | the group gets a new place where you stand |
| `customnpcs remove` | removes the nearest added place within 50 metres |
| `customnpcs respawn` | creates all NPCs again |
| `customnpcs clear` | removes all NPCs until `respawn` or a restart of the mod |
| `customnpcs spawn group` | one NPC of the group in front of you, it does not come back |

## Settings

Every group has a place (`Monuments`, `Roads`, `Random`, `Points`), number of NPCs, time until they come back, active hours of the game day (for example `20-6`), money for a kill (needs the Economics mod) and a message to everyone.

At first there are three groups: `guards` at gas stations and supermarkets, `patrol` on roads, `hunters` in random places.

### How an NPC looks

| Setting | Meaning |
|---|---|
| `Names`, `Health`, `Damage multiplier`, `Speed multiplier` | one of the names is picked for every NPC |
| `Sees players from, metres`, `Walks around its place within, metres` | attention and walking distance |
| `Clothes`, `Weapon` | item short names, for example `hoodie`, `smg.mp5` |
| `Kit from the Kits mod...` | name of a kit instead of clothes and weapon |
| `Keep the usual loot of the game`, `Extra loot` | what lies in the body: item, amount from and to, chance in percent, skin |

## Files

Everything is in `HarmonyConfig/CustomNpcs` next to `RustDedicated.exe`:

- `config.json`: settings;
- `data`: places added with the command. They are forgotten when the map changes;
- `lang`: your own texts.

After changing files by hand, turn the mod off and on again in the panel.

## For other mods

`IsCustomNpc(BaseEntity)`, `GetNpcGroup(BaseEntity)`, `SpawnNpc(string group, Vector3)`.

## Limits

- Patrols walk around their place, not along the road.
- Monuments are searched by the prefab name. Places with raised or underground floors may get no NPCs.

## Building

```powershell
mods\build.cmd "C:\path\to\server\RustDedicated_Data\Managed" CustomNpcs
```

## License

Written from scratch by the Rust Server Manager PRO project. [MIT license](LICENSE).
