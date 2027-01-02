using HarmonyLib;
using Oxide.Core;
using Oxide.Core.Libraries;
using Oxide.Core.Libraries.Covalence;
using Oxide.Plugins;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEngine;

namespace RustServerManager.Mods
{
    /// <summary>Команди чату (/назва) і консолі.</summary>
    internal static class CommandTable
    {
        private static readonly Dictionary<string, Action<BasePlayer, string, string[]>> Chat = new Dictionary<string, Action<BasePlayer, string, string[]>>(StringComparer.OrdinalIgnoreCase);
        private static readonly List<string> Console = new List<string>();
        private static Permission Permissions => Library.Find<Permission>();

        internal static void Register(RustPlugin plugin)
        {
            foreach (MethodInfo method in plugin.Methods)
            {
                string name = method.Name;
                foreach (ChatCommandAttribute chat in method.GetCustomAttributes<ChatCommandAttribute>())
                    AddChat(chat.Command, (player, command, args) => plugin.CallOwn(name, player, command, args));
                foreach (ConsoleCommandAttribute console in method.GetCustomAttributes<ConsoleCommandAttribute>())
                    AddConsole(console.Command, arg => plugin.CallOwn(name, arg));
                string[] permissions = method.GetCustomAttributes<PermissionAttribute>().SelectMany(p => p.Permission).ToArray();
                foreach (string command in method.GetCustomAttributes<CommandAttribute>().SelectMany(c => c.Commands))
                    AddUniversal(command, permissions, (player, used, args) => plugin.CallOwn(name, player, used, args));
            }
            RegisterShared();
        }

        internal static void AddChat(string name, Action<BasePlayer, string, string[]> handler) => Chat[name.TrimStart('/')] = handler;
        internal static void RemoveChat(string name) => Chat.Remove(name);

        internal static void AddUniversal(string name, string[] permissions, Action<IPlayer, string, string[]> handler)
        {
            void Run(IPlayer player, CommandType type, string[] args)
            {
                player.LastCommand = type;
                if (permissions != null && permissions.Length > 0 && !permissions.Any(player.HasPermission))
                    player.Reply($"You do not have permission to use the command '{name}'");
                else
                    handler(player, name, args);
            }

            AddChat(name, (player, command, args) => Run(Players.Get(player.UserIDString), CommandType.Chat, args));
            AddConsole(name, arg =>
            {
                BasePlayer player = arg.Player();
                Run(player ? Players.Get(player.UserIDString) : new ConsolePlayer(arg), CommandType.Console, Arguments(arg));
            });
        }

        private static string[] Arguments(ConsoleSystem.Arg arg) =>
            Enumerable.Range(0, arg.Args?.Length ?? 0).Select(i => arg.GetString(i, string.Empty)).ToArray();

        internal static void AddConsole(string name, Action<ConsoleSystem.Arg> handler, bool forPlayers = true)
        {
            name = name.ToLower();
            string full = name.Contains('.') ? name : "global." + name;
            // Команда цього самого мода могла зареєструватися раніше
            if (Console.Contains(full))
                RemoveConsole(full);
            if (ConsoleSystem.Index.Server.Dict.ContainsKey(full))
            {
                Debug.LogWarning($"[{Host.Plugin?.Name}] Console command {full} is already used by the game or another mod");
                return;
            }

            int dot = full.IndexOf('.');
            ConsoleSystem.Command command = new ConsoleSystem.Command
            {
                Name = full.Substring(dot + 1),
                Parent = full.Substring(0, dot),
                FullName = full,
                Description = Host.Plugin?.Title ?? string.Empty,
                ServerAdmin = true,
                ServerUser = forPlayers, // права перевіряє сам плагін
                Call = arg => Runner.Run(() => handler(arg))
            };
            ConsoleSystem.Index.Server.Dict[full] = command;
            if (command.Parent == "global")
                ConsoleSystem.Index.Server.GlobalDict[command.Name] = command;
            Console.Add(full);
        }

        internal static void RemoveConsole(string name)
        {
            string full = name.ToLower();
            full = full.Contains('.') ? full : "global." + full;
            if (!Console.Remove(full))
                return;
            ConsoleSystem.Index.Server.Dict.Remove(full);
            if (full.StartsWith("global."))
                ConsoleSystem.Index.Server.GlobalDict.Remove(full.Substring(7));
        }

        internal static void Clear()
        {
            foreach (string name in Console.ToArray())
                RemoveConsole(name);
            Chat.Clear();
        }

        /// <summary>true: це команда нашого плагіна, у чат вона не піде.</summary>
        internal static bool TryChat(BasePlayer player, string text)
        {
            if (!player || text.Length < 2 || text[0] != '/')
                return false;
            List<string> words = Split(text.Substring(1));
            if (words.Count == 0 || !Chat.TryGetValue(words[0], out var handler))
                return false;
            string[] args = words.Skip(1).ToArray();
            // Інший мод може заборонити команду, наприклад під час рейду
            if (Bus.Broadcast("OnPlayerCommand", new object[] { player, words[0], args }) == null)
                Runner.Run(() => handler(player, words[0], args));
            return true;
        }

