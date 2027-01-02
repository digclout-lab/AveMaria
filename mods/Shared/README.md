# Shared base of the mods

A small replacement for the uMod API. It is compiled into every mod, so the code of a plugin stays almost the same and one `.dll` is enough. The plan of the work is in [2026-12-30-harmony-mods.md](../../docs/superpowers/plans/2026-12-30-harmony-mods.md) (in Ukrainian).

## Files

| File | What is inside |
|---|---|
| `Host.cs` | start and stop of a mod, calls between mods (`Bus`), check for a wipe |
| `Core.cs` | files, import from `oxide`, `Interface`, `DataFileSystem`, config |
| `Plugins.cs` | `RustPlugin`, `CovalencePlugin`, `Plugin`, attributes, timers |
| `Libraries.cs` | permissions, texts, web requests |
| `Commands.cs` | chat and console commands, `perms.*` |
| `Covalence.cs` | `IPlayer` and the players list |
| `Cui.cs` | menus |
| `Images.cs` | images for menus, instead of ImageLibrary |
| `Hooks.cs`, `HooksPlayer.cs`, `HooksWorld.cs` | game events |
| `Rust.cs`, `Extensions.cs` | helpers |
| `Mod.props`, `Publicize.targets` | build settings; private members of the game can be used in the code |

## How a mod starts

One assembly has one class with `[Info]`. The mod starts when the server opens for connections, or at once if it is loaded on a running server:

1. files from `oxide` are copied, if `HarmonyConfig/<Mod>` does not exist;
2. config and texts are loaded, then `Init` is called and commands are added;
3. the mod becomes visible to other mods, then `Loaded` is called;
4. the needed hooks are patched;
5. `OnNewSave` is called after a wipe, then `OnServerInitialized`.

When the mod is turned off, `Unload` is called, and patches, commands and timers are removed. The plugin itself must remove its entities, components and menus.

## Hooks

A hook is a method of the plugin with a known name, as in uMod. The game is patched only for the hooks that the plugin has. To see the list, search for `[Hook("` in the three `Hooks` files.

If a hook is missing:

- needed by several mods: add a static method with `[Hook("OnName", typeof(Type), "Method")]`, ending in `Prefix` or `Postfix`;
- needed by one mod: add a nested class with `[HarmonyPatch]` to the plugin.

If a game update removes a patched method, the console shows an error that this event will not work. The rest of the mod keeps working.

## Calls between mods

`[PluginReference] private Plugin Economics;` and `Economics?.Call("Deposit", id, 100.0)` work as in uMod. The reference is `null` when that mod is not loaded. `Interface.CallHook` calls all mods.

Every mod has its own copy of the base, so only pass types of .NET and of the game, never your own classes.

## Images

`ImageLibrary` in a plugin always means the code in `Images.cs`. It loads PNG and JPG up to 8 MB from `http(s)` addresses or from files inside `HarmonyConfig/<Mod>`. `file://` addresses are not supported.

## How to port a plugin

1. Check the license. Without a clear license that allows it, do not use the code.
2. Create `mods/<Mod>/<Mod>.csproj` (copy one from another mod: `AssemblyName`, `Version`, `Authors`) and put the plugin next to it. Keep `[Info]`, the comments about authors, and the license text in `LICENSE`.
3. Build it and fix errors. Usual ones: remove overloads with `EncryptedValue<ulong>`; use `permission.GetUserGroups` instead of `GetUserData`.
4. Compare the parameters of every hook with the `Hooks` files: their order can differ from uMod.
5. Find hooks that the base does not have and add them.
6. Look for data files whose name is not the name of the plugin: they are not imported from `oxide/data`.
7. Look for calls of `oxide.*` and `o.*` commands: they do not exist here.
8. Add a test and a README.

## Building

```powershell
mods\build.cmd "C:\path\to\server\RustDedicated_Data\Managed"
mods\build.cmd "C:\path\to\server\RustDedicated_Data\Managed" Vanish
```

The first line builds all mods, the second one builds one. The files are in `mods/bin`. Instead of the first argument, you can set the `RUST_MANAGED` variable. One project can also be built directly: `dotnet build -c Release -p:Managed="..."`.

## Tests

`mods/ModTests` is a mod that checks other mods on a real server with fake players. **Never put it on a live server: it changes the world and shuts the server down at the end.**

1. Make a separate copy of a server.
2. Put `ModTests.dll` and the mods you want to check into `HarmonyMods`. `build.cmd` skips ModTests: build its project directly.
3. Start the server with the variable `AVEMARIA_TESTS=all`, or with names: `AVEMARIA_TESTS=Vanish,Clans`. `AVEMARIA_LIMIT` is the time limit in seconds (240).
4. The results are the lines with `[TEST]` in the server log.

Without `AVEMARIA_TESTS`, the mod does nothing. To add a test, write a method `private IEnumerator Test_<Mod>()` in the class `ModTests`; helpers such as `Say`, `Run`, `Check` and `Equal` are in `ModTests.cs` and the `Group` files.

## License

The base is written by the Rust Server Manager PRO project, [MIT license](LICENSE). The mods AdminRadar and RaidableBases, which include it, are GPL-3 as a whole.
