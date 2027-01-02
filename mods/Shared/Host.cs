using HarmonyLib;
using Oxide.Core;
using Oxide.Core.Plugins;
using Oxide.Plugins;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace RustServerManager.Mods
{
    /// <summary>Точка входу: гра створює цей клас, коли завантажує мод. У кожному моді рівно один плагін.</summary>
    public sealed class Host : IHarmonyModHooks
    {
        internal static RustPlugin Plugin { get; private set; }
        private static Harmony _harmony;

        public void OnLoaded(OnHarmonyModLoadedArgs args)
        {
            // Мод увімкнули на працюючому сервері. Під час запуску сервера чекаємо OpenConnection.
            if (CommunityEntity.ServerInstance != null && Network.Net.sv != null && Network.Net.sv.IsConnected())
                Start(false);
        }

        public void OnUnloaded(OnHarmonyModUnloadedArgs args) => Stop();

        internal static void Start(bool serverStarting)
        {
            if (Plugin != null)
                return;

            Type type = typeof(Host).Assembly.GetTypes().Single(t => t.GetCustomAttribute<InfoAttribute>() != null);
            RustPlugin plugin = (RustPlugin)Activator.CreateInstance(type, true);
            try
            {
                Plugin = plugin;
                Storage.ImportFromOxide(plugin.Name);
                Runner.Create();
                plugin.Setup();
                plugin.CallOwn("Init");
                CommandTable.Register(plugin);
                Bus.Join(plugin);
                plugin.CallOwn("Loaded");

                _harmony = new Harmony("rsmpro." + plugin.Name);
                HookPatches.Apply(_harmony, plugin);
                plugin.IsLoaded = true;
                CheckWipe(plugin);
                plugin.CallOwn("OnServerInitialized", serverStarting);
                Debug.Log($"[{plugin.Name}] v{plugin.Version} loaded");
            }
            catch (Exception e)
            {
                Debug.LogError($"[{plugin.Name}] Failed to start: {(e as TargetInvocationException)?.InnerException ?? e}");
                Stop();
            }
        }

        internal static void Stop()
        {
            RustPlugin plugin = Plugin;
            if (plugin == null)
                return;

            plugin.CallOwn("Unload");
            plugin.IsLoaded = false;
            _harmony?.UnpatchAll(_harmony.Id);
            _harmony = null;
            CommandTable.Clear();
            Bus.Leave(plugin);
            Runner.Remove();
            Plugin = null;
        }

        /// <summary>Новий вайп видно з того, що в збереженні світу змінився WipeId.</summary>
        private static void CheckWipe(RustPlugin plugin)
        {
            string current = SaveRestore.WipeId, previous = Storage.ReadText("wipe.txt");
            if (string.IsNullOrEmpty(current) || previous == current)
                return;
            Storage.WriteText("wipe.txt", current);
            if (previous != null)
                plugin.CallOwn("OnNewSave", string.Empty);
        }
    }

    [HarmonyPatch(typeof(ServerMgr), nameof(ServerMgr.OpenConnection))]
    internal static class ServerReadyPatch
    {
        private static void Postfix() => Host.Start(true);
    }

    [HarmonyPatch(typeof(ServerMgr), "Shutdown")]
    internal static class ShutdownPatch
    {
        private static void Prefix()
        {
            Host.Plugin?.CallOwn("OnServerShutdown");
            Host.Stop();
        }
    }

    /// <summary>
    /// Моди живуть в окремих збірках і не бачать типів одне одного, тому знаходять себе через спільний словник процесу.
    /// Через нього йдуть лише типи .NET та гри.
    /// </summary>
    internal static class Bus
    {
        private const string Key = "RustServerManager.Mods.Bus";
        private static Dictionary<string, Func<string, object[], object>> _all;

        private static Dictionary<string, Func<string, object[], object>> All
        {
            get
            {
                if (_all != null)
                    return _all;
                _all = AppDomain.CurrentDomain.GetData(Key) as Dictionary<string, Func<string, object[], object>>;
                if (_all == null)
                    AppDomain.CurrentDomain.SetData(Key, _all = new Dictionary<string, Func<string, object[], object>>());
                return _all;
            }
        }

        private static readonly Dictionary<string, Plugin> Known = new Dictionary<string, Plugin>();

        internal static void Join(RustPlugin plugin)
        {
            Known.Clear();
            Known[plugin.Name] = plugin;
            All[plugin.Name] = plugin.Receive;
            plugin.FillReferences();
            Announce("$joined", plugin.Name);
        }

        internal static void Leave(RustPlugin plugin)
        {
            All.Remove(plugin.Name);
            Announce("$left", plugin.Name);
            Known.Clear();
        }

        private static void Announce(string what, string name)
        {
            foreach (KeyValuePair<string, Func<string, object[], object>> other in All.ToArray())
                if (other.Key != name)
                    other.Value(what, new object[] { name });
        }

        internal static Plugin Find(string name)
        {
            if (Known.TryGetValue(name, out Plugin plugin))
                return plugin;
            if (All.TryGetValue(name, out var call))
                return Known[name] = new RemotePlugin(name, call);
            return name == ImageStore.PluginName ? ImageStore.Instance : null;
        }

        internal static void Forget(string name) => Known.Remove(name);

        internal static IEnumerable<Plugin> Plugins => All.Keys.ToArray().Select(Find);

        /// <summary>Питає всі моди. Перемагає остання непорожня відповідь, як в uMod.</summary>
        internal static object Broadcast(string hook, object[] args)
        {
            object result = null;
            // Під час виклику мод може зникнути, тому обходимо копію, якщо модів кілька
            if (All.Count == 1)
            {
                foreach (var call in All.Values)
                    return call(hook, args);
            }
            foreach (var call in All.Values.ToArray())
                result = call(hook, args) ?? result;
            return result;
        }
    }

    /// <summary>Інший мод, викликаний через спільний словник.</summary>
    internal sealed class RemotePlugin : Plugin
    {
        private readonly Func<string, object[], object> _call;

        internal RemotePlugin(string name, Func<string, object[], object> call)
        {
            Name = Title = name;
            _call = call;
            Author = call("$author", null) as string;
            Version = VersionNumber.Parse(call("$version", null) as string);
            IsLoaded = true;
        }

        public override object CallHook(string hook, params object[] args) => _call(hook, args);
    }

    /// <summary>Виконує таймери й відкладені дії в основному потоці гри.</summary>
    internal sealed class Runner : MonoBehaviour
    {
        internal static Runner Instance { get; private set; }
        internal static readonly List<Timer> Timers = new List<Timer>();
        private static readonly Queue<Action> Next = new Queue<Action>();

        internal static void Create()
        {
            GameObject holder = new GameObject("RustServerManager." + Host.Plugin.Name);
            DontDestroyOnLoad(holder);
            Instance = holder.AddComponent<Runner>();
        }

        internal static void Remove()
        {
            foreach (Timer timer in Timers)
                timer.Stop();
            Timers.Clear();
            lock (Next)
                Next.Clear();
            if (Instance)
                Destroy(Instance.gameObject);
            Instance = null;
        }

        internal static void NextTick(Action action)
        {
            lock (Next)
                Next.Enqueue(action);
        }

        private void Update()
        {
            int count;
            lock (Next)
                count = Next.Count;
            for (; count > 0; count--)
            {
                Action action;
                lock (Next)
                {
                    if (Next.Count == 0)
                        break;
                    action = Next.Dequeue();
                }
                Run(action);
            }

            float now = Time.realtimeSinceStartup;
            for (int i = 0; i < Timers.Count; i++)
                Timers[i].Tick(now);
            Timers.RemoveAll(t => t.Destroyed);
        }

        internal static void Run(Action action)
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                Debug.LogError($"[{Host.Plugin?.Name}] {e}");
            }
        }
    }
}
