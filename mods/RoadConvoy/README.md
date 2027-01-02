# RoadConvoy: Harmony mod for Rust

An event for the server: a Bradley and two cars drive along a road with a locked crate. Players stop the convoy, fight its guards and hack the crate. Does the job of plugins like Convoy, but is written from scratch and has its own settings. Works without uMod.

## Installation

In the panel, open the server, go to the **Plugins** tab and click **Upload .dll**. Or put `RoadConvoy.dll` into the `HarmonyMods` folder next to `RustDedicated.exe`, then restart the server or enter `harmony.load RoadConvoy` in the console.

## How it goes

1. The convoy starts by itself every 60 to 120 minutes when at least 3 players are online. It needs a road at least 500 metres long.
2. It drives to the end of the road, turns around and comes back. The map shows where it is.
3. When a player damages a vehicle, the convoy stops and the guards get out.
4. When the guards and the Bradley are dead, the crate can be hacked. Without a fight for 120 seconds, the guards go back and the convoy drives on.
5. The money for the victory (needs the Economics mod) is divided by the damage each player did.

The cars can not be destroyed, driven or looted. Moving vehicles do not damage players, buildings or cars.

## Commands

| Command | What it does |
|---|---|
| `/convoy` | where the convoy is, for everyone |
| `convoy.start`, `convoy.stop`, `convoy.status` | in the console, for server admins and players with the `roadconvoy.admin` permission |

## Files

Everything is in `HarmonyConfig/RoadConvoy` next to `RustDedicated.exe`:

- `config.json`: times, speed, vehicles in order with their guards, look of the guards, hack time, own loot, reward, map marker;
- `lang`: your own texts.

After changing files by hand, turn the mod off and on again in the panel.

If a vehicle floats above the road or sinks into it, change `Raise above the road, metres` for that vehicle. The hack time can not be longer than the game setting `hackablelockedcrate.requiredhackseconds`.

## For other mods

`IsConvoyEntity(BaseEntity)`, `IsConvoyActive()`; calls `OnConvoyStart(Vector3)`, `OnConvoyStop(Vector3, BasePlayer)`, `OnConvoyEnd(Vector3, bool won)`.

## Building

```powershell
mods\build.cmd "C:\path\to\server\RustDedicated_Data\Managed" RoadConvoy
```

## License

Written from scratch by the Rust Server Manager PRO project. [MIT license](LICENSE).
