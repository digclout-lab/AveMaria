# Economics: Harmony mod for Rust

Money for Rust players: a balance, transfers between players and commands for admins. Other mods (GUIShop, ServerRewards, Kits, Teleports, RemoverTool) can use it as a currency. Works without uMod.

Based on the [Economics](https://umod.org/plugins/economics) 3.9.2 plugin for uMod (by Wulf, MIT license).

## Installation

In the panel, open the server, go to the **Plugins** tab and click **Upload .dll**. Or put `Economics.dll` into the `HarmonyMods` folder next to `RustDedicated.exe`, then restart the server or enter `harmony.load Economics` in the console.

If the server has the same plugin for uMod, remove it first: both would do the same work.

## Commands

All commands work in the chat with `/` and in the server console without it.

| Command | What it does |
|---|---|
| `/balance` | show your balance |
| `/balance player` | show the balance of another player |
| `/transfer player amount` | give your money to another player |
| `/deposit player amount` | add money to a player |
| `/withdraw player amount` | take money from a player |
| `/setbalance player amount` | set the balance of a player |
| `/ecowipe` | reset all balances |

`*` instead of a player means everybody with a balance. This needs the permission that ends with `all`.

## Permissions

| Permission | What it allows |
|---|---|
| `economics.balance` | see balances of other players |
| `economics.transfer`, `economics.transferall` | transfer money to one player, to all |
| `economics.deposit`, `economics.depositall` | add money to one player, to all |
| `economics.withdraw`, `economics.withdrawall` | take money from one player, from all |
| `economics.setbalance`, `economics.setbalanceall` | set the balance of one player, of all |
| `economics.wipe` | reset all balances |

Nobody can transfer money until you grant it: `perms.grant group default economics.transfer`.

Permissions are granted in the console and are shared by all Rust Server Manager PRO mods:

```
perms.grant user 76561198000000000 economics.balance
perms.grant group admin economics.balance
perms.show
```

The `default` group is all players, `admin` is the server owners (`ownerid`).

## Files

The files are in the `HarmonyConfig/Economics` folder next to `RustDedicated.exe`:

- `config.json`: starting balance (1000), balance limit (0 = none), negative balances (off), log of transactions (off), reset on a new save (off);
- `data/Economics.json`: balances.

To change texts, create `lang/en.json` in the same folder and add only the lines you want to change. After changing files by hand, turn the mod off and on again in the panel.

## Moving from uMod

When the mod starts for the first time (there is no `HarmonyConfig/Economics` folder yet), it copies `oxide/config/Economics.json`, `oxide/data/Economics.json` and the `oxide/data/Economics` folder, if they exist. Permissions, groups and changed texts are not copied.

## Differences from the uMod version

- The plugin code is unchanged; only the base under it is different.

## Building

```powershell
mods\build.cmd "C:\path\to\server\RustDedicated_Data\Managed" Economics
```

After major Rust updates, the mod may need to be rebuilt.

## License

MIT, see [LICENSE](LICENSE). Original plugin: Wulf. Harmony port: Rust Server Manager PRO project.
