using Facepunch;
using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

namespace KitsHarmony
{
    [HarmonyPatch(typeof(SaveRestore), nameof(SaveRestore.Save), typeof(string), typeof(bool))]
    internal static class SavePatch
    {
        private static void Prefix() => Kits.Guard(k => k.OnServerSave());
    }

    [HarmonyPatch(typeof(BasePlayer), nameof(BasePlayer.RespawnAt))]
    internal static class RespawnPatch
    {
        private static void Postfix(BasePlayer __instance)
        {
            if (__instance && __instance.IsAlive() && !__instance.IsNpc && __instance.userID.IsSteamId() && !__instance.IsInTutorial)
                Kits.Guard(k => k.OnPlayerRespawned(__instance));
        }
    }

    public partial class Kits
    {
        /// <summary>Працюючий екземпляр, null до запуску сервера. Через нього інші моди викликають GiveKit, IsKit тощо.</summary>
        public static Kits Instance { get; private set; }

        private static readonly VersionNumber Version = new VersionNumber(4, 6, 0);

        private Oxide.Plugins.Kits _plugin;
        internal string CommandName => Configuration.Command;

        private Permissions permission;
        private readonly Lang lang = new Lang();
        private readonly List<string> _commands = new List<string>();

        internal static void Start(Oxide.Plugins.Kits plugin, Oxide.Core.Libraries.Permission permissions)
        {
            if (Instance != null)
                return;

            Kits kits = new Kits { _plugin = plugin, permission = new Permissions(plugin, permissions) };
            try
            {
                Storage.ImportFromOxide();
                kits.lang.Load();
                kits.LoadConfig();
                kits.Loaded();
                kits.OnServerInitialized();
                kits.CheckWipe();
                kits.RegisterCommands();
                Instance = kits;
                Debug.Log($"[Kits] v{Version} loaded, kits: {kits.kitData.Count}, chat command: /{Configuration.Command}");
            }
            catch (Exception e)
            {
                kits.RemoveCommands();
                Debug.LogError($"[Kits] Failed to start: {e}");
            }
        }

        internal static void Stop()
        {
            Kits kits = Instance;
            if (kits == null)
                return;

            Guard(k => k.Unload());
            kits.RemoveCommands();
            Instance = null;
        }

        /// <summary>Помилка в моді не повинна зупиняти код самої гри.</summary>
        internal static void Guard(Action<Kits> action)
        {
            if (Instance == null)
                return;

            try
            {
                action(Instance);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Kits] {e}");
            }
        }

        private static void PrintWarning(string text) => Debug.LogWarning($"[Kits] {text}");

        private class State
        {
            public string WipeId { get; set; }
        }

        /// <summary>Новий вайп видно з того, що в збереженні світу змінився WipeId.</summary>
        private void CheckWipe()
        {
            string current = SaveRestore.WipeId;
            if (string.IsNullOrEmpty(current))
                return;

            string previous = Storage.Read<State>("state.json")?.WipeId;
            if (previous == current)
                return;

            if (previous != null)
                OnNewSave();

            Storage.Write("state.json", new State { WipeId = current });
        }

        internal void WarnAboutMissingPlugins()
        {
            if (_costType != CostType.Scrap && !_plugin.Has(_costType.ToString()))
                PrintWarning($"Currency {_costType} needs the {_costType} mod, paid kits can not be bought without it");

            List<string> buildings = kitData.Values.Where(kit => !string.IsNullOrEmpty(kit.CopyPasteFile)).Select(kit => kit.Name).ToList();
            if (buildings.Count > 0 && !_plugin.CanBuild)
                PrintWarning($"The CopyPaste mod is not loaded, these kits can not be claimed: {string.Join(", ", buildings)}");

            if (!Configuration.OwnedSkins)
                PrintWarning("Giving players paid skins they do not own is against the Rust Terms of Service, see https://facepunch.com/legal/servers");
        }

