# AveMaria: Rust Server Manager

**Free Rust server manager for Windows.** A web control panel to create, configure and update dedicated servers for the game Rust, with a live console (RCON), uMod (Oxide) plugins and Harmony mods. It runs in your browser and is accessible only from this computer.

[Download](../../releases/latest) · [Roadmap](ROADMAP.md) · [Kits mod](mods/Kits/README.md)

![Overview](docs/screenshots/overview.png)

## Installation

1. Download `AveMaria-win-x64.zip` from the [latest release](../../releases/latest).
2. Unzip it into a separate folder. The servers will be stored there, in the `data` folder, so you need at least 15 GB of free space for each server.
3. Launch `AveMaria.exe`. The panel opens in your browser at http://localhost:5080. Create a password when you log in for the first time.

The interface uses your browser's language, or English if there is no translation. To change it, click the language name at the bottom of the menu. Version 1.0.0 always starts in Ukrainian.

You do not need to install .NET. The program does not have a digital signature, so Windows may warn you about an unknown publisher.

The program does not have its own window. To close it, click **Close the panel** in the menu. The Rust servers will continue to run, and the panel will reconnect to them the next time it is launched.

## Features

| | |
|---|---|
| **Servers** | Create multiple servers, download and update Rust via SteamCMD, start, stop, restart automatically after a crash |
| **Resources** | Separate processor cores and a memory limit for each server, load charts |
| **Console** | Real-time server log and commands |
| **server.cfg** | Fields, switches and tags instead of manual editing. Text mode is also available |
| **uMod** | Install uMod, search for plugins on umod.org and configure them |
| **Harmony** | `.dll` mods without uMod: enable them on a running server, install and update them from GitHub |
| **Kits** | Our own mod with item kits, translated into 28 of the game's languages. See [mods/Kits](mods/Kits/README.md) |
| **Updates** | The panel checks for new versions and updates itself with one click, without stopping the servers |
| **Languages** | 10 interface languages: Ukrainian and 9 translations made with DeepL |

What comes next is in the [roadmap](ROADMAP.md).

### Console
![Console](docs/screenshots/console.png)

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

On the **Plugins** tab, click **Install from GitHub** and specify the repository. The panel downloads the `.dll` file from the latest release, remembers the repository and shows the **Update** button when a newer version becomes available. For a mod you uploaded yourself, click **GitHub** next to it.

A `.dll` mod has full access to your computer. Only install mods from authors you trust.

## Good to know

- **Files:** servers are stored in `data/servers/<id>`, settings in `data/config`, panel errors in `data/panel.log`.
- **Memory:** the limit is strict. If a server exceeds it, it will crash.
- **Player access:** open the game port and the query port (UDP) on your router. The panel and RCON are not accessible from the internet.
- **Port 5080 is in use:** change `Port` in `appsettings.json`.
- **Forgot your password:** close the panel, delete `data/auth.json` and start the panel again.

## Development

The .NET 11 SDK is required. `build.cmd` builds the panel into the `dist` folder, and `start.cmd` runs it.

```
dotnet test tests/AveMaria.Tests
node --test tests/web/*.test.mjs
node tools/strings.mjs
```

- `tests/FakeRust` simulates `RustDedicated.exe`, so the tests do not need the game.
- Do not run the panel via `dotnet run`: when you close it, it will also shut down the Rust servers.
- Write new interface text in Ukrainian as `tr('Текст')`. `node tools/strings.mjs` shows what is missing from the translations.
- **New release:** `release.cmd 1.2.3` checks the code and puts `AveMaria-win-x64.zip` and `Kits.dll` in the `release` folder. Then run `git tag v1.2.3` and `git push origin main v1.2.3`, and add both files to a new release on GitHub. Do not change the file names: the panel uses them to find updates. The Kits mod is built separately because it needs the game files.
