using RustServerManager.Mods;
using Oxide.Plugins;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Oxide.Core.Libraries.Covalence
{
    public delegate bool CommandCallback(IPlayer caller, string command, string[] args);

    public enum CommandType { Chat, Console }

    public struct GenericPosition
    {
        public float X, Y, Z;

        public GenericPosition(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public override string ToString() => $"({X}, {Y}, {Z})";
    }

    public interface IPlayer
    {
        object Object { get; }
        CommandType LastCommand { get; set; }
        string Name { get; set; }
        string Id { get; }
        string Address { get; }
        int Ping { get; }
        CultureInfo Language { get; }
        bool IsConnected { get; }
        bool IsSleeping { get; }
        bool IsServer { get; }
        bool IsAdmin { get; }
        bool IsBanned { get; }
        float Health { get; set; }
        float MaxHealth { get; set; }
        void Ban(string reason, TimeSpan duration = default);
        void Unban();
        void Heal(float amount);
        void Hurt(float amount);
        void Kick(string reason);
        void Kill();
        void Rename(string name);
        void Teleport(float x, float y, float z);
        void Teleport(GenericPosition position);
        void Position(out float x, out float y, out float z);
        GenericPosition Position();
        void Message(string message, string prefix = null, params object[] args);
        void Reply(string message, string prefix = null, params object[] args);
        void Command(string command, params object[] args);
        bool HasPermission(string permission);
        void GrantPermission(string permission);
        void RevokePermission(string permission);
        bool BelongsToGroup(string group);
        void AddToGroup(string group);
        void RemoveFromGroup(string group);
    }

    public interface IPlayerManager
    {
        IEnumerable<IPlayer> All { get; }
        IEnumerable<IPlayer> Connected { get; }
        IPlayer FindPlayerById(string id);
        IPlayer FindPlayer(string nameOrId);
        IEnumerable<IPlayer> FindPlayers(string nameOrId);
    }

    public interface IServer
    {
        string Name { get; set; }
        ushort Port { get; }
        string Version { get; }
        string Protocol { get; }
        int Players { get; }
        int MaxPlayers { get; set; }
        DateTime Time { get; set; }
        CultureInfo Language { get; }
        void Broadcast(string message, string prefix = null, params object[] args);
        void Command(string command, params object[] args);
        void Save();
    }

    public sealed class Covalence : Library
    {
        public IPlayerManager Players { get; } = new Players();
        public IServer Server { get; } = new CovalenceServer();
        public string Game => "Rust";
        public uint ClientAppId => 252490;

        public string FormatText(string text) => Formatter.ToUnity(text);

        public void RegisterCommand(string command, Plugins.Plugin plugin, CommandCallback callback) =>
            CommandTable.AddUniversal(command, null, (player, name, args) => callback(player, name, args));

        public void UnregisterCommand(string command, Plugins.Plugin plugin)
        {
            CommandTable.RemoveChat(command);
            CommandTable.RemoveConsole(command);
        }
    }

    /// <summary>Позначки [#ff0000]…[/#], [b], [i], [+18] у текстах плагінів.</summary>
    public static class Formatter
    {
        public static string ToUnity(string text)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf('[') < 0)
                return text;
            text = Regex.Replace(text, @"\[#([0-9a-zA-Z]+)\]", m => $"<color={(Regex.IsMatch(m.Groups[1].Value, "^([0-9a-fA-F]{6}|[0-9a-fA-F]{8})$") ? "#" : "")}{m.Groups[1].Value}>");
            text = Regex.Replace(text, @"\[\+(\d+)\]", "<size=$1>");
            return text.Replace("[/#]", "</color>").Replace("[/+]", "</size>").Replace("[b]", "<b>").Replace("[/b]", "</b>").Replace("[i]", "<i>").Replace("[/i]", "</i>");
        }

        public static string ToPlaintext(string text) =>
            string.IsNullOrEmpty(text) ? text : Regex.Replace(Regex.Replace(text, @"\[/?(#[0-9a-zA-Z]*|\+\d*|b|i)\]", ""), @"</?(color|size|b|i)(=[^>]*)?>", "");
    }

    internal sealed class Players : IPlayerManager
    {
        private static readonly Dictionary<string, RustPlayerInfo> Cache = new Dictionary<string, RustPlayerInfo>();

        /// <summary>IPlayer з іншого мода це інший тип, хоч і з тією самою назвою. Замінює його на свій за тим самим номером.</summary>
        internal static object[] Localize(object[] args)
        {
            object[] result = args;
            for (int i = 0; args != null && i < args.Length; i++)
            {
                Type type = args[i]?.GetType();
                if (type == null || args[i] is IPlayer || type.GetInterface(typeof(IPlayer).FullName) == null)
                    continue;
                string id = type.GetProperty(nameof(IPlayer.Id))?.GetValue(args[i]) as string;
                if (ReferenceEquals(result, args))
                    result = (object[])args.Clone();
                result[i] = ulong.TryParse(id, out ulong _) ? Get(id) : new Oxide.Game.Rust.Libraries.Covalence.RustConsolePlayer();
            }
            return result;
        }

        internal static IPlayer Get(string id)
        {
            if (!Cache.TryGetValue(id, out RustPlayerInfo player))
                Cache[id] = player = new RustPlayerInfo(id);
            return player;
        }

        internal static BasePlayer Entity(string id) =>
            ulong.TryParse(id, out ulong number) ? BasePlayer.FindByID(number) ?? BasePlayer.FindSleeping(number) : null;

        internal static string NameOf(string id)
        {
            BasePlayer player = Entity(id);
            if (player)
                return player.displayName;
            string known = ulong.TryParse(id, out ulong number) ? ServerMgr.Instance?.persistance?.GetPlayerName(number) : null;
            return string.IsNullOrEmpty(known) ? "Unnamed" : known;
        }

        public IEnumerable<IPlayer> Connected => BasePlayer.activePlayerList.ToArray().Select(p => Get(p.UserIDString));
        public IEnumerable<IPlayer> All => Connected.Concat(BasePlayer.sleepingPlayerList.ToArray().Where(p => p.userID.IsSteamId()).Select(p => Get(p.UserIDString))).Distinct();

        /// <summary>SteamID підходить і для гравця, якого зараз немає на карті, якщо сервер його вже бачив.</summary>
        public IPlayer FindPlayerById(string id)
        {
            if (!ulong.TryParse(id, out ulong number) || !number.IsSteamId())
                return null;
            return Entity(id) || !string.IsNullOrEmpty(ServerMgr.Instance?.persistance?.GetPlayerName(number)) ? Get(id) : null;
        }

        public IPlayer FindPlayer(string nameOrId)
        {
            IPlayer[] found = FindPlayers(nameOrId).ToArray();
            return found.Length == 1 ? found[0] : null;
        }

        public IEnumerable<IPlayer> FindPlayers(string nameOrId)
        {
            if (string.IsNullOrEmpty(nameOrId))
                return Enumerable.Empty<IPlayer>();
            IPlayer byId = FindPlayerById(nameOrId);
            if (byId != null)
                return new[] { byId };
            IPlayer[] all = All.ToArray();
            IPlayer[] same = all.Where(p => p.Name.Equals(nameOrId, StringComparison.OrdinalIgnoreCase)).ToArray();
            return same.Length > 0 ? same : all.Where(p => p.Name.IndexOf(nameOrId, StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
        }
    }

    internal sealed class RustPlayerInfo : IPlayer
    {
        private static Permission Permissions => Library.Find<Permission>();
        private BasePlayer Player => Players.Entity(Id);

        internal RustPlayerInfo(string id) => Id = id;

        public string Id { get; }
        public object Object => Player;
        public CommandType LastCommand { get; set; }

        public string Name
        {
            get => Players.NameOf(Id);
            set => Rename(value);
        }

        public string Address => Player?.net?.connection?.ipaddress?.Split(':')[0] ?? "0.0.0.0";
        public int Ping => Player?.net?.connection == null ? 0 : Network.Net.sv.GetAveragePing(Player.net.connection);
        public CultureInfo Language => Text.Culture(Library.Find<Lang>().GetLanguage(Id));
        public bool IsConnected => Player?.net?.connection != null;
        public bool IsSleeping => Player && Player.IsSleeping();
        public bool IsServer => false;
        public bool IsAdmin => ulong.TryParse(Id, out ulong id) && ServerUsers.Is(id, ServerUsers.UserGroup.Owner);
        public bool IsBanned => ulong.TryParse(Id, out ulong id) && ServerUsers.Is(id, ServerUsers.UserGroup.Banned);

        public float Health
        {
            get => Player ? Player.health : 0f;
            set { if (Player) Player.health = value; }
        }

        public float MaxHealth
        {
            get => Player ? Player.MaxHealth() : 0f;
            set { if (Player) Player.SetMaxHealth(value); }
        }

        public void Ban(string reason, TimeSpan duration = default)
        {
            long until = duration == default ? -1L : DateTimeOffset.UtcNow.Add(duration).ToUnixTimeSeconds();
            ServerUsers.Set(ulong.Parse(Id), ServerUsers.UserGroup.Banned, Name, reason, until);
            ServerUsers.Save();
            if (IsConnected)
                Kick(reason);
        }

        public void Unban()
        {
            ServerUsers.Remove(ulong.Parse(Id));
            ServerUsers.Save();
        }

        public void Heal(float amount) { if (Player) Player.Heal(amount); }
        public void Hurt(float amount) { if (Player) Player.Hurt(amount); }
        public void Kick(string reason) { if (Player) Player.Kick(reason, false); }
        public void Kill() { if (Player) Player.Die(null); }

        public void Rename(string name)
        {
            BasePlayer player = Player;
            if (!player)
                return;
            player.displayName = string.IsNullOrEmpty(name) ? player.displayName : name;
            if (player.net?.connection != null)
                player.net.connection.username = player.displayName;
            player.SendNetworkUpdateImmediate();
        }

        public void Teleport(float x, float y, float z) { if (Player) Player.Teleport(new Vector3(x, y, z)); }
        public void Teleport(GenericPosition position) => Teleport(position.X, position.Y, position.Z);

        public GenericPosition Position()
        {
            Vector3 position = Player ? Player.transform.position : Vector3.zero;
            return new GenericPosition(position.x, position.y, position.z);
        }

        public void Position(out float x, out float y, out float z)
        {
            GenericPosition position = Position();
            (x, y, z) = (position.X, position.Y, position.Z);
        }

        public void Message(string message, string prefix = null, params object[] args)
        {
            BasePlayer player = Player;
            if (player?.net?.connection == null || string.IsNullOrEmpty(message))
                return;
            message = Formatter.ToUnity(args.Length > 0 ? string.Format(message, args) : message);
            player.SendConsoleCommand("chat.add", 2, Id, prefix == null ? message : $"{prefix} {message}");
        }

        public void Reply(string message, string prefix = null, params object[] args)
        {
            if (LastCommand == CommandType.Chat)
            {
                Message(message, prefix, args);
                return;
            }
            BasePlayer player = Player;
            if (player?.net?.connection == null || string.IsNullOrEmpty(message))
                return;
            message = Formatter.ToPlaintext(args.Length > 0 ? string.Format(message, args) : message);
            player.ConsoleMessage(prefix == null ? message : $"{prefix} {message}");
        }

        public void Command(string command, params object[] args) { if (IsConnected) Player.SendConsoleCommand(command, args); }
        public bool HasPermission(string permission) => Permissions.UserHasPermission(Id, permission);
        public void GrantPermission(string permission) => Permissions.GrantUserPermission(Id, permission, null);
        public void RevokePermission(string permission) => Permissions.RevokeUserPermission(Id, permission);
        public bool BelongsToGroup(string group) => Permissions.UserHasGroup(Id, group);
        public void AddToGroup(string group) => Permissions.AddUserGroup(Id, group);
        public void RemoveFromGroup(string group) => Permissions.RemoveUserGroup(Id, group);
        public override bool Equals(object other) => other is IPlayer player && player.Id == Id;
        public override int GetHashCode() => Id.GetHashCode();
        public override string ToString() => $"{Name} ({Id})";
    }

    /// <summary>Консоль сервера або RCON: усі права, відповідь іде туди, звідки прийшла команда.</summary>
    public class ConsolePlayer : IPlayer
    {
        private readonly ConsoleSystem.Arg _arg;
        internal ConsolePlayer(ConsoleSystem.Arg arg) => _arg = arg;

        public object Object => null;
        public CommandType LastCommand { get => CommandType.Console; set { } }
        public string Name { get => "Server Console"; set { } }
        public string Id => "server_console";
        public string Address => "127.0.0.1";
        public int Ping => 0;
        public CultureInfo Language => CultureInfo.InstalledUICulture;
        public bool IsConnected => true;
        public bool IsSleeping => false;
        public bool IsServer => true;
        public bool IsAdmin => true;
        public bool IsBanned => false;
        public float Health { get; set; }
        public float MaxHealth { get; set; }
        public void Ban(string reason, TimeSpan duration = default) { }
        public void Unban() { }
        public void Heal(float amount) { }
        public void Hurt(float amount) { }
        public void Kick(string reason) { }
        public void Kill() { }
        public void Rename(string name) { }
        public void Teleport(float x, float y, float z) { }
        public void Teleport(GenericPosition position) { }
        public void Position(out float x, out float y, out float z) => x = y = z = 0f;
        public GenericPosition Position() => default;

        public void Message(string message, string prefix = null, params object[] args)
        {
            message = Formatter.ToPlaintext(args.Length > 0 ? string.Format(message, args) : message);
            message = prefix == null ? message : $"{prefix} {message}";
            if (_arg == null)
            {
                Debug.Log($"[{Host.Plugin?.Name}] {message}");
                return;
            }
            _arg.ReplyWith(string.IsNullOrEmpty(_arg.Reply) ? message : _arg.Reply + "\n" + message);
        }

        public void Reply(string message, string prefix = null, params object[] args) => Message(message, prefix, args);
        public void Command(string command, params object[] args) => ConsoleSystem.Run(ConsoleSystem.Option.Server, command, args);
        public bool HasPermission(string permission) => true;
        public void GrantPermission(string permission) { }
        public void RevokePermission(string permission) { }
        public bool BelongsToGroup(string group) => false;
        public void AddToGroup(string group) { }
        public void RemoveFromGroup(string group) { }
    }

    internal sealed class CovalenceServer : IServer
    {
        public string Name { get => ConVar.Server.hostname; set => ConVar.Server.hostname = value; }
        public ushort Port => (ushort)ConVar.Server.port;
        public string Version => Facepunch.BuildInfo.Current.Build.Number;
        public string Protocol => Rust.Protocol.printable;
        public int Players => BasePlayer.activePlayerList.Count;
        public int MaxPlayers { get => ConVar.Server.maxplayers; set => ConVar.Server.maxplayers = value; }
        public DateTime Time { get => TOD_Sky.Instance.Cycle.DateTime; set => TOD_Sky.Instance.Cycle.DateTime = value; }
        public CultureInfo Language => CultureInfo.InstalledUICulture;
        public void Command(string command, params object[] args) => ConsoleSystem.Run(ConsoleSystem.Option.Server, command, args);
        public void Save() => SaveRestore.Save(true);

        public void Broadcast(string message, string prefix = null, params object[] args)
        {
            message = Formatter.ToUnity(args.Length > 0 ? string.Format(message, args) : message);
            ConsoleNetwork.BroadcastToAllClients("chat.add", 2, 0, prefix == null ? message : $"{prefix} {message}");
        }
    }

    internal static class Text
    {
        internal static CultureInfo Culture(string language)
        {
            try
            {
                return CultureInfo.GetCultureInfo(language);
            }
            catch (CultureNotFoundException)
            {
                return CultureInfo.InvariantCulture;
            }
        }
    }
}

namespace Oxide.Core
{
    /// <summary>Рівні колонки для відповіді в консоль.</summary>
    public sealed class TextTable
    {
        private readonly List<string[]> _rows = new List<string[]>();
        private readonly List<string> _columns = new List<string>();

        public void AddColumn(string title) => _columns.Add(title);
        public void AddColumns(params string[] titles) => _columns.AddRange(titles);
        public void AddRow(params string[] values) => _rows.Add(values);

        public override string ToString()
        {
            int[] widths = _columns.Select((title, i) => _rows.Select(r => i < r.Length ? (r[i] ?? "").Length : 0).Concat(new[] { title.Length }).Max()).ToArray();
            StringBuilder text = new StringBuilder();
            foreach (string[] row in new[] { _columns.ToArray() }.Concat(_rows))
                text.AppendLine(string.Join("  ", row.Take(widths.Length).Select((v, i) => (v ?? "").PadRight(widths[i]))).TrimEnd());
            return text.ToString();
        }
    }
}
