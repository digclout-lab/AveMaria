# Map Rules: Harmony mod for Rust

Sets how many monuments of each kind the game puts on a new procedural map. Written from scratch by the Rust Server Manager PRO project. Works without uMod.

The panel installs this mod itself when you choose your own numbers in the map builder (the **Map** tab), so you do not need to download it.

## How it works

The game reads its map settings from the file `world.configfile` (a path inside `server/<identity>`) or from `world.configstring`. The mod adds one more field to the same JSON:

```json
{
  "PrefabBlacklist": ["monument/swamp/"],
  "MonumentCounts": {
    "monument/harbor/harbor_": 4,
    "monument/roadside/supermarket_1": 6
  }
}
```

- The key is a part of the prefab path in lower case. If it fits several files (`harbor_1` and `harbor_2`), the number is for all of them together.
- The number is from 0 to 100. It is the maximum: if there is no place on the map, the game puts fewer. The result is in the server log, in the lines with `[MapRules]`.
- Kinds without a rule stay as in the game. So do the smallest map sizes: Launch Site and Giant Excavator Pit need a map of 3500 or bigger.
- The rules work only when the map is created. A map that already exists (`.map` file) does not change.
- The mod does nothing without `MonumentCounts`.

## Players

Players do not need the mod. The server gives them the finished map: as a file (`server.autouploadmap`, on by default) or as a list of monuments and roads (`server.leveltransfer`). The mod keeps the second way on, because otherwise the client would place the monuments itself.

## Building

```powershell
mods\build.cmd "C:\path\to\server\RustDedicated_Data\Managed" MapRules
```

Then copy `mods/bin/MapRules.dll` to `src/RustServerManager.Panel/MapRules.dll`: the panel carries it inside.

## License

[MIT license](LICENSE).
