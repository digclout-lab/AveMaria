# Rust Server Manager PRO

**Free Rust server manager for Windows.** A web control panel to create, configure and update dedicated servers for the game Rust, with backups, scheduled restarts and wipes, a map preview, a live console (RCON), uMod (Oxide) plugins and Harmony mods. It runs in your browser. By default it is accessible only from this computer.

[Download](../../releases/latest) · [Roadmap](#roadmap) · [20 Harmony mods](mods/README.md)

![Overview](docs/screenshots/overview.png)

## Installation

1. Download `RustServerManagerPRO-win-x64.zip` from the [latest release](../../releases/latest).
2. Unzip it into a separate folder. The servers will be stored there, in the `data` folder, so you need at least 15 GB of free space for each server.
3. Launch `RustServerManagerPRO.exe`. The panel opens in your browser at http://localhost:5080. Create a password when you log in for the first time.

The interface uses your browser's language, or English if there is no translation. To change it, click the language name at the bottom of the menu.

You do not need to install .NET. The program does not have a digital signature, so Windows may warn you about an unknown publisher.

The program does not have its own window. While it is running, its icon is in the system tray, next to the clock. Windows may hide it behind the **^** arrow; drag it out to keep it visible. If you close the browser tab, click the icon to open the panel again. To close the program, right-click the icon or use the menu in the panel, and select **Close the panel**. The Rust servers will continue to run, and the panel will reconnect to them the next time it is launched.

## Features

| | |
|---|---|
| **Servers** | Create multiple servers, download and update Rust via SteamCMD, start, stop, restart automatically after a crash |
| **Resources** | Separate processor cores and a memory limit for each server, load charts |
| **Console** | Real-time server log and commands |
| **server.cfg** | Three levels: Standard, Advanced (136 settings) and Pro (every game variable, searchable, with descriptions in English and Ukrainian). Fields and switches instead of manual editing; text mode is also available |
| **Backups** | The world, players, settings, plugins and mods: manually, on a schedule and before a wipe or an update. Restore with one click |
| **Automation** | Scheduled restarts, backups, wipes and Rust/uMod updates with a chat warning for players. The panel and chosen servers can start with Windows |
| **Map** | Preview the map of a seed, drawn by the game on your PC. Build your own generation rules: biomes, roads, rivers, which monuments appear and how many. Custom `.map` files by link |
| **Wipes** | The map, or the map and blueprints: now, on a schedule or from a queue of maps you picked |
| **Players** | Who is online, kick, ban, administrator and moderator rights |
| **Discord** | Messages about starts, stops, crashes, wipes, updates and errors |
| **Plugin settings** | An Edit button next to every plugin and mod opens its JSON config as a form with search. Saving reloads the plugin on a running server |
| **uMod** | Install uMod, search for plugins on umod.org, configure them, manage groups and permissions |
| **Harmony** | `.dll` mods without uMod: enable them on a running server, install and update them from GitHub |
| **20 mods without uMod** | Kits, clans, shop, teleports, raidable bases, zombie hordes, convoy and more: our own Harmony mods and ports of popular plugins. See [the list](mods/README.md) |
| **Remote access** | Off by default. Open the panel from a phone or another PC over HTTPS, with administrator and moderator roles |
| **Panel updates** | The panel checks for new versions and updates itself with one click, without stopping the servers |
| **Languages** | 10 interface languages: Ukrainian and 9 translations made with DeepL |

## Roadmap

What we plan to add to Rust Server Manager PRO. The order may change, and there are no fixed dates. To suggest something, open an [issue](../../issues).

### Planned

- [ ] **`server.cfg` descriptions in more languages.** The descriptions of the Pro level settings are in English and Ukrainian now. Other languages will follow over time.

### Done

- [x] **1.1.1:** new name, Rust Server Manager PRO (formerly AveMaria). Version 1.1.0 and older cannot update to it by themselves: download it once from the release page.
- [x] **1.1.0:**
  - Backups: manually, on a schedule and before a wipe or an update, restored with one click.
  - Scheduled restarts with chat warnings.
  - The panel and chosen servers start with Windows.
  - Wipes on demand, on a schedule or from a queue of maps.
  - Map preview by seed, a map builder with monument counts, custom maps by link.
  - Players: kick, ban, administrator and moderator rights.
  - Scheduled Rust and uMod updates.
  - Discord notifications.
  - uMod groups and permissions.
  - Access from other devices with administrator and moderator roles.
  - Pro level `server.cfg` descriptions in Ukrainian.
- [x] **1.0.4:** an Edit button next to every plugin and Harmony mod opens its JSON settings as a form. `server.cfg` has three levels: Standard, Advanced and Pro, with a search over every game variable.
- [x] **1.0.3:** install all Harmony mods of a repository at once; reload, enable, disable or delete several mods together. Maps that are no longer in Rust are removed from the list.
- [x] **1.0.2:** [20 Harmony mods](mods/README.md) that work without uMod.
- [x] **1.0.1:** on the first start, the panel uses the language of your browser. An icon in the system tray opens and closes the panel.
- [x] **1.0.0:** server creation and updates, CPU cores and memory limits, console, `server.cfg` editor, uMod plugins, Harmony mods, the Kits mod, 10 languages, updates from GitHub. See [releases](../../releases).

## Screenshots

### Console
![Console](docs/screenshots/console.png)

### Map
![Map](docs/screenshots/map.png)

### Map builder
![Map builder](docs/screenshots/map-builder.png)

### Backups
![Backups](docs/screenshots/backups.png)

### Automation
![Automation](docs/screenshots/automation.png)

### Server settings
![Server settings](docs/screenshots/settings.png)

### server.cfg
![server.cfg](docs/screenshots/server-cfg.png)

### Harmony mods
![Harmony mods](docs/screenshots/plugins.png)

### Panel updates
![Panel updates](docs/screenshots/update.png)

### Languages
![Languages](docs/screenshots/languages.png)

The screenshots show test servers.

## Updating mods from GitHub

On the **Plugins** tab, click **Install from GitHub** and specify the repository. Our mods are in `digclout-lab/RustServerManagerPRO`: choose one from the list, or install all of them at once. The panel downloads the `.dll` file from the latest release, remembers the repository and shows the **Update** button when a newer version becomes available. For a mod you uploaded yourself, click **GitHub** next to it. Tick several mods to reload, enable, disable or delete them together.

A `.dll` mod has full access to your computer. Only install mods from authors you trust.

## Good to know

- **Files:** servers are stored in `data/servers/<id>`, settings in `data/config`, panel errors in `data/panel.log`.
- **Memory:** the limit is strict. If a server exceeds it, it will crash.
- **Player access:** open the game port and the query port (UDP) on your router. The panel and RCON are not accessible from the internet.
- **Port 5080 is in use:** change `Port` in `appsettings.json`.
- **Forgot your password:** another administrator can set a new one on the Access page. If there is none, close the panel, delete `data/auth.json` and start the panel again. This removes all panel users.
- **Opening the panel from another device:** turn it on on the Access page of the PC that runs the panel. It uses HTTPS on a separate port (5443) and is off by default. Do not forward this port on your router: use a VPN such as Tailscale or WireGuard.

## Development

The .NET 11 SDK is required. `build.cmd` builds the panel into the `dist` folder, and `start.cmd` runs it.

```
dotnet test tests/RustServerManager.Tests
node --test tests/web/*.test.mjs
node tools/strings.mjs
```

- `tests/FakeRust` simulates `RustDedicated.exe`, so the tests do not need the game.
- Do not run the panel via `dotnet run`: when you close it, it will also shut down the Rust servers.
- Write new interface text in Ukrainian as `tr('Текст')`. `node tools/strings.mjs` shows what is missing from the translations.
- **Mods:** `mods\build.cmd` builds all mods into `mods/bin`. They need the game files: set `RUST_MANAGED` to the `RustDedicated_Data\Managed` folder of a server.

## License

The panel is under the [MIT license](LICENSE). Every mod has its own license in its folder: MIT, or GPL-3 for AdminRadar and RaidableBases.

This is an unofficial tool. It is not affiliated with or endorsed by Facepunch Studios, the developer of Rust.
