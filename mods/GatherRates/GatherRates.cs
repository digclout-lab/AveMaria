using HarmonyLib;
using Newtonsoft.Json;
using Oxide.Core;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UnityEngine;

namespace Oxide.Plugins
{
    /// <summary>Множники добування ресурсів.</summary>
    [Info("Gather Rates", "Rust Server Manager PRO", "1.0.1")]
    [Description("Changes how many resources players and machines gather")]
    public sealed class GatherRates : RustPlugin
    {
        private const string AnyItem = "*", PermissionAdmin = "gatherrates.admin";

        public enum Source { None, Tool, Pickup, Crop, Quarry, Excavator, Survey }

        private sealed class Settings
        {
            [JsonProperty("Multipliers by source and item (* means every other item)", ObjectCreationHandling = ObjectCreationHandling.Replace)]
            public Dictionary<Source, Dictionary<string, float>> Rates = Sources.ToDictionary(s => s, s => new Dictionary<string, float> { [AnyItem] = 1f });

            [JsonProperty("Extra multiplier for players with permission (the highest one is used)", ObjectCreationHandling = ObjectCreationHandling.Replace)]
            public Dictionary<string, float> Bonuses = new Dictionary<string, float> { ["gatherrates.vip"] = 1f };
        }

        private static readonly Source[] Sources = Enum.GetValues(typeof(Source)).Cast<Source>().Where(s => s != Source.None).ToArray();
        private static GatherRates _instance;
        private static Source _source;
        private static BasePlayer _player;
        private Settings _settings;

        #region Setup
        protected override void LoadDefaultConfig() => _settings = new Settings();
        protected override void SaveConfig() => Config.WriteObject(_settings);

        protected override void LoadConfig()
        {
            base.LoadConfig();
            try
            {
                _settings = Config.ReadObject<Settings>() ?? new Settings();
            }
            catch (JsonException)
            {
                // Копію зіпсованого файлу вже збережено
                _settings = new Settings();
            }
            foreach (Source source in Sources)
                if (!_settings.Rates.ContainsKey(source))
                    _settings.Rates[source] = new Dictionary<string, float> { [AnyItem] = 1f };
            SaveConfig();
        }

        protected override void LoadDefaultMessages() => lang.RegisterMessages(new Dictionary<string, string>
        {
            ["Title"] = "Gather rates on this server:",
            ["Tool"] = "Tools",
            ["Pickup"] = "Picking up from the ground",
            ["Crop"] = "Harvesting plants",
            ["Quarry"] = "Quarries and pump jacks",
            ["Excavator"] = "Excavator",
            ["Survey"] = "Survey charges",
            ["Bonus"] = "Your personal bonus: x{0}",
            ["NoPermission"] = "You are not allowed to change the rates",
            ["Usage"] = "gather.rate <{0}> <item or *> <multiplier>. To remove an item: gather.rate tool wood default",
            ["UnknownItem"] = "There is no item {0}. Use its short name, for example metal.ore",
            ["Changed"] = "{0}, {1}: x{2}",
            ["Removed"] = "{0}, {1}: removed"
        }, this);

        private void Init()
        {
            _instance = this;
            permission.RegisterPermission(PermissionAdmin, this);
            foreach (string name in _settings.Bonuses.Keys)
                permission.RegisterPermission(name, this);
        }

        private void Unload()
        {
            _instance = null;
            _source = Source.None;
            _player = null;
        }
        #endregion

        #region Rates
        private string Text(string key, BasePlayer player, params object[] args) => string.Format(lang.GetMessage(key, this, player?.UserIDString), args);
        private static string Number(float value) => value.ToString("0.##", CultureInfo.InvariantCulture);

        private float Bonus(BasePlayer player)
        {
            float bonus = 1f;
            if (player != null)
                foreach (KeyValuePair<string, float> pair in _settings.Bonuses)
                    if (pair.Value > bonus && permission.UserHasPermission(player.UserIDString, pair.Key))
                        bonus = pair.Value;
            return bonus;
        }

        private int Scale(ItemDefinition item, int amount)
        {
            Dictionary<string, float> rates = _settings.Rates[_source];
            if (!rates.TryGetValue(item.shortname, out float rate) && !rates.TryGetValue(AnyItem, out rate))
                rate = 1f;
            rate *= Bonus(_player);
            if (rate == 1f || amount < 1)
                return amount;
            // Дробову частину віддаємо з відповідною ймовірністю: 1 × 1.5 дає то 1, то 2.
            // Менше одного не буває: частина коду гри не чекає порожнього предмета.
            double exact = Math.Min((double)amount * rate, int.MaxValue / 2);
            int whole = (int)exact;
            return Math.Max(1, UnityEngine.Random.value < exact - whole ? whole + 1 : whole);
        }

        [ChatCommand("gather")]
        private void ShowRates(BasePlayer player, string command, string[] args) => SendReply(player, Describe(player));

