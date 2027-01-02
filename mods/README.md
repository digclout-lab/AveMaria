# Harmony mods for Rust servers

These mods do the work of popular uMod plugins, but do not need uMod: the game loads them itself. Every mod is one `.dll` file.

## Installation

In the panel, open the server, go to the **Plugins** tab, click **Install from GitHub**, enter `digclout-lab/RustServerManagerPRO` and choose a mod or click **Install all**. The panel will then watch for updates. Or download the `.dll` from the [latest release](../../../releases/latest) and put the file into the `HarmonyMods` folder next to `RustDedicated.exe`, then restart the server or enter `harmony.load <Mod>` in the console.

Do not use a mod together with the same uMod plugin.

## Mods

| Mod | What it does | Replaces | Original author | License |
|---|---|---|---|---|
| [AdminRadar](AdminRadar/README.md) | shows admins players, loot and other objects through walls | Admin Radar | nivex | GPL-3 |
| [Backpacks](Backpacks/README.md) | backpacks for players | Backpacks | WhiteThunder | MIT |
| [BetterChat](BetterChat/README.md) | titles and colors in the chat | Better Chat | LaserHydra | MIT |
| [Clans](Clans/README.md) | clans, alliances and clan chat | Clans | k1lly0u | MIT |
| [CopyPaste](CopyPaste/README.md) | saves buildings and builds them again | Copy Paste | misticos | MIT |
| [CustomNpcs](CustomNpcs/README.md) | armed NPCs at monuments, on roads and at chosen places | BetterNPC | from scratch, Rust Server Manager PRO | MIT |
| [Economics](Economics/README.md) | money for players | Economics | Wulf | MIT |
| [GatherRates](GatherRates/README.md) | how much players gather | GatherManager | from scratch, Rust Server Manager PRO | MIT |
| [GUIShop](GUIShop/README.md) | shop menu | GUIShop | Reneb, Nogrod, Default, Khan | MIT |
| [Kits](Kits/README.md) | item kits | Kits | k1lly0u | MIT |
| [MapRules](MapRules/README.md) | number of monuments on a new map; the panel installs it itself | none | from scratch, Rust Server Manager PRO | MIT |
| [NoEscape](NoEscape/README.md) | blocks actions during raids and fights | No Escape | Calytic | MIT |
| [QuickSmelt](QuickSmelt/README.md) | speed of furnaces and other ovens | Quick Smelt | misticos | MIT |
| [RaidableBases](RaidableBases/README.md) | bases with loot and guards to raid; needs CopyPaste | Raidable Bases | nivex | GPL-3 |
| [RemoverTool](RemoverTool/README.md) | players remove their buildings | Remover Tool | Reneb, Fuji, Arainrr, Tryhard | MIT |
| [RoadConvoy](RoadConvoy/README.md) | armed convoy with a locked crate | Convoy | from scratch, Rust Server Manager PRO | MIT |
| [ServerRewards](ServerRewards/README.md) | store with reward points | Server Rewards | k1lly0u | MIT |
| [StackSizeController](StackSizeController/README.md) | stack sizes | Stack Size Controller | AnExiledDev, chrome | MIT |
| [Teleports](Teleports/README.md) | homes, requests, warps, towns | NTeleportation | from scratch, Rust Server Manager PRO | MIT |
| [Vanish](Vanish/README.md) | invisible admins | Vanish | Whispers88 | MIT |
| [ZombieHordes](ZombieHordes/README.md) | groups of zombies that walk and attack together | ZombieHorde | from scratch, Rust Server Manager PRO | MIT |

Mods "from scratch" have their own commands and settings. They contain no code of the plugins they replace, and do not import their settings.

The mods were checked on a copy of a real server with test players. Their menus were not checked in the game client yet: if something looks wrong, open an [issue](../../../issues).

## Permissions

All mods share one list of permissions and groups, `HarmonyConfig/permissions.json`. It is changed in the server console:

```
perms.show
perms.grant user 76561198000000000 vanish.allow
perms.grant group default economics.transfer
perms.revoke user 76561198000000000 vanish.allow
perms.group add vip
perms.usergroup add 76561198000000000 vip
```

- `default` is all players, `admin` is the server owners (`ownerid`);
- `vanish.*` means all permissions of one mod, `*` means all permissions;
- the `admin` group has no permissions at first. Some mods let admins in anyway; for others, grant them: `perms.grant group admin vanish.*`.

Permissions and groups of uMod are not imported.

## Settings and data

Every mod has its own folder `HarmonyConfig/<Mod>` next to `RustDedicated.exe`: settings in `config.json`, data in `data`, changed texts in `lang`. If a file is broken, its copy is saved with the `.bad` ending.

When a mod starts for the first time, it copies the settings and data of the same plugin from `oxide/config` and `oxide/data`.

## For developers

See [Shared](Shared/README.md) and [the plan](../docs/superpowers/plans/2026-12-30-harmony-mods.md) (in Ukrainian).
