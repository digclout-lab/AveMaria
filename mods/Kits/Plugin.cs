using KitsHarmony;
using Newtonsoft.Json.Linq;
using Oxide.Core;
using Oxide.Core.Plugins;
using System.Collections.Generic;
using Mod = KitsHarmony.Kits;

namespace Oxide.Plugins
{
    /// <summary>Звʼязок наборів з іншими модами: спільні права, оплата, споруди і виклики на кшталт GiveKit.</summary>
    [Info("Rust Kits", "k1lly0u", "4.6.0")]
    public sealed class Kits : RustPlugin
    {
        [PluginReference] private Plugin CopyPaste, Economics, ServerRewards;

        private void Init()
        {
            permission.RegisterPermission("kits.admin", this);
            Permissions.MoveToShared(permission, this);
            Mod.Start(this, permission);
            if (Mod.Instance != null)
                cmd.AddChatCommand(Mod.Instance.CommandName, this, (player, command, args) => Mod.Guard(k => k.cmdKit(player, command, args)));
        }

        private void OnServerInitialized() => Mod.Guard(k => k.WarnAboutMissingPlugins());
        private void Unload() => Mod.Stop();

        internal bool Has(string currency) => (currency == "Economics" ? Economics : ServerRewards) != null;

        internal bool Charge(BasePlayer player, string currency, int amount) => currency == "Economics"
            ? Economics != null && Economics.Call<bool>("Withdraw", player.UserIDString, (double)amount)
            : ServerRewards != null && ServerRewards.Call<bool>("TakePoints", player.userID.Get(), amount);

        internal void Refund(BasePlayer player, string currency, int amount)
        {
            if (currency == "Economics")
                Economics?.Call("Deposit", player.UserIDString, (double)amount);
            else if (currency == "ServerRewards")
                ServerRewards?.Call("AddPoints", player.userID.Get(), amount);
            else
                player.GiveItem(ItemManager.CreateByName("scrap", amount));
        }

        internal bool CanBuild => CopyPaste != null;

        /// <summary>Повертає причину відмови або null, якщо споруду поставлено.</summary>
        internal string Build(BasePlayer player, string file, string[] options) => CopyPaste == null
            ? "CopyPaste is not loaded"
            : CopyPaste.Call("TryPasteFromSteamId", player.userID.Get(), file, options) as string;

        internal static object Ask(string hook, BasePlayer player) => Interface.CallHook(hook, player);

        #region API
        [HookMethod("GiveKit")] public object GiveKit(BasePlayer player, string name) => Mod.Instance?.GiveKit(player, name);
        [HookMethod("IsKit")] public bool IsKit(string name) => Mod.Instance?.IsKit(name) == true;
        [HookMethod("isKit")] public bool IsKitOld(string name) => IsKit(name);
        [HookMethod("GetKitNames")] public void GetKitNames(List<string> list) => Mod.Instance?.GetKitNames(list);
        [HookMethod("GetAllKits")] public string[] GetAllKits() { List<string> list = new List<string>(); GetKitNames(list); return list.ToArray(); }
        [HookMethod("GetKitInfo")] public object GetKitInfo(string name) => Mod.Instance?.GetKitInfo(name);
        [HookMethod("GetKitObject")] public JObject GetKitObject(string name) => Mod.Instance?.GetKitObject(name);
        [HookMethod("GetKitImage")] public string GetKitImage(string name) => IsKit(name) ? Mod.Instance.GetKitImage(name) : string.Empty;
        [HookMethod("GetKitDescription")] public string GetKitDescription(string name) => IsKit(name) ? Mod.Instance.GetKitDescription(name) : string.Empty;
        [HookMethod("GetKitMaxUses")] public int GetKitMaxUses(string name) => IsKit(name) ? Mod.Instance.GetKitMaxUses(name) : 0;
        [HookMethod("GetKitCooldown")] public int GetKitCooldown(string name) => IsKit(name) ? Mod.Instance.GetKitCooldown(name) : 0;
        [HookMethod("GetPlayerKitUses")] public int GetPlayerKitUses(ulong player, string name) => Mod.Instance?.GetPlayerKitUses(player, name) ?? 0;
        [HookMethod("SetPlayerKitUses")] public void SetPlayerKitUses(ulong player, string name, int amount) => Mod.Instance?.SetPlayerKitUses(player, name, amount);
        [HookMethod("GetPlayerKitCooldown")] public double GetPlayerKitCooldown(ulong player, string name) => Mod.Instance?.GetPlayerKitCooldown(player, name) ?? 0;
        [HookMethod("SetPlayerCooldown")] public void SetPlayerCooldown(ulong player, string name, double seconds) => Mod.Instance?.SetPlayerCooldown(player, name, seconds);
        [HookMethod("CreateKitItems")] public IEnumerable<Item> CreateKitItems(string name) => Mod.Instance?.CreateKitItems(name);
        #endregion
    }
}