        private string Describe(BasePlayer player)
        {
            StringBuilder text = new StringBuilder(Text("Title", player));
            foreach (Source source in Sources)
                text.Append($"\n{Text(source.ToString(), player)}: " + string.Join(", ", _settings.Rates[source]
                    .OrderBy(r => r.Key != AnyItem)
                    .Select(r => r.Key == AnyItem ? "x" + Number(r.Value) : $"{ItemManager.FindItemDefinition(r.Key)?.displayName.english ?? r.Key} x{Number(r.Value)}")));
            float bonus = Bonus(player);
            if (bonus > 1f)
                text.Append("\n" + Text("Bonus", player, Number(bonus)));
            return text.ToString();
        }

        [ConsoleCommand("gather.rate")]
        private void ChangeRate(ConsoleSystem.Arg arg)
        {
            BasePlayer player = arg.Player();
            if (player && !player.IsAdmin && !permission.UserHasPermission(player.UserIDString, PermissionAdmin))
            {
                arg.ReplyWith(Text("NoPermission", player));
                return;
            }
            if (!arg.HasArgs(1))
            {
                arg.ReplyWith(Describe(player));
                return;
            }

            string item = arg.GetString(1, "").ToLower(), value = arg.GetString(2, "").ToLower();
            bool remove = value == "default" && item != AnyItem;
            float rate = 0f;
            if (!arg.HasArgs(3) || !Enum.TryParse(arg.GetString(0), true, out Source source) || !Sources.Contains(source)
                || !remove && !(float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out rate) && rate > 0f && rate <= 100000f))
            {
                arg.ReplyWith(Text("Usage", player, string.Join("|", Sources).ToLower()));
                return;
            }
            if (!remove && item != AnyItem && ItemManager.FindItemDefinition(item) == null)
            {
                arg.ReplyWith(Text("UnknownItem", player, item));
                return;
            }

            if (remove)
                _settings.Rates[source].Remove(item);
            else
                _settings.Rates[source][item] = rate;
            SaveConfig();
            arg.ReplyWith(remove ? Text("Removed", player, Text(source.ToString(), player), item) : Text("Changed", player, Text(source.ToString(), player), item, Number(rate)));
        }
        #endregion

        #region Game
        // Гра створює добутий предмет усередині цих методів, тому досить змінити кількість під час створення
        private static void Enter(Source source, BasePlayer player)
        {
            _source = _instance == null ? Source.None : source;
            _player = player;
        }

        private static void Leave()
        {
            _source = Source.None;
            _player = null;
        }

        [HarmonyPatch(typeof(ResourceDispenser), "GiveResourceFromItem")]
        private static class ToolPatch
        {
            private static void Prefix(BasePlayer entity) => Enter(Source.Tool, entity);
            private static void Finalizer() => Leave();
        }

        [HarmonyPatch(typeof(ResourceDispenser), "AssignFinishBonus")]
        private static class ToolBonusPatch
        {
            private static void Prefix(BasePlayer player) => Enter(Source.Tool, player);
            private static void Finalizer() => Leave();
        }

        [HarmonyPatch(typeof(CollectibleEntity), "DoPickup")]
        private static class PickupPatch
        {
            private static void Prefix(BasePlayer reciever) => Enter(Source.Pickup, reciever);
            private static void Finalizer() => Leave();
        }

        [HarmonyPatch(typeof(GrowableEntity), "GiveFruit", typeof(BasePlayer), typeof(int), typeof(bool), typeof(bool))]
        private static class CropPatch
        {
            private static void Prefix(BasePlayer player) => Enter(Source.Crop, player);
            private static void Finalizer() => Leave();
        }

        [HarmonyPatch(typeof(MiningQuarry), "ProcessResources")]
        private static class QuarryPatch
        {
            private static void Prefix() => Enter(Source.Quarry, null);
            private static void Finalizer() => Leave();
        }

        [HarmonyPatch(typeof(ExcavatorArm), "ProduceResources")]
        private static class ExcavatorPatch
        {
            private static void Prefix() => Enter(Source.Excavator, null);
            private static void Finalizer() => Leave();
        }

        [HarmonyPatch(typeof(SurveyCharge), "Explode")]
        private static class SurveyPatch
        {
            private static void Prefix() => Enter(Source.Survey, null);
            private static void Finalizer() => Leave();
        }

        [HarmonyPatch(typeof(ItemManager), nameof(ItemManager.Create), typeof(ItemDefinition), typeof(int), typeof(ulong), typeof(bool), typeof(ulong))]
        private static class CreatePatch
        {
            private static void Prefix(ItemDefinition template, ref int iAmount)
            {
                if (_source != Source.None && _instance != null && template != null)
                    iAmount = _instance.Scale(template, iAmount);
            }
        }

        /// <summary>Велику купу гра ділить на стаки і теж створює предмети: їх не множимо вдруге.</summary>
        [HarmonyPatch(typeof(Item), nameof(Item.SplitItem))]
        private static class SplitPatch
        {
            private static void Prefix(out Source __state)
            {
                __state = _source;
                _source = Source.None;
            }

            private static void Finalizer(Source __state) => _source = __state;
        }
        #endregion
    }
}