        #region Commands
        private void RegisterCommands()
        {
            // Кнопки меню: їх надсилає гра гравця, права перевіряє сам обробник
            AddCommand("kits.close", ccmdKitsClose, "Close the kit menu");
            AddCommand("kits.gridview", ccmdKitsGridView, "Kit menu navigation");
            AddCommand("kits.create", ccmdCreateKit, "Open the kit editor");
            AddCommand("kits.edit", ccmdEditKit, "Edit a kit");
            AddCommand("kits.savekit", ccmdSaveKit, "Save the kit being edited");
            AddCommand("kits.toggleoverwrite", ccmdToggleOverwrite, "Kit editor");
            AddCommand("kits.clearitems", ccmdClearItems, "Kit editor");
            AddCommand("kits.copyinv", ccmdCopyInv, "Kit editor");
            AddCommand("kits.clear", ccmdClearField, "Kit editor");
            AddCommand("kits.creator", ccmdSetField, "Kit editor");

            AddCommand("global." + Configuration.Command, ccmdKit, "Manage kits");

            AddCommand("kits.perms", arg => arg.ReplyWith(permission.Describe()), "Show kit permissions", false);
            AddCommand("kits.grant", arg => ChangePermission(arg, true), "kits.grant user|group <steamid|name> <permission>", false);
            AddCommand("kits.revoke", arg => ChangePermission(arg, false), "kits.revoke user|group <steamid|name> <permission>", false);
            AddCommand("kits.usergroup", ChangeGroup, "kits.usergroup add|remove <steamid|name> <group>", false);
        }

        private void AddCommand(string fullName, Action<ConsoleSystem.Arg> handler, string description, bool forPlayers = true)
        {
            if (ConsoleSystem.Index.Server.Dict.ContainsKey(fullName))
            {
                PrintWarning($"Console command {fullName} is already used by the game or another mod");
                return;
            }

            int dot = fullName.IndexOf('.');
            ConsoleSystem.Index.Server.Dict[fullName] = new ConsoleSystem.Command
            {
                Name = fullName.Substring(dot + 1),
                Parent = fullName.Substring(0, dot),
                FullName = fullName,
                Description = description,
                ServerAdmin = true,
                ServerUser = forPlayers,
                Call = arg =>
                {
                    try
                    {
                        handler(arg);
                    }
                    catch (Exception e)
                    {
                        Debug.LogError($"[Kits] {fullName}: {e}");
                    }
                }
            };
            _commands.Add(fullName);
        }

        private void RemoveCommands()
        {
            foreach (string name in _commands)
                ConsoleSystem.Index.Server.Dict.Remove(name);
            _commands.Clear();
        }

        private static void SendReply(ConsoleSystem.Arg arg, string text) =>
            arg.ReplyWith(string.IsNullOrEmpty(arg.Reply) ? text : arg.Reply + "\n" + text);

        private void ChangePermission(ConsoleSystem.Arg arg, bool grant)
        {
            string kind = arg.GetString(0).ToLower(), target = arg.GetString(1), perm = arg.GetString(2).ToLower();
            if (!arg.HasArgs(3) || (kind != "user" && kind != "group"))
            {
                arg.ReplyWith($"kits.{(grant ? "grant" : "revoke")} user|group <steamid|name> <permission>");
                return;
            }

            if (!perm.StartsWith("kits."))
            {
                arg.ReplyWith("Permissions must start with the 'kits.' prefix");
                return;
            }

            if (kind == "user" && (target = ResolveUser(target)) == null)
            {
                arg.ReplyWith("Failed to find a player with the specified name or ID");
                return;
            }

            bool changed = permission.Set(kind == "user", target, perm, grant);
            arg.ReplyWith(!changed ? "Nothing to change" : $"{(grant ? "Granted" : "Revoked")} {perm}: {kind} {target}");
        }

        private void ChangeGroup(ConsoleSystem.Arg arg)
        {
            string action = arg.GetString(0).ToLower(), group = arg.GetString(2).ToLower();
            if (!arg.HasArgs(3) || (action != "add" && action != "remove"))
            {
                arg.ReplyWith("kits.usergroup add|remove <steamid|name> <group>");
                return;
            }

            string user = ResolveUser(arg.GetString(1));
            if (user == null)
            {
                arg.ReplyWith("Failed to find a player with the specified name or ID");
                return;
            }

            bool changed = permission.SetMember(user, group, action == "add");
            arg.ReplyWith(!changed ? "Nothing to change" : $"{user}: {(action == "add" ? "added to" : "removed from")} {group}");
        }

        /// <summary>SteamID підходить і для гравця, який ще не заходив на сервер.</summary>
        private string ResolveUser(string text)
        {
            if (ulong.TryParse(text, out ulong id) && id.IsSteamId())
                return id.ToString();

            BasePlayer player = string.IsNullOrEmpty(text) ? null : FindPlayer(text);
            return player ? player.UserIDString : null;
        }
        #endregion
    }
}