        /// <summary>Ділить рядок на слова; назву з пробілами можна взяти в лапки.</summary>
        internal static List<string> Split(string text)
        {
            List<string> words = new List<string>();
            StringBuilder word = new StringBuilder();
            bool quoted = false, started = false;
            foreach (char c in text)
            {
                if (c == '"')
                {
                    quoted = !quoted;
                    started = true;
                }
                else if (char.IsWhiteSpace(c) && !quoted)
                {
                    if (started)
                        words.Add(word.ToString());
                    word.Clear();
                    started = false;
                }
                else
                {
                    word.Append(c);
                    started = true;
                }
            }
            if (started)
                words.Add(word.ToString());
            return words;
        }

        #region perms.*
        /// <summary>Спільні команди прав тримає один із модів. Коли його вивантажують, їх бере інший.</summary>
        internal static void RegisterShared()
        {
            if (ConsoleSystem.Index.Server.Dict.ContainsKey("perms.show"))
                return;
            AddConsole("perms.show", arg => arg.ReplyWith(Permissions.Describe()), false);
            AddConsole("perms.grant", arg => Change(arg, true), false);
            AddConsole("perms.revoke", arg => Change(arg, false), false);
            AddConsole("perms.group", ChangeGroup, false);
            AddConsole("perms.usergroup", ChangeMember, false);
        }

        private static void Change(ConsoleSystem.Arg arg, bool grant)
        {
            string kind = arg.GetString(0, "").ToLower(), target = arg.GetString(1, ""), name = arg.GetString(2, "").ToLower();
            if (!arg.HasArgs(3) || (kind != "user" && kind != "group"))
            {
                arg.ReplyWith($"perms.{(grant ? "grant" : "revoke")} user|group <steamid|name> <permission>");
                return;
            }
            if (grant && !name.EndsWith("*") && !Permissions.PermissionExists(name))
            {
                arg.ReplyWith($"Permission {name} does not exist. perms.show lists all permissions");
                return;
            }
            if (kind == "user")
            {
                if ((target = Resolve(target)) == null)
                {
                    arg.ReplyWith("Failed to find a player with the specified name or ID");
                    return;
                }
                if (grant)
                    Permissions.GrantUserPermission(target, name, null);
                else
                    Permissions.RevokeUserPermission(target, name);
            }
            else if (!Permissions.GroupExists(target))
            {
                arg.ReplyWith($"Group {target} does not exist. Create it: perms.group add {target}");
                return;
            }
            else if (grant)
                Permissions.GrantGroupPermission(target, name, null);
            else
                Permissions.RevokeGroupPermission(target, name);
            arg.ReplyWith($"{(grant ? "Granted" : "Revoked")} {name}: {kind} {target}");
        }

        private static void ChangeGroup(ConsoleSystem.Arg arg)
        {
            string action = arg.GetString(0, "").ToLower(), group = arg.GetString(1, "").ToLower();
            if (!arg.HasArgs(2) || (action != "add" && action != "remove"))
                arg.ReplyWith("perms.group add|remove <group>");
            else if (action == "remove" && (group == "default" || group == "admin"))
                arg.ReplyWith("The default and admin groups can not be removed");
            else
                arg.ReplyWith((action == "add" ? Permissions.CreateGroup(group) : Permissions.RemoveGroup(group)) ? $"{group}: done" : "Nothing to change");
        }

        private static void ChangeMember(ConsoleSystem.Arg arg)
        {
            string action = arg.GetString(0, "").ToLower(), group = arg.GetString(2, "").ToLower(), user = Resolve(arg.GetString(1, ""));
            if (!arg.HasArgs(3) || (action != "add" && action != "remove"))
                arg.ReplyWith("perms.usergroup add|remove <steamid|name> <group>");
            else if (user == null)
                arg.ReplyWith("Failed to find a player with the specified name or ID");
            else if (!Permissions.GroupExists(group))
                arg.ReplyWith($"Group {group} does not exist. Create it: perms.group add {group}");
            else
            {
                if (action == "add")
                    Permissions.AddUserGroup(user, group);
                else
                    Permissions.RemoveUserGroup(user, group);
                arg.ReplyWith($"{user}: {(action == "add" ? "added to" : "removed from")} {group}");
            }
        }

        /// <summary>SteamID підходить і для гравця, який ще не заходив на сервер.</summary>
        private static string Resolve(string text) =>
            ulong.TryParse(text, out ulong id) && id.IsSteamId() ? id.ToString() : Library.Find<Covalence>().Players.FindPlayer(text)?.Id;
        #endregion
    }

    [HarmonyPatch(typeof(ConVar.Chat), "sayImpl")]
    internal static class ChatPatch
    {
        private static bool Prefix(ConVar.Chat.ChatChannel targetChannel, ConsoleSystem.Arg arg)
        {
            if (Host.Plugin == null)
                return true;
            BasePlayer player = arg.Player();
            string text = arg.GetString(0, string.Empty).Trim();
            if (CommandTable.TryChat(player, text))
                return false;
            if (!player || text.Length == 0 || text[0] == '/' || !Host.Plugin.HasHook("OnPlayerChat") && !Host.Plugin.HasHook("OnUserChat"))
                return true;
            object answer = Host.Plugin.CallOwn("OnPlayerChat", player, text, targetChannel);
            return (Host.Plugin.CallOwn("OnUserChat", Players.Get(player.UserIDString), text) ?? answer) == null;
        }
    }
}
