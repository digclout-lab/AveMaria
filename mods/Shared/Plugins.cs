using RustServerManager.Mods;
using Oxide.Core;
using Oxide.Core.Configuration;
using Oxide.Core.Libraries;
using Oxide.Core.Libraries.Covalence;
using Oxide.Core.Plugins;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using UnityEngine;

namespace Oxide.Core.Plugins
{
    [AttributeUsage(AttributeTargets.Method)]
    public sealed class HookMethodAttribute : Attribute
    {
        public string Name { get; }
        public HookMethodAttribute(string name) => Name = name;
    }

    /// <summary>Плагін цього мода або посилання на плагін іншого мода.</summary>
    public abstract class Plugin
    {
        public string Name { get; internal set; }
        public string Title { get; internal set; }
        public string Author { get; internal set; }
        public string Description { get; internal set; }
        public VersionNumber Version { get; internal set; }
        public bool IsLoaded { get; internal set; }
        public bool IsCorePlugin => false;
        public string Filename => Name + ".dll";
        public PluginManager Manager => IsLoaded ? Interface.Oxide.RootPluginManager : null;

        // uMod вимірює так час роботи плагіна
        public void TrackStart() { }
        public void TrackEnd() { }

        /// <summary>Замість перевірки на null: if (Clans)</summary>
        public static implicit operator bool(Plugin plugin) => plugin != null;

        public abstract object CallHook(string hook, params object[] args);
        public object Call(string hook, params object[] args) => CallHook(hook, args);
        public T Call<T>(string hook, params object[] args) => Cast<T>(CallHook(hook, args));

        internal static T Cast<T>(object value)
        {
            if (value is T same)
                return same;
            if (value == null)
                return default;
            return HookMethod.IsNumber(value.GetType()) && HookMethod.IsNumber(typeof(T)) ? (T)Convert.ChangeType(value, typeof(T)) : default;
        }
    }

    /// <summary>Метод плагіна, який можна викликати за назвою. Для частих подій гри виклик скомпільовано, а не через Invoke.</summary>
    internal sealed class HookMethod
    {
        internal readonly MethodInfo Method;
        private readonly ParameterInfo[] _parameters;
        private readonly Func<object, object[], object> _call;

        internal HookMethod(MethodInfo method)
        {
            Method = method;
            _parameters = method.GetParameters();
            _call = _parameters.Any(p => p.ParameterType.IsByRef) ? (Func<object, object[], object>)method.Invoke : Compile(method, _parameters);
        }

        private static Func<object, object[], object> Compile(MethodInfo method, ParameterInfo[] parameters)
        {
            ParameterExpression target = Expression.Parameter(typeof(object)), args = Expression.Parameter(typeof(object[]));
            Expression call = Expression.Call(method.IsStatic ? null : Expression.Convert(target, method.DeclaringType), method,
                parameters.Select((p, i) => Expression.Convert(Expression.ArrayIndex(args, Expression.Constant(i)), p.ParameterType)));
            call = method.ReturnType == typeof(void)
                ? Expression.Block(call, Expression.Constant(null))
                : (Expression)Expression.Convert(call, typeof(object));
            return Expression.Lambda<Func<object, object[], object>>(call, target, args).Compile();
        }

        internal static bool IsNumber(Type type) => type.IsPrimitive && type != typeof(bool) && type != typeof(char);

        /// <summary>0: не підходить, 1: підходить, 2: типи збігаються точно. Зайві аргументи події плагін може не оголошувати.</summary>
        internal int Match(object[] args)
        {
            int count = args?.Length ?? 0, score = count == _parameters.Length ? 2 : 1;
            for (int i = 0; i < _parameters.Length; i++)
            {
                Type type = _parameters[i].ParameterType;
                if (type.IsByRef)
                    type = type.GetElementType();
                if (i >= count)
                {
                    score = 1;
                    continue;
                }
                object value = args[i];
                if (value == null)
                {
                    if (type.IsValueType && Nullable.GetUnderlyingType(type) == null)
                        return 0;
                }
                else if (value.GetType() != type)
                {
                    if (!type.IsInstanceOfType(value) && !(IsNumber(type) && IsNumber(value.GetType())))
                        return 0;
                    score = 1;
                }
            }
            return score;
        }

        internal object Invoke(object target, object[] args)
        {
            object[] full = args;
            bool fits = args != null && args.Length == _parameters.Length;
            for (int i = 0; fits && i < args.Length; i++)
                fits = args[i] == null || !IsNumber(_parameters[i].ParameterType) || args[i].GetType() == _parameters[i].ParameterType;

