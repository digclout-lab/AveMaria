# ZombieHordes: Harmony mod for Rust

Groups of zombies walk over the map together. When one of them sees a player, the whole horde attacks. Does the job of plugins like ZombieHorde, but is written from scratch and has its own settings. Works without uMod.

## Installation

In the panel, open the server, go to the **Plugins** tab and click **Upload .dll**. Or put `ZombieHordes.dll` into the `HarmonyMods` folder next to `RustDedicated.exe`, then restart the server or enter `harmony.load ZombieHordes` in the console.

Hordes appear when the server has finished building the paths they walk on. On a new map this can take several minutes.

## Commands

In the chat: `/horde list`, `/horde spawn [size]`, `/horde clear`, `/horde respawn`. In the console: `horde.list`, `horde.spawn`, `horde.clear`, `horde.respawn`. They need the `zombiehordes.admin` permission: `perms.grant group admin zombiehordes.admin`.

- `spawn` works only in the game: the horde appears next to you and does not come back when it is killed.
- After `clear` the usual hordes come back after the normal delay.

## Settings

- number of hordes (5), size of a new horde (4 to 8) and the largest size (15);
- time until a new horde appears instead of a killed one (900 seconds);
- how far they walk and from what distance they attack together;
- hordes that meet join together; a new zombie appears where the horde killed someone;
- only at night;
- distance to safe zones, buildings and players when a horde appears;
- money for a killed zombie (needs the Economics mod);
- kinds of zombies and how often each is chosen. At first: `Zombie`, fast `Runner`, strong `Brute`.

Zombies do not attack sleeping players, admins in noclip, invisible admins (Vanish) and players in safe zones.

### How an NPC looks

| Setting | Meaning |
|---|---|
| `Names`, `Health`, `Damage multiplier`, `Speed multiplier` | one of the names is picked for every NPC |
| `Sees players from, metres` | attention. The walking distance has no effect here: the horde decides where to go |
| `Clothes`, `Weapon` | item short names, for example `hoodie`, `smg.mp5` |
| `Kit from the Kits mod...` | name of a kit instead of clothes and weapon |
| `Keep the usual loot of the game`, `Extra loot` | what lies in the body: item, amount from and to, chance in percent, skin |

## Files

Everything is in `HarmonyConfig/ZombieHordes` next to `RustDedicated.exe`:

- `config.json`: settings;
- `lang`: your own texts.

After changing files by hand, turn the mod off and on again in the panel.

## For other mods

`IsHordeZombie(BaseEntity)`, `GetHordeCount()`; calls `OnHordeSpawned(Vector3 place, int size)` and `OnHordeKilled(Vector3 place, BasePlayer killer)`.

## Building

```powershell
mods\build.cmd "C:\path\to\server\RustDedicated_Data\Managed" ZombieHordes
```

## License

Written from scratch by the Rust Server Manager PRO project. [MIT license](LICENSE).
