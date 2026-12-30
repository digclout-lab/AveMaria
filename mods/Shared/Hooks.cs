using HarmonyLib;
using Oxide.Plugins;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace AveMaria.Mods
{
    /// <summary>Місце в грі, з якого викликається подія плагіна. Назва методу закінчується на Prefix або Postfix.</summary>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
    internal sealed class HookAttribute : Attribute
    {
        internal readonly string Hook, Method;
        internal readonly Type Type;
        internal readonly Type[] Arguments;

        internal HookAttribute(string hook, Type type, string method, params Type[] arguments)
        {
            Hook = hook;
            Type = type;
            Method = method;
            Arguments = arguments.Length == 0 ? null : arguments;
        }
    }

    /// <summary>Події гри. У грі змінюються лише ті місця, на які підписаний плагін мода.</summary>
    internal static class HookPatches
    {
        internal static void Apply(Harmony harmony, RustPlugin plugin)
        {
            HashSet<MethodInfo> done = new HashSet<MethodInfo>();
            foreach (MethodInfo patch in typeof(HookPatches).GetMethods(BindingFlags.Static | BindingFlags.NonPublic))
            {
                foreach (HookAttribute hook in patch.GetCustomAttributes<HookAttribute>())
                {
                    if (!plugin.HasHook(hook.Hook))
                        continue;
                    MethodInfo target = AccessTools.Method(hook.Type, hook.Method, hook.Arguments);
                    if (target != null && patch.GetCustomAttributes<HookAttribute>().Count() > 1 && !done.Add(target))
                        continue; // одне місце гри може служити кільком подіям
                    if (target == null)
                    {
                        // Оновлення гри прибрало метод: решта мода працює далі
                        Debug.LogError($"[{plugin.Name}] {hook.Hook}: the game no longer has {hook.Type.Name}.{hook.Method}");
                        continue;
                    }
                    HarmonyMethod method = new HarmonyMethod(patch);
                    bool prefix = patch.Name.EndsWith("Prefix");
                    harmony.Patch(target, prefix ? method : null, prefix ? null : method);
                }
            }
        }

        private static object Call(string hook, params object[] args) => Host.Plugin?.CallOwn(hook, args);

        [Hook("OnServerSave", typeof(SaveRestore), nameof(SaveRestore.Save), typeof(string), typeof(bool))]
        private static void ServerSavePrefix() => Call("OnServerSave");

        [Hook("OnEntitySpawned", typeof(BaseNetworkable), nameof(BaseNetworkable.Spawn))]
        private static void SpawnPostfix(BaseNetworkable __instance) => Call("OnEntitySpawned", __instance);

        [Hook("OnMaxStackable", typeof(Item), nameof(Item.MaxStackable))]
        private static void MaxStackablePostfix(Item __instance, ref int __result)
        {
            if (!(Call("OnMaxStackable", __instance) is int size))
                return;
            // Обмеження самого контейнера лишається: слот для модуля зброї тримає один предмет
            ItemContainer parent = __instance.parent;
            if (parent != null && parent.maxStackSize > 0)
                size = parent.allowItemsToIncreaseToMaxStackSize ? Mathf.Max(size, parent.maxStackSize) : Mathf.Min(size, parent.maxStackSize);
            __result = size;
        }

        [Hook("OnOvenToggle", typeof(BaseOven), "SVSwitch")]
        private static bool OvenTogglePrefix(BaseOven __instance, BaseEntity.RPCMessage msg)
        {
            // Гравець міг натиснути двічі: гра не зважає на «увімкнути» для вже увімкненої печі
            long position = msg.read.Position;
            bool on = msg.read.Bit();
            msg.read.Position = position;
            if (on == __instance.IsOn())
                return true;
            // Замок перевіряє сама гра, тому для чужої замкненої печі подію не викликаємо
            BaseLock padlock = __instance.GetLock() as BaseLock;
            if (padlock && !padlock.GetPlayerLockPermission(msg.player))
                return true;
            return Call("OnOvenToggle", __instance, msg.player) == null;
        }

        [Hook("OnPlayerConnected", typeof(BasePlayer), nameof(BasePlayer.PlayerInit))]
        private static void PlayerInitPostfix(BasePlayer __instance) => Call("OnPlayerConnected", __instance);

        [Hook("OnPlayerDisconnected", typeof(BasePlayer), nameof(BasePlayer.OnDisconnected))]
        private static void DisconnectedPrefix(BasePlayer __instance) => Call("OnPlayerDisconnected", __instance, "Disconnected");
    }
}