            if (!fits)
            {
                full = new object[_parameters.Length];
                for (int i = 0; i < full.Length; i++)
                {
                    Type type = _parameters[i].ParameterType;
                    if (args != null && i < args.Length)
                        full[i] = args[i] != null && IsNumber(type) && args[i].GetType() != type ? Convert.ChangeType(args[i], type) : args[i];
                    else if (_parameters[i].HasDefaultValue)
                        full[i] = _parameters[i].DefaultValue;
                    else if (type.IsValueType)
                        full[i] = Activator.CreateInstance(type);
                }
            }

            object result = _call(target, full);
            // Повертаємо значення ref і out тому, хто викликав
            if (!ReferenceEquals(full, args) && args != null)
                for (int i = 0; i < args.Length && i < full.Length; i++)
                    if (_parameters[i].ParameterType.IsByRef)
                        args[i] = full[i];
            return result;
        }
    }
}

namespace Oxide.Plugins
{
    [AttributeUsage(AttributeTargets.Class)]
    public sealed class InfoAttribute : Attribute
    {
        public string Title { get; }
        public string Author { get; }
        public VersionNumber Version { get; }
        public int ResourceId { get; set; }

        public InfoAttribute(string title, string author, string version)
        {
            Title = title;
            Author = author;
            Version = VersionNumber.Parse(version);
        }
    }

    [AttributeUsage(AttributeTargets.Class)]
    public sealed class DescriptionAttribute : Attribute
    {
        public string Description { get; }
        public DescriptionAttribute(string description) => Description = description;
    }

    [AttributeUsage(AttributeTargets.Field)]
    public sealed class PluginReferenceAttribute : Attribute
    {
        public string Name { get; }
        public PluginReferenceAttribute(string name = null) => Name = name;
    }

    /// <summary>Власний патч плагіна. Його застосовує HarmonyLoader разом із модом, тому тут це лише позначка.</summary>
    [AttributeUsage(AttributeTargets.Class)]
    public sealed class AutoPatchAttribute : Attribute { }

