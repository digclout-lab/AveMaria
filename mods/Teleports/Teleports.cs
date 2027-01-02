using Newtonsoft.Json;
using Oxide.Core;
using Oxide.Core.Plugins;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace Oxide.Plugins
{
    /// <summary>Телепорт: домівки, запити до гравців, місця сервера, мирні міста.</summary>
    [Info("Teleports", "Rust Server Manager PRO", "1.0.1")]
    [Description("Homes, player requests, warps and town teleports with cooldowns, limits and prices")]
    public sealed class Teleports : RustPlugin
    {
        private const string PermissionHome = "teleports.home", PermissionRequest = "teleports.tpr", PermissionWarp = "teleports.warp",
            PermissionTown = "teleports.town", PermissionBack = "teleports.back", PermissionAdmin = "teleports.admin";

        public enum Kind { Home, Request, Warp, Town, Back }

        #region Settings
        private sealed class Limits
        {
            [JsonProperty("Wait before the teleport, seconds")] public float Countdown = 15f;
            [JsonProperty("Cooldown, seconds")] public float Cooldown = 600f;
            [JsonProperty("Uses per day (0 = no limit)")] public int Daily = 5;
            [JsonProperty("Price (Economics, 0 = free)")] public double Price;
        }

        private sealed class Settings
        {
            [JsonProperty("Limits", ObjectCreationHandling = ObjectCreationHandling.Replace)]
            public Dictionary<Kind, Limits> Limits = Enum.GetValues(typeof(Kind)).Cast<Kind>().ToDictionary(k => k, k => new Limits());

            [JsonProperty("Better limits for a permission (every value: the best one the player has)", ObjectCreationHandling = ObjectCreationHandling.Replace)]
            public Dictionary<string, Dictionary<Kind, Limits>> Better = new Dictionary<string, Dictionary<Kind, Limits>>
            {
                ["teleports.vip"] = Enum.GetValues(typeof(Kind)).Cast<Kind>().ToDictionary(k => k, k => new Limits { Countdown = 5f, Cooldown = 300f, Daily = 10 })
            };

            [JsonIgnore] public bool HasPrices => Limits.Values.Concat(Better.Values.SelectMany(b => b.Values)).Any(l => l.Price > 0);

            [JsonProperty("Homes per player")] public int Homes = 2;
            [JsonProperty("Homes for a permission", ObjectCreationHandling = ObjectCreationHandling.Replace)]
            public Dictionary<string, int> MoreHomes = new Dictionary<string, int> { ["teleports.vip"] = 5 };
            [JsonProperty("Homes only on foundations and floors")] public bool HomesOnBuildings = true;
            [JsonProperty("Forget homes after a wipe")] public bool ForgetHomes = true;
            [JsonProperty("Seconds to answer a request")] public float RequestTime = 30f;
            [JsonProperty("Forbid teleports from a place where the player can not build")] public bool BlockFromForeign = true;
            [JsonProperty("Forbid teleports to a place where the player can not build")] public bool BlockToForeign = true;
            [JsonProperty("Hostile players can not go to towns")] public bool BlockHostile = true;
            [JsonProperty("Damage cancels the teleport")] public bool CancelOnDamage = true;
            [JsonProperty("Moving further than this cancels the teleport, metres (0 = allowed)")] public float CancelDistance;
        }

        private sealed class Place
        {
            public float X, Y, Z;
            public static Place Of(Vector3 v) => new Place { X = v.x, Y = v.y, Z = v.z };
            public Vector3 Vector => new Vector3(X, Y, Z);
        }

        private sealed class Usage
        {
            public string Day = string.Empty;
            public int Count;
            public double Last;
        }

        private sealed class PlayerData
        {
            public Dictionary<string, Place> Homes = new Dictionary<string, Place>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<Kind, Usage> Uses = new Dictionary<Kind, Usage>();
            public Place Back;
        }

        private sealed class Data
        {
            public Dictionary<ulong, PlayerData> Players = new Dictionary<ulong, PlayerData>();
            public Dictionary<string, Place> Warps = new Dictionary<string, Place>(StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>Телепорт, що чекає свого часу.</summary>
        private sealed class Pending
        {
            public Kind Kind;
            public Vector3 From;
            public Func<Vector3?> Target;
            public Timer Timer;
        }

        private sealed class Request
        {
            public BasePlayer From, To;
            public Timer Timer;
        }

        [PluginReference] private Plugin Economics;
        private Settings _settings;
        private Data _data;
        private readonly Dictionary<ulong, Pending> _pending = new Dictionary<ulong, Pending>();
        /// <summary>Запити за номером того, кого запитали.</summary>
        private readonly Dictionary<ulong, Request> _requests = new Dictionary<ulong, Request>();
        #endregion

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
            foreach (Kind kind in Enum.GetValues(typeof(Kind)))
                if (!_settings.Limits.ContainsKey(kind))
                    _settings.Limits[kind] = new Limits();
            SaveConfig();
        }

        protected override void LoadDefaultMessages() => lang.RegisterMessages(new Dictionary<string, string>
        {
            ["NoPermission"] = "You are not allowed to do that",
            ["HomeUsage"] = "/sethome <name>: save a home here\n/home <name>: go home\n/homes: your homes\n/delhome <name>: forget a home",
            ["HomeSaved"] = "Home {0} saved ({1} of {2})",
            ["HomeLimit"] = "You already have {0} homes. Forget one first: /delhome <name>",
            ["HomeName"] = "A home name is 1 to 20 letters or digits",
            ["HomeGround"] = "Stand on a foundation or a floor",
            ["HomeForeign"] = "You can not build here, so you can not save a home here",
            ["HomeNone"] = "You have no homes. Save one with /sethome <name>",
            ["HomeUnknown"] = "You have no home {0}. Your homes: {1}",
            ["HomeGone"] = "Home {0} is destroyed",
            ["HomeRemoved"] = "Home {0} forgotten",
            ["Homes"] = "Your homes: {0}",
            ["SetWarpUsage"] = "Usage: /setwarp <name>",
            ["DelWarpUsage"] = "Usage: /delwarp <name>",
            ["RequestOwn"] = "You already have an open request. Cancel it with /tpc",
            ["RequestUsage"] = "/tpr <player>: ask to teleport to a player\n/tpa: accept\n/tpc: refuse or cancel",
            ["PlayerUnknown"] = "Player {0} not found, or several players match",
            ["RequestSelf"] = "You can not teleport to yourself",
            ["RequestBusy"] = "{0} already has a request, try later",
            ["RequestSent"] = "Request sent to {0}",
            ["RequestCame"] = "{0} wants to teleport to you. /tpa to accept, /tpc to refuse",
            ["RequestNone"] = "Nobody is asking to teleport to you",
            ["RequestOld"] = "{0} did not answer",
            ["RequestRefused"] = "{0} refused the request",
            ["RequestAccepted"] = "{0} accepted the request",
            ["Refused"] = "Request refused",
            ["WarpNone"] = "There are no warps on this server",
            ["Warps"] = "Warps: {0}. Go there with /warp <name>",
            ["WarpUnknown"] = "There is no warp {0}",
            ["WarpSaved"] = "Warp {0} saved",
            ["WarpRemoved"] = "Warp {0} removed",
            ["TownNone"] = "This map does not have that town",
            ["BackNone"] = "There is nowhere to go back to",
            ["Wait"] = "Teleport in {0} s. /tpc to cancel",
            ["Already"] = "You are already teleporting. /tpc to cancel",
            ["Done"] = "Done",
            ["Cancelled"] = "Teleport cancelled",
            ["CancelledDamage"] = "Teleport cancelled: you took damage",
            ["CancelledMove"] = "Teleport cancelled: you moved",
            ["Cooldown"] = "Wait {0} more",
            ["Daily"] = "You have used all {0} teleports of today",
            ["Money"] = "You need {0} to teleport",
            ["BlockedState"] = "You can not teleport right now",
            ["BlockedMounted"] = "Get off or stand up first",
            ["BlockedForeign"] = "You can not teleport from a place where you can not build",
            ["BlockedTarget"] = "You can not build there, so you can not teleport there",
            ["BlockedHostile"] = "You are hostile. Towns are open in {0}",
            ["BlockedSea"] = "Teleports do not work in the deep sea",
            ["AdminUsage"] = "/tp <player>\n/tp <player> <to player>\n/tp <x> <y> <z>"
        }, this);

        private void Init()
        {
            foreach (string name in new[] { PermissionHome, PermissionRequest, PermissionWarp, PermissionTown, PermissionBack, PermissionAdmin }
                .Concat(_settings.Better.Keys).Concat(_settings.MoreHomes.Keys).Distinct())
                permission.RegisterPermission(name, this);
            try
            {
                _data = Interface.Oxide.DataFileSystem.ReadObject<Data>(Name);
            }
            catch (JsonException e)
            {
                PrintError($"Data file is broken, starting with an empty one: {e.Message}");
            }
            _data = _data ?? new Data();
        }

        private void OnServerSave() => Save();
        private void Save() => Interface.Oxide.DataFileSystem.WriteObject(Name, _data);

        private void OnNewSave(string file)
        {
            // Місця сервера ставлять під карту, тож після зміни карти вони теж не дійсні
            if (!_settings.ForgetHomes || _data == null)
                return;
            _data = new Data();
            Save();
        }

        private void Unload()
        {
            foreach (Pending pending in _pending.Values)
                pending.Timer?.Destroy();
            _pending.Clear();
            _requests.Clear();
            Save();
        }

        private PlayerData Of(BasePlayer player)
        {
            if (!_data.Players.TryGetValue(player.userID, out PlayerData data))
                _data.Players[player.userID] = data = new PlayerData();
            return data;
        }
        #endregion

        #region Text
        private string Text(string key, BasePlayer player, params object[] args) => string.Format(lang.GetMessage(key, this, player?.UserIDString), args);
        private void Say(BasePlayer player, string key, params object[] args)
        {
            if (player && player.IsConnected)
                SendReply(player, Text(key, player, args));
        }

        private static string Time(double seconds)
        {
            TimeSpan time = TimeSpan.FromSeconds(Math.Ceiling(Math.Max(0, seconds)));
            return time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}" : $"{time.Minutes}:{time.Seconds:00}";
        }

        private void OnServerInitialized()
        {
            if (Economics == null && _settings.HasPrices)
                PrintWarning("Prices are set, but the Economics mod is not loaded: teleports are free");
        }

        private bool Allowed(BasePlayer player, string name)
        {
            if (permission.UserHasPermission(player.UserIDString, name))
                return true;
            Say(player, "NoPermission");
            return false;
        }
        #endregion

        #region Limits
        private static double Now => (DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds;
        private static string Today => DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        private Limits LimitsOf(BasePlayer player, Kind kind)
        {
            Limits start = _settings.Limits[kind];
            Limits best = new Limits { Countdown = start.Countdown, Cooldown = start.Cooldown, Daily = start.Daily, Price = start.Price };
            foreach (KeyValuePair<string, Dictionary<Kind, Limits>> better in _settings.Better)
            {
                if (!better.Value.TryGetValue(kind, out Limits other) || !permission.UserHasPermission(player.UserIDString, better.Key))
                    continue;
                best.Countdown = Math.Min(best.Countdown, other.Countdown);
                best.Cooldown = Math.Min(best.Cooldown, other.Cooldown);
                best.Price = Math.Min(best.Price, other.Price);
                best.Daily = best.Daily <= 0 || other.Daily <= 0 ? 0 : Math.Max(best.Daily, other.Daily);
            }
            return best;
        }

        private Usage UsageOf(BasePlayer player, Kind kind)
        {
            PlayerData data = Of(player);
            if (!data.Uses.TryGetValue(kind, out Usage usage))
                data.Uses[kind] = usage = new Usage();
            if (usage.Day != Today)
            {
                usage.Day = Today;
                usage.Count = 0;
            }
            return usage;
        }

        /// <summary>Чому зараз не можна. null, якщо можна.</summary>
        private string Refusal(BasePlayer player, Kind kind, Vector3 target)
        {
            Limits limits = LimitsOf(player, kind);
            Usage usage = UsageOf(player, kind);
            double left = usage.Last + limits.Cooldown - Now;
            if (left > 0)
                return Text("Cooldown", player, Time(left));
            if (limits.Daily > 0 && usage.Count >= limits.Daily)
                return Text("Daily", player, limits.Daily);
            if (limits.Price > 0 && Economics != null && Economics.Call<double>("Balance", player.UserIDString) < limits.Price)
                return Text("Money", player, limits.Price);

            if (player.IsDead() || player.IsSleeping() || player.IsWounded() || player.IsSpectating() || player.IsRestrained || player.IsInTutorial)
                return Text("BlockedState", player);
            if (player.isMounted || player.HasParent())
                return Text("BlockedMounted", player);
            if (DeepSeaManager.IsInsideDeepSea(player.transform.position) || DeepSeaManager.IsInsideDeepSea(target))
                return Text("BlockedSea", player);
            if (_settings.BlockFromForeign && player.IsBuildingBlocked())
                return Text("BlockedForeign", player);
            if (_settings.BlockToForeign && kind != Kind.Town && kind != Kind.Warp && player.IsBuildingBlocked(target, Quaternion.identity, player.bounds))
                return Text("BlockedTarget", player);
            if (kind == Kind.Town && _settings.BlockHostile && player.IsHostile())
                return Text("BlockedHostile", player, Time(player.GetHostileDuration()));

            // NoEscape, RaidableBases та інші моди можуть заборонити телепорт
            object answer = Interface.CallHook("CanTeleport", player, target) ?? Interface.CallHook("canTeleport", player);
            if (answer is string reason)
                return reason;
            return answer == null || answer is true ? null : Text("BlockedState", player);
        }
        #endregion

        #region Teleport
        private void Begin(BasePlayer player, Kind kind, Func<Vector3?> target)
        {
            if (_pending.ContainsKey(player.userID))
            {
                Say(player, "Already");
                return;
            }
            Vector3? place = target();
            if (place == null)
                return;
            string refusal = Refusal(player, kind, place.Value);
            if (refusal != null)
            {
                SendReply(player, refusal);
                return;
            }

            float wait = LimitsOf(player, kind).Countdown;
            Pending pending = new Pending { Kind = kind, From = player.transform.position, Target = target };
            _pending[player.userID] = pending;
            if (wait <= 0f)
            {
                Finish(player, pending);
                return;
            }
            Say(player, "Wait", Math.Ceiling(wait));
            pending.Timer = timer.Once(wait, () => Finish(player, pending));
        }

        private void Finish(BasePlayer player, Pending pending)
        {
            if (!player || !_pending.TryGetValue(player.userID, out Pending current) || current != pending)
                return;
            _pending.Remove(player.userID);
            if (!player.IsConnected)
                return;
            if (_settings.CancelDistance > 0f && Vector3.Distance(player.transform.position, pending.From) > _settings.CancelDistance)
            {
                Say(player, "CancelledMove");
                return;
            }
            // За час очікування дім могли зруйнувати, а гравця втягти в рейд
            Vector3? target = pending.Target();
            if (target == null)
                return;
            string refusal = Refusal(player, pending.Kind, target.Value);
            if (refusal != null)
            {
                SendReply(player, refusal);
                return;
            }
            Limits limits = LimitsOf(player, pending.Kind);
            if (limits.Price > 0 && Economics != null && !Economics.Call<bool>("Withdraw", player.UserIDString, limits.Price))
            {
                Say(player, "Money", limits.Price);
                return;
            }

            Usage usage = UsageOf(player, pending.Kind);
            usage.Count++;
            usage.Last = Now;
            Move(player, target.Value);
            Say(player, "Done");
        }

        private bool Cancel(BasePlayer player, string reason)
        {
            if (!_pending.TryGetValue(player.userID, out Pending pending))
                return false;
            pending.Timer?.Destroy();
            _pending.Remove(player.userID);
            Say(player, reason);
            return true;
        }

        private void Move(BasePlayer player, Vector3 target)
        {
            Vector3 from = player.transform.position;
            Of(player).Back = Place.Of(from);
            player.EndLooting();
            player.EnsureDismounted();
            if (player.HasParent())
                player.SetParent(null, true, true);

            // Далі за межі видимого гра має надіслати гравцеві нове оточення, як під час відродження
            bool far = player.IsConnected && Vector3.Distance(from, target) > 50f;
            if (far)
            {
                player.StartSleeping();
                player.SetPlayerFlag(BasePlayer.PlayerFlags.ReceivingSnapshot, true);
            }
            player.Teleport(target);
            player.UpdateNetworkGroup();
            player.SendNetworkUpdateImmediate();
            if (far)
                player.ClientRPC(RpcTarget.Player("StartLoading", player));
            Interface.CallHook("OnPlayerTeleported", player, from, target);
        }

        private void OnEntityTakeDamage(BasePlayer player, HitInfo info)
        {
            if (_settings.CancelOnDamage && _pending.Count > 0 && player && info != null && info.damageTypes.Total() > 0f)
                Cancel(player, "CancelledDamage");
        }

        private void OnPlayerDisconnected(BasePlayer player, string reason)
        {
            Cancel(player, "Cancelled");
            foreach (Request request in _requests.Values.Where(r => r.From == player || r.To == player).ToArray())
                Forget(request);
        }
        #endregion

        #region Homes
        private int HomesOf(BasePlayer player) =>
            _settings.MoreHomes.Where(m => permission.UserHasPermission(player.UserIDString, m.Key)).Select(m => m.Value).Append(_settings.Homes).Max();

        /// <summary>Фундамент чи підлога під ногами.</summary>
        private static BuildingBlock FloorAt(Vector3 position)
        {
            foreach (RaycastHit hit in Physics.RaycastAll(position + Vector3.up * 0.5f, Vector3.down, 1.2f, LayerMask.GetMask("Construction"), QueryTriggerInteraction.Ignore).OrderBy(h => h.distance))
                if (hit.GetEntity() is BuildingBlock block && !block.IsDestroyed && (block.ShortPrefabName.StartsWith("foundation") || block.ShortPrefabName.StartsWith("floor")))
                    return block;
            return null;
        }

        [ChatCommand("sethome")]
        private void SetHome(BasePlayer player, string command, string[] args)
        {
            if (!Allowed(player, PermissionHome))
                return;
            string name = args.Length == 1 ? args[0] : string.Empty;
            if (args.Length == 0)
            {
                Say(player, "HomeUsage");
                return;
            }
            if (name.Length < 1 || name.Length > 20 || !name.All(char.IsLetterOrDigit))
            {
                Say(player, "HomeName");
                return;
            }
            Vector3 position = player.transform.position;
            if (player.isMounted || player.HasParent() || _settings.HomesOnBuildings && !FloorAt(position))
            {
                Say(player, "HomeGround");
                return;
            }
            if (player.IsBuildingBlocked())
            {
                Say(player, "HomeForeign");
                return;
            }
            Dictionary<string, Place> homes = Of(player).Homes;
            int limit = HomesOf(player);
            if (!homes.ContainsKey(name) && homes.Count >= limit)
            {
                Say(player, "HomeLimit", homes.Count);
                return;
            }
            homes[name] = Place.Of(position);
            Say(player, "HomeSaved", name, homes.Count, limit);
        }

        [ChatCommand("home")]
        private void GoHome(BasePlayer player, string command, string[] args)
        {
            if (!Allowed(player, PermissionHome))
                return;
            if (args.Length != 1)
            {
                Say(player, "HomeUsage");
                return;
            }
            Dictionary<string, Place> homes = Of(player).Homes;
            string name = args[0];
            if (!homes.ContainsKey(name))
            {
                if (homes.Count == 0)
                    Say(player, "HomeNone");
                else
                    Say(player, "HomeUnknown", name, string.Join(", ", homes.Keys));
                return;
            }
            Begin(player, Kind.Home, () =>
            {
                if (!homes.TryGetValue(name, out Place place))
                    return null;
                if (!_settings.HomesOnBuildings || FloorAt(place.Vector))
                    return place.Vector;
                homes.Remove(name);
                Say(player, "HomeGone", name);
                return null;
            });
        }

        [ChatCommand("homes")]
        private void ListHomes(BasePlayer player, string command, string[] args)
        {
            if (!Allowed(player, PermissionHome))
                return;
            Dictionary<string, Place> homes = Of(player).Homes;
            if (homes.Count == 0)
                Say(player, "HomeNone");
            else
                Say(player, "Homes", string.Join(", ", homes.Select(h => $"{h.Key} ({MapHelper.PositionToString(h.Value.Vector)})")));
        }

        [ChatCommand("delhome")]
        private void RemoveHome(BasePlayer player, string command, string[] args)
        {
            if (!Allowed(player, PermissionHome))
                return;
            if (args.Length != 1)
                Say(player, "HomeUsage");
            else if (Of(player).Homes.Remove(args[0]))
                Say(player, "HomeRemoved", args[0]);
            else
                Say(player, "HomeUnknown", args[0], string.Join(", ", Of(player).Homes.Keys));
        }
        #endregion

        #region Requests
        private static BasePlayer FindOnline(string text)
        {
            BasePlayer[] found = BasePlayer.activePlayerList.Where(p => p.UserIDString == text || p.displayName.Equals(text, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (found.Length == 0)
                found = BasePlayer.activePlayerList.Where(p => p.displayName.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
            return found.Length == 1 ? found[0] : null;
        }

        private void Forget(Request request)
        {
            request.Timer?.Destroy();
            if (_requests.TryGetValue(request.To.userID, out Request current) && current == request)
                _requests.Remove(request.To.userID);
        }

        [ChatCommand("tpr")]
        private void Ask(BasePlayer player, string command, string[] args)
        {
            if (!Allowed(player, PermissionRequest))
                return;
            if (args.Length == 0)
            {
                Say(player, "RequestUsage");
                return;
            }
            string name = string.Join(" ", args);
            BasePlayer target = FindOnline(name);
            if (!target)
                Say(player, "PlayerUnknown", name);
            else if (target == player)
                Say(player, "RequestSelf");
            else if (_requests.Values.Any(r => r.From == player))
                Say(player, "RequestOwn");
            else if (_requests.ContainsKey(target.userID))
                Say(player, "RequestBusy", target.displayName);
            else if (_pending.ContainsKey(player.userID))
                Say(player, "Already");
            else
            {
                string refusal = Refusal(player, Kind.Request, target.transform.position);
                if (refusal != null)
                {
                    SendReply(player, refusal);
                    return;
                }
                Request request = new Request { From = player, To = target };
                _requests[target.userID] = request;
                request.Timer = timer.Once(_settings.RequestTime, () =>
                {
                    Forget(request);
                    Say(player, "RequestOld", target.displayName);
                });
                Say(player, "RequestSent", target.displayName);
                Say(target, "RequestCame", player.displayName);
            }
        }

        [ChatCommand("tpa")]
        private void Accept(BasePlayer player, string command, string[] args)
        {
            if (!_requests.TryGetValue(player.userID, out Request request))
            {
                Say(player, "RequestNone");
                return;
            }
            // Того, хто приймає, перевіряємо теж: інакше під час рейду можна кликати друзів
            object answer = Interface.CallHook("CanTeleport", player, player.transform.position);
            if (answer != null && !(answer is true) || player.IsDead() || player.IsSleeping())
            {
                SendReply(player, answer as string ?? Text("BlockedState", player));
                return;
            }
            Forget(request);
            Say(request.From, "RequestAccepted", player.displayName);
            Begin(request.From, Kind.Request, () =>
            {
                if (player && player.IsConnected && player.IsAlive() && !player.HasParent())
                    return player.transform.position;
                Say(request.From, "BlockedState");
                return null;
            });
        }

        [ChatCommand("tpc")]
        private void Refuse(BasePlayer player, string command, string[] args)
        {
            if (Cancel(player, "Cancelled"))
                return;
            Request request = _requests.Values.FirstOrDefault(r => r.To == player) ?? _requests.Values.FirstOrDefault(r => r.From == player);
            if (request == null)
            {
                Say(player, "RequestNone");
                return;
            }
            Forget(request);
            if (request.To == player)
                Say(request.From, "RequestRefused", player.displayName);
            Say(player, "Refused");
        }
        #endregion

        #region Places
        [ChatCommand("warp")]
        private void GoWarp(BasePlayer player, string command, string[] args)
        {
            if (!Allowed(player, PermissionWarp))
                return;
            if (_data.Warps.Count == 0)
                Say(player, "WarpNone");
            else if (args.Length != 1)
                Say(player, "Warps", string.Join(", ", _data.Warps.Keys));
            else if (!_data.Warps.TryGetValue(args[0], out Place place))
                Say(player, "WarpUnknown", args[0]);
            else
                Begin(player, Kind.Warp, () => place.Vector);
        }

        [ChatCommand("setwarp")]
        private void SetWarp(BasePlayer player, string command, string[] args)
        {
            if (!Allowed(player, PermissionAdmin))
                return;
            if (args.Length != 1)
            {
                Say(player, "SetWarpUsage");
                return;
            }
            _data.Warps[args[0]] = Place.Of(player.transform.position);
            Save();
            Say(player, "WarpSaved", args[0]);
        }

        [ChatCommand("delwarp")]
        private void RemoveWarp(BasePlayer player, string command, string[] args)
        {
            if (!Allowed(player, PermissionAdmin))
                return;
            if (args.Length != 1)
            {
                Say(player, "DelWarpUsage");
                return;
            }
            bool removed = _data.Warps.Remove(args[0]);
            Save();
            Say(player, removed ? "WarpRemoved" : "WarpUnknown", args[0]);
        }

        [ChatCommand("outpost")]
        private void GoOutpost(BasePlayer player, string command, string[] args) => GoTown(player, "compound");

        [ChatCommand("bandit")]
        private void GoBandit(BasePlayer player, string command, string[] args) => GoTown(player, "bandit_town");

        private void GoTown(BasePlayer player, string prefab)
        {
            if (!Allowed(player, PermissionTown))
                return;
            Vector3? place = TownPlace(prefab);
            if (place == null)
                Say(player, "TownNone");
            else
                Begin(player, Kind.Town, () => place);
        }

        /// <summary>Вільне місце просто неба в межах мирного міста.</summary>
        private static Vector3? TownPlace(string prefab)
        {
            MonumentInfo town = TerrainMeta.Path?.Monuments?.FirstOrDefault(m => m && m.IsSafeZone && m.name.Contains(prefab));
            if (!town)
                return null;
            int solid = LayerMask.GetMask("Terrain", "World", "Construction", "Deployed", "Default");
            Vector3 center = town.transform.position;
            for (int i = 0; i < 400; i++)
            {
                // Спершу шукаємо біля середини, далі ширше
                Vector2 step = UnityEngine.Random.insideUnitCircle * Mathf.Lerp(10f, 45f, i / 400f);
                Vector3 above = new Vector3(center.x + step.x, center.y + 60f, center.z + step.y);
                if (!Physics.Raycast(above, Vector3.down, out RaycastHit hit, 90f, solid, QueryTriggerInteraction.Ignore))
                    continue;
                Vector3 place = hit.point + Vector3.up * 0.1f;
                // Не дах, не вода і не впритул до стіни
                if (hit.normal.y < 0.9f || Mathf.Abs(hit.point.y - TerrainMeta.HeightMap.GetHeight(hit.point)) > 1.5f
                    || WaterLevel.GetOverallWaterDepth(place, true, true, null) > 0.3f
                    || Physics.CheckCapsule(place + Vector3.up * 0.7f, place + Vector3.up * 1.6f, 0.5f, solid | LayerMask.GetMask("Player (Server)"), QueryTriggerInteraction.Ignore)
                    || !TriggerSafeZone.IsBoundsInsideSafeZone(new OBB(place, Quaternion.identity, new Bounds(Vector3.up, Vector3.one)), false))
                    continue;
                return place;
            }
            return null;
        }

        [ChatCommand("tpb")]
        private void GoBack(BasePlayer player, string command, string[] args)
        {
            if (!Allowed(player, PermissionBack))
                return;
            Place back = Of(player).Back;
            if (back == null)
                Say(player, "BackNone");
            else
                Begin(player, Kind.Back, () => back.Vector);
        }

        /// <summary>Адміністратор переміщує одразу, без обмежень.</summary>
        [ChatCommand("tp")]
        private void AdminTeleport(BasePlayer player, string command, string[] args)
        {
            if (!Allowed(player, PermissionAdmin))
                return;
            if (args.Length == 3 && args.All(a => float.TryParse(a.Trim(','), NumberStyles.Float, CultureInfo.InvariantCulture, out float n) && !float.IsNaN(n) && !float.IsInfinity(n)))
            {
                float[] numbers = args.Select(a => float.Parse(a.Trim(','), CultureInfo.InvariantCulture)).ToArray();
                Move(player, new Vector3(numbers[0], numbers[1], numbers[2]));
                return;
            }
            if (args.Length < 1 || args.Length > 2)
            {
                Say(player, "AdminUsage");
                return;
            }
            BasePlayer first = BasePlayer.FindAwakeOrSleeping(args[0]), second = args.Length == 2 ? BasePlayer.FindAwakeOrSleeping(args[1]) : null;
            if (!first || args.Length == 2 && !second)
            {
                Say(player, "PlayerUnknown", first ? args[1] : args[0]);
                return;
            }
            if (args.Length == 1)
                Move(player, first.transform.position);
            else
                Move(first, second.transform.position);
        }
        #endregion

        #region API
        /// <summary>Домівки гравця для інших модів.</summary>
        private Dictionary<string, Vector3> GetHomes(ulong id) =>
            _data.Players.TryGetValue(id, out PlayerData data) ? data.Homes.ToDictionary(h => h.Key, h => h.Value.Vector) : new Dictionary<string, Vector3>();

        private bool IsTeleporting(ulong id) => _pending.ContainsKey(id);
        #endregion
    }
}