    [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
    public sealed class ChatCommandAttribute : Attribute
    {
        public string Command { get; }
        public ChatCommandAttribute(string command) => Command = command;
    }

    [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
    public sealed class ConsoleCommandAttribute : Attribute
    {
        public string Command { get; }
        public ConsoleCommandAttribute(string command) => Command = command;
    }

    [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
    public sealed class CommandAttribute : Attribute
    {
        public string[] Commands { get; }
        public CommandAttribute(params string[] commands) => Commands = commands;
    }

    [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
    public sealed class PermissionAttribute : Attribute
    {
        public string[] Permission { get; }
        public PermissionAttribute(params string[] permission) => Permission = permission;
    }

    public class Timer
    {
        private Action _callback;
        private float _next;

        public float Delay { get; private set; }
        public int Repetitions { get; private set; }
        public bool Destroyed { get; private set; }

        internal Timer(int repetitions, float delay, Action callback)
        {
            _callback = callback;
            Reset(delay, repetitions);
        }

        /// <summary>Відлік починається спочатку. repetitions 0: без кінця.</summary>
        public void Reset(float delay = -1f, int repetitions = 1)
        {
            if (delay >= 0f)
                Delay = delay;
            Repetitions = repetitions;
            _next = Time.realtimeSinceStartup + Delay;
            Destroyed = false;
            if (!Runner.Timers.Contains(this))
                Runner.Timers.Add(this);
        }

        public bool Destroy()
        {
            bool alive = !Destroyed;
            Destroyed = true;
            return alive;
        }

        public bool DestroyToPool() => Destroy();
        internal void Stop() => Destroyed = true;
        public Action Callback => _callback;

        internal void Tick(float now)
        {
            if (Destroyed || now < _next)
                return;
            _next = now + Delay;
            if (Repetitions > 0 && --Repetitions == 0)
                Destroyed = true;
            Runner.Run(_callback);
        }
    }

    public sealed class PluginTimers
    {
        public Timer Once(float seconds, Action callback) => new Timer(1, seconds, callback);
        public Timer In(float seconds, Action callback) => new Timer(1, seconds, callback);
        public Timer Every(float seconds, Action callback) => new Timer(0, seconds, callback);
        public Timer Repeat(float seconds, int repetitions, Action callback) => new Timer(repetitions, seconds, callback);

        public void Destroy(ref Timer timer)
        {
            timer?.Destroy();
            timer = null;
        }
    }

    /// <summary>Словник, який для відсутнього ключа повертає порожнє значення.</summary>
    public class Hash<TKey, TValue> : Dictionary<TKey, TValue>
    {
        public Hash() { }
        public Hash(IEqualityComparer<TKey> comparer) : base(comparer) { }

        public new TValue this[TKey key]
        {
            get => TryGetValue(key, out TValue value) ? value : default;
            set => base[key] = value;
        }
    }

    public sealed class PluginList
    {
        public Plugin Find(string name) => Bus.Find(name);
        public bool Exists(string name) => Bus.Find(name) != null;
        public Plugin[] GetAll() => Bus.Plugins.ToArray();
        public PluginManager PluginManager => Interface.Oxide.RootPluginManager;
    }

    public abstract class RustPlugin : Plugin
    {
        private readonly Dictionary<string, List<HookMethod>> _methods = new Dictionary<string, List<HookMethod>>();
        private readonly HashSet<string> _unsubscribed = new HashSet<string>();
        private readonly HashSet<string> _failed = new HashSet<string>();

        public DynamicConfigFile Config { get; private set; }
        public bool HasConfig { get; protected set; }

        protected readonly PluginTimers timer = new PluginTimers();
        protected readonly PluginList plugins = new PluginList();
        protected Command cmd => Library.Find<Command>();
        protected Permission permission => Library.Find<Permission>();
        protected Lang lang => Library.Find<Lang>();
        protected WebRequests webrequest => Library.Find<WebRequests>();
        protected Covalence covalence => Library.Find<Covalence>();
        protected RustServer Server => RustServer.Instance;
        protected RustPlayer Player => RustPlayer.Instance;
        protected RustServer rust => RustServer.Instance;

        protected RustPlugin()
        {
            InfoAttribute info = GetType().GetCustomAttribute<InfoAttribute>();
            Name = GetType().Name;
            Title = info.Title;
            Author = info.Author;
            Version = info.Version;
            Description = GetType().GetCustomAttribute<DescriptionAttribute>()?.Description;

            for (Type type = GetType(); type != typeof(RustPlugin) && type != typeof(CovalencePlugin); type = type.BaseType)
            {
                foreach (MethodInfo method in type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (method.IsGenericMethodDefinition || method.IsSpecialName || method.GetParameters().Any(p => p.ParameterType.IsPointer))
                        continue;
                    string name = method.GetCustomAttribute<HookMethodAttribute>()?.Name ?? method.Name;
                    // Статичні методи uMod подіями не вважає: Clans через такий сам розсилає OnClanMemberJoined
                    if (method.IsStatic && (name.StartsWith("On") || name.StartsWith("Can")) && !method.IsDefined(typeof(HookMethodAttribute)))
                        continue;
                    if (!_methods.TryGetValue(name, out List<HookMethod> list))
                        _methods[name] = list = new List<HookMethod>();
                    list.Add(null);
                    list[list.Count - 1] = new HookMethod(method);
                }
            }
        }

        internal void Setup()
        {
            Config = new DynamicConfigFile(Path.Combine(Storage.Root, "config.json"));
            if (Overrides(nameof(LoadDefaultConfig)) || Overrides(nameof(LoadConfig)))
            {
                HasConfig = true;
                LoadConfig();
            }
            LoadDefaultMessages();
        }

        private bool Overrides(string name) =>
            GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic, null, Type.EmptyTypes, null)?.DeclaringType != typeof(RustPlugin);

        protected virtual void LoadConfig()
        {
            if (!Config.Exists())
            {
                LoadDefaultConfig();
                SaveConfig();
            }

            try
            {
                if (Config.Exists())
                    Config.Load();
            }
            catch (Exception e)
            {
                PrintError($"config.json could not be read: {e.Message}");
            }
        }

        protected virtual void LoadDefaultConfig() { }
        protected virtual void SaveConfig() => Config.Save();
        protected virtual void LoadDefaultMessages() { }

        #region Calls
        internal bool HasHook(string name) => _methods.ContainsKey(name);
        internal IEnumerable<MethodInfo> Methods => _methods.Values.SelectMany(list => list).Select(hook => hook.Method);

        public override object CallHook(string hook, params object[] args) => CallOwn(hook, args);

        /// <summary>Виклики від інших модів.</summary>
        internal object Receive(string hook, object[] args)
        {
            switch (hook)
            {
                case "$author":
                    return Author;
                case "$version":
                    return Version.ToString();
                case "$joined":
                    FillReferences();
                    return CallOwn("OnPluginLoaded", Bus.Find((string)args[0]));
                case "$left":
                    Plugin gone = Bus.Find((string)args[0]) ?? null;
                    Bus.Forget((string)args[0]);
                    FillReferences();
                    CommandTable.RegisterShared();
                    return gone == null ? null : CallOwn("OnPluginUnloaded", gone);
                default:
                    return CallOwn(hook, Oxide.Core.Libraries.Covalence.Players.Localize(args));
            }
        }

        /// <summary>Помилка в плагіні не повинна зупиняти код гри.</summary>
        internal object CallOwn(string hook, params object[] args)
        {
            if (!_methods.TryGetValue(hook, out List<HookMethod> list) || _unsubscribed.Contains(hook))
                return null;

            object result = null;
            bool exact = false;
            if (list.Count > 1)
                foreach (HookMethod method in list)
                    exact |= method.Match(args) == 2;

            for (int i = 0; i < list.Count; i++)
            {
                int match = list[i].Match(args);
                if (match == 0 || (exact && match != 2))
                    continue;
                try
                {
                    result = list[i].Invoke(this, args) ?? result;
                }
                catch (Exception e)
                {
                    Debug.LogError($"[{Name}] {hook}: {(e as TargetInvocationException)?.InnerException ?? e}");
                }
            }
            return result;
        }

        protected void Subscribe(string hook) => _unsubscribed.Remove(hook);
        protected void Unsubscribe(string hook) => _unsubscribed.Add(hook);

        internal void FillReferences()
        {
            for (Type type = GetType(); type != typeof(RustPlugin); type = type.BaseType)
                foreach (FieldInfo field in type.GetFields(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    if (field.GetCustomAttribute<PluginReferenceAttribute>() is PluginReferenceAttribute reference)
                        field.SetValue(field.IsStatic ? null : this, Bus.Find(reference.Name ?? field.Name));
        }
        #endregion

        #region Helpers
        private static string Text(string text, object[] args) => args == null || args.Length == 0 ? text : string.Format(text, args);

        protected void Puts(string text, params object[] args) => Debug.Log($"[{Name}] {Text(text, args)}");
        protected void Log(string text, params object[] args) => Puts(text, args);
        protected void PrintWarning(string text, params object[] args) => Debug.LogWarning($"[{Name}] {Text(text, args)}");
        protected void LogWarning(string text, params object[] args) => PrintWarning(text, args);
        protected void PrintError(string text, params object[] args) => Debug.LogError($"[{Name}] {Text(text, args)}");
        protected void LogError(string text, params object[] args) => PrintError(text, args);

        protected void LogToFile(string name, string text, Plugin plugin, bool datedFilename = true, bool timestampPrefix = false)
        {
            string folder = Path.Combine(Storage.Root, "logs");
            Directory.CreateDirectory(folder);
            File.AppendAllText(Path.Combine(folder, name.ToLower() + (datedFilename ? $"-{DateTime.Now:yyyy-MM-dd}" : "") + ".txt"),
                (timestampPrefix ? $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} " : "") + text + Environment.NewLine);
        }

        protected void NextTick(Action action) => Runner.NextTick(action);
        protected void NextFrame(Action action) => Runner.NextTick(action);

        protected void SendReply(BasePlayer player, string text, params object[] args) => PrintToChat(player, text, args);
        protected void SendReply(ConsoleSystem.Arg arg, string text, params object[] args) => arg.ReplyWith(Text(text, args));
        protected void SendWarning(ConsoleSystem.Arg arg, string text, params object[] args) => arg.ReplyWith(Text(text, args));
        protected void SendError(ConsoleSystem.Arg arg, string text, params object[] args) => arg.ReplyWith(Text(text, args));

        protected void PrintToChat(BasePlayer player, string text, params object[] args)
        {
            if (player?.net?.connection != null)
                player.SendConsoleCommand("chat.add", 2, 0, Text(text, args));
        }

        protected void PrintToChat(string text, params object[] args) => ConsoleNetwork.BroadcastToAllClients("chat.add", 2, 0, Text(text, args));

        protected void PrintToConsole(BasePlayer player, string text, params object[] args)
        {
            if (player?.net?.connection != null)
                player.SendConsoleCommand("echo", Text(text, args));
        }

        protected void PrintToConsole(string text, params object[] args) => ConsoleNetwork.BroadcastToAllClients("echo", Text(text, args));

        protected void ForcePlayerPosition(BasePlayer player, Vector3 position) => player.Teleport(position);

        protected void AddCovalenceCommand(string command, string method, string permission = null) => AddCovalenceCommand(new[] { command }, method, permission);
        protected void AddCovalenceCommand(string[] commands, string method, string permission) => AddCovalenceCommand(commands, method, permission == null ? null : new[] { permission });

        protected void AddCovalenceCommand(string[] commands, string method, string[] permissions = null)
        {
            foreach (string command in commands)
                CommandTable.AddUniversal(command, permissions, (player, name, args) => CallOwn(method, player, name, args));
        }

        protected void AddUniversalCommand(string command, string method, string permission = null) => AddCovalenceCommand(command, method, permission);
        protected void AddUniversalCommand(string[] commands, string method, string permission) => AddCovalenceCommand(commands, method, permission);
        #endregion
    }

    public abstract class CovalencePlugin : RustPlugin
    {
        protected IServer server => covalence.Server;
        protected IPlayerManager players => covalence.Players;
        protected string game => "Rust";
    }

    /// <summary>Команди, які плагін додає під час роботи.</summary>
    public sealed class Command : Library
    {
        internal Command() { }

        public void AddChatCommand(string name, Plugin plugin, string method) =>
            CommandTable.AddChat(name, (player, command, args) => plugin.CallHook(method, player, command, args));

        public void AddChatCommand(string name, Plugin plugin, Action<BasePlayer, string, string[]> callback) => CommandTable.AddChat(name, callback);

        public void AddConsoleCommand(string name, Plugin plugin, string method) =>
            CommandTable.AddConsole(name, arg => plugin.CallHook(method, arg));

        public void AddConsoleCommand(string name, Plugin plugin, Func<ConsoleSystem.Arg, bool> callback) => CommandTable.AddConsole(name, arg => callback(arg));
        public void RemoveChatCommand(string name, Plugin plugin) => CommandTable.RemoveChat(name);
        public void RemoveConsoleCommand(string name, Plugin plugin) => CommandTable.RemoveConsole(name);
    }

    public sealed class RustServer
    {
        internal static readonly RustServer Instance = new RustServer();

        public void Broadcast(string message, string prefix, ulong userId = 0) => ConsoleNetwork.BroadcastToAllClients("chat.add", 2, userId, string.IsNullOrEmpty(prefix) ? message : $"{prefix}: {message}");
        public void Broadcast(string message, ulong userId = 0) => Broadcast(message, null, userId);
        public void Command(string command, params object[] args)
        {
            // Плагін для uMod вмикає себе заново або вимикає. Робимо це після його власного коду, а не посеред нього.
            string[] words = command.Split(' ');
            if (words.Length == 2 && (words[0] == "o.reload" || words[0] == "o.unload"))
                ServerMgr.Instance.Invoke(() => ConsoleSystem.Run(ConsoleSystem.Option.Server, words[0] == "o.reload" ? "harmony.load" : "harmony.unload", words[1]), 0.1f);
            else
                ConsoleSystem.Run(ConsoleSystem.Option.Server, command, args);
        }
        public void RunServerCommand(string command, params object[] args) => Command(command, args);
        public void RunClientCommand(BasePlayer player, string command, params object[] args) => player.SendConsoleCommand(command, args);
        public void SendChatMessage(BasePlayer player, string name, string message = null, string userId = "0") =>
            player.SendConsoleCommand("chat.add", 2, userId, message == null ? name : $"{name}: {message}");
        public BasePlayer FindPlayer(string nameOrId) => BasePlayer.FindAwakeOrSleeping(nameOrId);
    }

    public sealed class RustPlayer
    {
        internal static readonly RustPlayer Instance = new RustPlayer();

        public void Message(BasePlayer player, string message, string prefix, ulong userId = 0, params object[] args)
        {
            if (player?.net?.connection == null || string.IsNullOrEmpty(message))
                return;
            message = args.Length > 0 ? string.Format(message, args) : message;
            player.SendConsoleCommand("chat.add", 2, userId, string.IsNullOrEmpty(prefix) ? message : $"{prefix}: {message}");
        }

        public void Message(BasePlayer player, string message, ulong userId = 0) => Message(player, message, null, userId);
        public void Reply(BasePlayer player, string message, ulong userId = 0) => Message(player, message, null, userId);
        public BasePlayer FindById(ulong id) => BasePlayer.FindByID(id) ?? BasePlayer.FindSleeping(id);
        public BasePlayer FindById(string id) => ulong.TryParse(id, out ulong number) ? FindById(number) : null;
        public BasePlayer Find(string nameOrId) => BasePlayer.FindAwakeOrSleeping(nameOrId);
        public bool IsAdmin(BasePlayer player) => player.IsAdmin;
    }
}
