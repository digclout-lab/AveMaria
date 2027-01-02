using RustServerManager.Mods;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Oxide.Core;
using Oxide.Core.Libraries.Covalence;
using Oxide.Core.Plugins;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UnityEngine;

namespace Oxide.Plugins
{
    /// <summary>Озброєні NPC у вибраних місцях карти.</summary>
    [Info("Custom Npcs", "Rust Server Manager PRO", "1.0.1")]
    [Description("Groups of armed NPCs at monuments, on roads, in random places and at saved points")]
    public sealed class CustomNpcs : RustPlugin
    {
        private const string PermissionAdmin = "customnpcs.admin";
        private const float TickTime = 0.5f, PointSearch = 50f;
        private const int SpawnsPerTick = 2, TriesPerTick = 6;

        public enum Where { Monuments, Roads, Random, Points }

        #region Settings
        private sealed class Group
        {
            [JsonProperty("Name")] public string Name = "guards";
            [JsonProperty("Enabled")] public bool Enabled = true;
            [JsonProperty("Where (Monuments, Roads, Random, Points)"), JsonConverter(typeof(StringEnumConverter))] public Where Where = Where.Points;
            [JsonProperty("Monuments: parts of the prefab name", ObjectCreationHandling = ObjectCreationHandling.Replace)] public List<string> Monuments = new List<string>();
            [JsonProperty("Random: biomes (Arid, Temperate, Tundra, Arctic, Jungle; empty = any)", ObjectCreationHandling = ObjectCreationHandling.Replace)] public List<string> Biomes = new List<string>();
            [JsonProperty("Roads and Random: number of places")] public int Places = 5;
            [JsonProperty("NPCs per place")] public int PerPlace = 1;
            [JsonProperty("Respawn after, seconds, from")] public float RespawnMin = 600f;
            [JsonProperty("Respawn after, seconds, to")] public float RespawnMax = 900f;
            [JsonProperty("Active hours of the game day, for example 20-6 (empty = always)")] public string Hours = string.Empty;
            [JsonProperty("Reward for a kill (Economics, 0 = none)")] public double Reward;
            [JsonProperty("Tell everyone about a kill")] public bool Announce;
            [JsonProperty("NPC")] public NpcLook Look = new NpcLook();

            /// <summary>null: цілодобово.</summary>
            internal float[] Active;
        }

        private sealed class Settings
        {
            [JsonProperty("NPCs do not come back while a player is closer than, metres")] public float PlayerDistance = 50f;
            [JsonProperty("NPCs go home when further from it than, metres")] public float Leash = 70f;
            [JsonProperty("Groups", ObjectCreationHandling = ObjectCreationHandling.Replace)] public List<Group> Groups = Defaults();
        }

        private static List<Group> Defaults() => new List<Group>
        {
            new Group
            {
                Name = "guards", Where = Where.Monuments, Monuments = new List<string> { "gas_station", "supermarket" }, PerPlace = 2, Reward = 25,
                Look = new NpcLook
                {
                    Names = new List<string> { "Guard", "Watchman" }, Health = 150f, Sight = 30f, Roam = 15f, Weapon = "smg.mp5",
                    Wear = new List<string> { "hoodie", "pants", "shoes.boots", "roadsign.jacket", "coffeecan.helmet" },
                    Loot = new List<LootEntry> { new LootEntry { Item = "scrap", Min = 5, Max = 15 }, new LootEntry { Item = "syringe.medical", Min = 1, Max = 2, Chance = 30f } }
                }
            },
            new Group
            {
                Name = "patrol", Where = Where.Roads, Places = 6, PerPlace = 2, Reward = 30,
                Look = new NpcLook
                {
                    Names = new List<string> { "Patrol" }, Health = 175f, Sight = 40f, Roam = 40f, Weapon = "rifle.semiauto",
                    Wear = new List<string> { "hoodie", "pants", "shoes.boots", "roadsign.kilt", "riot.helmet" },
                    Loot = new List<LootEntry> { new LootEntry { Item = "scrap", Min = 8, Max = 20 }, new LootEntry { Item = "ammo.rifle", Min = 10, Max = 30, Chance = 50f } }
                }
            },
            new Group
            {
                Name = "hunters", Where = Where.Random, Places = 5, PerPlace = 1, RespawnMin = 900f, RespawnMax = 1800f, Reward = 40,
                Biomes = new List<string> { "Temperate", "Tundra", "Arid" },
                Look = new NpcLook
                {
                    Names = new List<string> { "Hunter" }, Health = 120f, Sight = 50f, Roam = 40f, Weapon = "rifle.semiauto",
                    Wear = new List<string> { "jacket", "pants", "shoes.boots", "hat.boonie" },
                    Loot = new List<LootEntry> { new LootEntry { Item = "scrap", Min = 5, Max = 15 }, new LootEntry { Item = "deermeat.cooked", Min = 1, Max = 4, Chance = 60f } }
                }
            }
        };

        private sealed class Point
        {
            public string Group = string.Empty;
            public float X, Y, Z;
            [JsonIgnore] public Vector3 Vector => new Vector3(X, Y, Z);
        }

        private sealed class Data
        {
            public List<Point> Points = new List<Point>();
        }

        private sealed class Place
        {
            public Vector3 Position;
            public float Radius;
            /// <summary>null: місце вибрав мод, а не адміністратор.</summary>
            public Point Saved;
        }

        /// <summary>Одне місце для одного NPC: живого або того, що має повернутися.</summary>
        private sealed class Slot
        {
            public Group Group;
            public Place Place;
            public bool First;
            public Member Member;
            public float Next;
            /// <summary>Перша поява не чекає, поки гравці відійдуть.</summary>
            public bool Force = true;
            public int Fails;
        }

        private sealed class Member
        {
            public Group Group;
            /// <summary>null: одноразовий NPC, який не повертається.</summary>
            public Slot Slot;
            public NPCPlayer Npc;
            public Vector3 Home;
            /// <summary>Коли пішов додому, 0: не йде.</summary>
            public float Returning;
            public float FightUntil;
        }

        [PluginReference] private Plugin Economics;
        private static CustomNpcs _instance;
        private Settings _settings;
        private Data _data;
        private readonly List<Slot> _slots = new List<Slot>();
        private readonly Dictionary<ulong, Member> _npcs = new Dictionary<ulong, Member>();
        private Timer _spawnTimer, _watchTimer;
        private bool _built, _paused;
        private int _turn;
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
            SaveConfig();
        }

        protected override void LoadDefaultMessages() => lang.RegisterMessages(new Dictionary<string, string>
        {
            ["NoPermission"] = "You are not allowed to do that",
            ["Usage"] = "/{0} list: groups and their NPCs\n/{0} add <group>: save this place for a group\n/{0} remove: forget the nearest saved place\n" +
                        "/{0} respawn: bring all NPCs back now\n/{0} clear: remove all NPCs until respawn\n/{0} spawn <group>: one NPC in front of you",
            ["List"] = "{0}: {1} of {2} alive, places: {3}",
            ["ListExtra"] = "{0}: +{1} spawned by hand",
            ["Disabled"] = "{0}: disabled",
            ["Resting"] = "sleeping now, active {0}",
            ["Paused"] = "NPCs are removed. Bring them back with respawn",
            ["NoGroups"] = "There are no groups in the settings",
            ["UnknownGroup"] = "There is no enabled group {0}. Groups: {1}",
            ["PlayersOnly"] = "Only a player in the game can do that",
            ["NotReady"] = "The map is not ready for NPCs yet, try later",
            ["BadGround"] = "An NPC can not walk here",
            ["BadSafe"] = "This is a safe zone",
            ["BadBase"] = "This place belongs to a player's base",
            ["Added"] = "Place saved for {0}, NPCs: {1}",
            ["NoPoint"] = "There are no saved places within {0} m",
            ["Removed"] = "Place of {0} forgotten, it was {1} m away",
            ["Respawned"] = "NPCs are coming back: {0}",
            ["Cleared"] = "NPCs removed: {0}. They will not come back until respawn",
            ["Spawned"] = "{0} is here",
            ["Failed"] = "The NPC could not be created",
            ["Reward"] = "You got {0} for killing {1}",
            ["Killed"] = "{0} killed {1}"
        }, this);

        private void Init()
        {
            _instance = this;
            permission.RegisterPermission(PermissionAdmin, this);
            foreach (Group group in _settings.Groups)
                group.Active = ParseHours(group);
            try
            {
                _data = Interface.Oxide.DataFileSystem.ReadObject<Data>(Name);
            }
            catch (JsonException e)
            {
                PrintError($"Data file is broken, starting with an empty one: {e.Message}");
            }
            _data = _data ?? new Data();
            _data.Points = _data.Points ?? new List<Point>();
        }

        private void OnServerInitialized()
        {
            _spawnTimer = timer.Every(TickTime, SpawnTick);
            _watchTimer = timer.Every(1f, WatchTick);
        }

        private void Save() => Interface.Oxide.DataFileSystem.WriteObject(Name, _data);

        private void OnNewSave(string file)
        {
            if (_data == null)
                return;
            _data = new Data();
            Save();
            _slots.RemoveAll(s => s.Place.Saved != null);
        }

        private void Unload()
        {
            _spawnTimer?.Destroy();
            _watchTimer?.Destroy();
            RemoveAll();
            _slots.Clear();
            Npcs.ForgetAll();
            _instance = null;
        }

        private float[] ParseHours(Group group)
        {
            if (string.IsNullOrWhiteSpace(group.Hours))
                return null;
            string[] parts = group.Hours.Split('-');
            if (parts.Length == 2 && float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float from) &&
                float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float to))
                return new[] { from, to };
            PrintWarning($"Group {group.Name}: active hours \"{group.Hours}\" must look like 20-6, the group is always active");
            return null;
        }

        private static bool IsActive(Group group)
        {
            TOD_Sky sky = TOD_Sky.Instance;
            if (group.Active == null || !sky)
                return true;
            float hour = sky.Cycle.Hour, from = group.Active[0], to = group.Active[1];
            return from <= to ? hour >= from && hour < to : hour >= from || hour < to;
        }
        #endregion

        #region Places
        private void Build()
        {
            _built = true;
            foreach (Group group in _settings.Groups.Where(g => g.Enabled))
            {
                List<Place> places = new List<Place>();
                switch (group.Where)
                {
                    case Where.Monuments:
                        places = MonumentPlaces(group);
                        break;
                    case Where.Roads:
                    case Where.Random:
                        for (int i = 0; i < group.Places; i++)
                        {
                            Vector3? position = Pick(group, places);
                            if (position != null)
                                places.Add(new Place { Position = position.Value, Radius = 8f });
                        }
                        break;
                }
                foreach (Place place in places)
                    AddSlots(group, place);
                if (places.Count == 0 && group.Where != Where.Points)
                    PrintWarning($"Group {group.Name}: this map has no suitable places");
            }
            foreach (Point point in _data.Points)
            {
                Group group = Find(point.Group);
                if (group == null)
                    PrintWarning($"A saved place belongs to group {point.Group}, which does not exist or is disabled");
                else
                    AddSlots(group, PlaceOf(point));
            }
            Puts($"Places are ready, NPCs: {_slots.Count}");
        }

        private static Place PlaceOf(Point point) => new Place { Position = point.Vector, Radius = 4f, Saved = point };

        private void AddSlots(Group group, Place place)
        {
            for (int i = 0; i < group.PerPlace; i++)
                _slots.Add(new Slot { Group = group, Place = place, First = i == 0 });
        }

        private static List<Place> MonumentPlaces(Group group)
        {
            List<Place> places = new List<Place>();
            foreach (MonumentInfo monument in TerrainMeta.Path?.Monuments ?? new List<MonumentInfo>())
            {
                if (!monument || monument.IsSafeZone)
                    continue;
                // На власних картах назва обʼєкта буває зміненою
                string name = monument.name + " " + StringPool.Get(monument.PrefabID);
                if (!group.Monuments.Any(part => part.Length > 0 && name.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0))
                    continue;
                Vector3 half = monument.Bounds.extents;
                places.Add(new Place { Position = monument.transform.position, Radius = Mathf.Clamp(Mathf.Min(half.x, half.z), 10f, 40f) });
            }
            return places;
        }

        /// <summary>Нове випадкове місце групи: на дорозі або на суходолі.</summary>
        private static Vector3? Pick(Group group, List<Place> taken)
        {
            for (int i = 0; i < 300; i++)
            {
                // Спершу шукаємо далеко від інших місць групи, наприкінці згодні на ближчі
                float apart = Mathf.Lerp(200f, 20f, i / 300f);
                Vector3? point = group.Where == Where.Roads ? RoadPoint() : LandPoint(group);
                if (point == null || taken.Any(p => Vector3Ex.Distance2D(p.Position, point.Value) < apart))
                    continue;
                Vector3? ground = Npcs.Ground(point.Value, 5f);
                if (ground != null && Refusal(ground.Value) == null)
                    return ground;
            }
            return null;
        }

        private static Vector3? RoadPoint()
        {
            List<PathList> roads = TerrainMeta.Path?.Roads;
            float total = roads?.Sum(r => r.Path.Length) ?? 0f;
            if (total <= 0f)
                return null;
            float at = UnityEngine.Random.Range(0f, total);
            foreach (PathList road in roads)
            {
                if (at <= road.Path.Length)
                    return AtTerrain(road.Path.GetPoint(at));
                at -= road.Path.Length;
            }
            return null;
        }

        private const TerrainTopology.Enum Forbidden = TerrainTopology.Enum.Ocean | TerrainTopology.Enum.Offshore | TerrainTopology.Enum.Lake | TerrainTopology.Enum.River |
            TerrainTopology.Enum.Cliff | TerrainTopology.Enum.Monument | TerrainTopology.Enum.Building;

        private static Vector3? LandPoint(Group group)
        {
            Vector3 corner = TerrainMeta.Position, size = TerrainMeta.Size;
            Vector3 point = AtTerrain(new Vector3(corner.x + UnityEngine.Random.value * size.x, 0f, corner.z + UnityEngine.Random.value * size.z));
            if (point.y < 1f || TerrainMeta.HeightMap.GetSlope(point) > 30f || TerrainMeta.TopologyMap.GetTopology(point, (int)Forbidden))
                return null;
            if (group.Biomes.Count > 0)
            {
                string biome = ((TerrainBiome.Enum)TerrainMeta.BiomeMap.GetBiomeMaxType(point, TerrainBiome.EVERYTHING)).ToString();
                if (!group.Biomes.Contains(biome, StringComparer.OrdinalIgnoreCase))
                    return null;
            }
            return point;
        }

        private static Vector3 AtTerrain(Vector3 point)
        {
            point.y = TerrainMeta.HeightMap.GetHeight(point);
            return point;
        }

        /// <summary>Чому тут не можна створювати NPC (ключ тексту). null, якщо можна.</summary>
        private static string Refusal(Vector3 point)
        {
            // Із запасом, щоб NPC не стояли на самій межі мирної зони
            if (TriggerSafeZone.IsBoundsInsideSafeZone(new OBB(point, Quaternion.identity, new Bounds(Vector3.zero, Vector3.one * 30f)), false))
                return "BadSafe";
            List<BuildingBlock> blocks = new List<BuildingBlock>();
            Vis.Entities(point, 20f, blocks, Rust.Layers.Mask.Construction, QueryTriggerInteraction.Ignore);
            return blocks.Any(b => b && b.GetBuildingPrivilege()) ? "BadBase" : null;
        }

        private static Vector3? Spot(Slot slot)
        {
            Place place = slot.Place;
            for (int i = 0; i < 8; i++)
            {
                Vector2 step = slot.First && place.Saved != null && i < 4 ? Vector2.zero : UnityEngine.Random.insideUnitCircle * place.Radius;
                Vector3 near = place.Position + new Vector3(step.x, 0f, step.y);
                // Збережене місце може бути на підлозі будівлі, решта лежить на землі
                if (place.Saved == null)
                    near = AtTerrain(near);
                Vector3? ground = Npcs.Ground(near, 3f);
                if (ground != null && Refusal(ground.Value) == null)
                    return ground;
            }
            return null;
        }
        #endregion

        #region Spawning
        private static float Now => Time.realtimeSinceStartup;

        private static bool PlayerNear(Vector3 point, float distance)
        {
            foreach (BasePlayer player in BasePlayer.activePlayerList)
                if (player && !player.IsDead() && (player.transform.position - point).sqrMagnitude < distance * distance)
                    return true;
            return false;
        }

        private void SpawnTick()
        {
            if (!Npcs.Ready)
                return;
            if (!_built)
                Build();
            if (_paused)
                return;

            int spawned = 0, tries = 0;
            for (int i = 0, count = _slots.Count; i < count && spawned < SpawnsPerTick && tries < TriesPerTick; i++)
            {
                Slot slot = _slots[_turn++ % count];
                if (slot.Member != null || Now < slot.Next || !IsActive(slot.Group))
                    continue;
                if (!slot.Force && PlayerNear(slot.Place.Position, _settings.PlayerDistance))
                    continue;
                tries++;
                // Наперед, щоб помилка не повторювалася щотакту
                slot.Next = Now + Math.Min(300f, 10f * ++slot.Fails);
                Vector3? spot = Spot(slot);
                if (spot != null && Create(slot.Group, spot.Value, slot) != null)
                {
                    slot.Force = false;
                    slot.Fails = 0;
                    spawned++;
                }
                else if (slot.Fails >= 3)
                    Move(slot);
            }
            if (_slots.Count > 0)
                _turn %= _slots.Count;
        }

        /// <summary>На випадковому місці виросла база чи щось інше: шукаємо нове.</summary>
        private void Move(Slot slot)
        {
            if (slot.Group.Where != Where.Roads && slot.Group.Where != Where.Random || slot.Place.Saved != null ||
                _slots.Any(s => s.Place == slot.Place && s.Member != null))
                return;
            Vector3? position = Pick(slot.Group, _slots.Where(s => s.Group == slot.Group && s.Place != slot.Place).Select(s => s.Place).Distinct().ToList());
            if (position == null)
                return;
            slot.Place.Position = position.Value;
            slot.Fails = 0;
        }

        private Member Create(Group group, Vector3 place, Slot slot)
        {
            NPCPlayer npc = Npcs.Spawn(Npcs.Scientist, group.Look, place);
            if (!npc)
                return null;
            Member member = new Member { Group = group, Slot = slot, Npc = npc, Home = place };
            _npcs[npc.net.ID.Value] = member;
            if (slot != null)
                slot.Member = member;
            return member;
        }

        private void Remove(Member member)
        {
            if (member.Slot != null && member.Slot.Member == member)
                member.Slot.Member = null;
            NPCPlayer npc = member.Npc;
            if (npc && npc.net != null)
                _npcs.Remove(npc.net.ID.Value);
            if (npc && !npc.IsDestroyed)
                npc.Kill();
        }

        private int RemoveAll()
        {
            Member[] all = _npcs.Values.ToArray();
            foreach (Member member in all)
                Remove(member);
            _npcs.Clear();
            return all.Length;
        }

        private static void Rest(Slot slot)
        {
            slot.Member = null;
            slot.Next = Now + UnityEngine.Random.Range(Math.Max(0f, slot.Group.RespawnMin), Math.Max(slot.Group.RespawnMin, slot.Group.RespawnMax));
        }
        #endregion

        #region Behaviour
        private void WatchTick()
        {
            foreach (Member member in _npcs.Values.ToArray())
            {
                NPCPlayer npc = member.Npc;
                if (!Npcs.Alive(npc))
                    continue;
                if (member.Slot != null && !IsActive(member.Group) && !PlayerNear(npc.transform.position, _settings.PlayerDistance))
                {
                    Remove(member);
                    continue;
                }
                Watch(member, npc);
            }
        }

        private void Watch(Member member, NPCPlayer npc)
        {
            BaseAIBrain brain = npc.GetComponent<BaseAIBrain>();
            if (!brain || !brain.Navigator)
                return;
            NpcLook look = member.Group.Look;
            float distance = Vector3.Distance(npc.transform.position, member.Home);
            if (member.Returning <= 0f)
            {
                // Гуляти NPC має право в усьому своєму радіусі
                if (distance < Math.Max(_settings.Leash, look.Roam + 10f) || Now < member.FightUntil)
                    return;
                member.Returning = Now;
            }
            else if (distance <= Math.Max(8f, look.Roam * 0.5f))
            {
                StopReturning(member);
                return;
            }

            if (Now - member.Returning > 60f && !PlayerNear(npc.transform.position, _settings.PlayerDistance) && !PlayerNear(member.Home, _settings.PlayerDistance))
            {
                // Застряг або спить без гравців поруч: ставимо на місце нового
                Slot slot = member.Slot;
                Remove(member);
                Create(member.Group, member.Home, slot);
                return;
            }
            if (brain.Senses != null)
            {
                brain.Senses.ignorePlayer = IgnoreEveryone;
                brain.Senses.Memory?.Forget(0f);
            }
            brain.Events?.Memory?.Entity?.Clear();
            Npcs.Go(npc, member.Home, true);
        }

        private static readonly Func<BasePlayer, bool> IgnoreEveryone = player => true;

        private static void StopReturning(Member member)
        {
            member.Returning = 0f;
            AIBrainSenses senses = member.Npc.GetComponent<BaseAIBrain>()?.Senses;
            if (senses != null && senses.ignorePlayer == IgnoreEveryone)
                senses.ignorePlayer = null;
        }

        private Member MemberOf(BaseEntity entity) =>
            entity is NPCPlayer && entity.net != null && _npcs.TryGetValue(entity.net.ID.Value, out Member member) ? member : null;

        private object OnEntityTakeDamage(NPCPlayer npc, HitInfo info)
        {
            Member member = MemberOf(npc);
            if (member == null || info?.Initiator == null)
                return null;
            if (info.Initiator != npc && MemberOf(info.Initiator) != null)
                return true;
            // Дорогою додому NPC не мішень: хто його зачепив, з тим він ще трохи бʼється
            if (info.InitiatorPlayer && !info.InitiatorPlayer.IsNpc && member.Returning > 0f)
            {
                StopReturning(member);
                member.FightUntil = Now + 10f;
            }
            return null;
        }

        private void OnEntityDeath(NPCPlayer npc, HitInfo info)
        {
            Member member = MemberOf(npc);
            if (member == null)
                return;
            if (member.Slot != null && member.Slot.Member == member)
                Rest(member.Slot);

            BasePlayer killer = info?.InitiatorPlayer ?? npc.lastAttacker as BasePlayer;
            if (!killer || killer.IsNpc || !killer.userID.IsSteamId())
                return;
            string name = npc.displayName;
            if (member.Group.Reward > 0 && Economics != null && Economics.Call<bool>("Deposit", killer.UserIDString, member.Group.Reward) && killer.IsConnected)
                SendReply(killer, Text("Reward", killer.UserIDString, member.Group.Reward.ToString("0.##", CultureInfo.InvariantCulture), name));
            if (member.Group.Announce)
                foreach (BasePlayer player in BasePlayer.activePlayerList)
                    SendReply(player, Text("Killed", player.UserIDString, killer.displayName, name));
        }

        private void OnEntityKill(NPCPlayer npc)
        {
            Member member = MemberOf(npc);
            if (member == null)
                return;
            _npcs.Remove(npc.net.ID.Value);
            // Зник без смерті, наприклад його прибрала гра
            if (member.Slot != null && member.Slot.Member == member)
                Rest(member.Slot);
        }
        #endregion

        #region Commands
        private string Text(string key, string player, params object[] args) => string.Format(lang.GetMessage(key, this, player), args);

        private Group Find(string name) => _settings.Groups.FirstOrDefault(g => g.Enabled && g.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

        [Command("customnpcs")]
        private void Manage(IPlayer player, string command, string[] args)
        {
            void Reply(string key, params object[] values) => player.Reply(Text(key, player.Id, values));

            if (!player.IsServer && !player.HasPermission(PermissionAdmin))
            {
                Reply("NoPermission");
                return;
            }
            string action = args.Length > 0 ? args[0].ToLowerInvariant() : string.Empty, name = string.Join(" ", args.Skip(1));
            switch (action)
            {
                case "list":
                    player.Reply(Describe(player.Id));
                    return;
                case "respawn":
                    RemoveAll();
                    _paused = false;
                    foreach (Slot slot in _slots)
                    {
                        slot.Next = 0f;
                        slot.Fails = 0;
                        slot.Force = true;
                    }
                    Reply("Respawned", _slots.Count(s => IsActive(s.Group)));
                    return;
                case "clear":
                    _paused = true;
                    Reply("Cleared", RemoveAll());
                    return;
                case "add":
                case "remove":
                case "spawn":
                    break;
                default:
                    Reply("Usage", command);
                    return;
            }

            BasePlayer admin = player.Object as BasePlayer;
            if (!admin)
            {
                Reply("PlayersOnly");
                return;
            }
            Vector3 here = admin.transform.position;
            if (action == "remove")
            {
                Point nearest = _data.Points.OrderBy(p => Vector3.Distance(p.Vector, here)).FirstOrDefault();
                if (nearest == null || Vector3.Distance(nearest.Vector, here) > PointSearch)
                {
                    Reply("NoPoint", PointSearch);
                    return;
                }
                foreach (Slot slot in _slots.Where(s => s.Place.Saved == nearest).ToArray())
                {
                    if (slot.Member != null)
                        Remove(slot.Member);
                    _slots.Remove(slot);
                }
                _data.Points.Remove(nearest);
                Save();
                Reply("Removed", nearest.Group, Mathf.RoundToInt(Vector3.Distance(nearest.Vector, here)));
                return;
            }

            Group group = Find(name);
            if (group == null)
            {
                Reply("UnknownGroup", name, string.Join(", ", _settings.Groups.Where(g => g.Enabled).Select(g => g.Name)));
                return;
            }
            if (!Npcs.Ready)
            {
                Reply("NotReady");
                return;
            }
            Vector3 wanted = here;
            if (action == "spawn")
            {
                Vector3 forward = admin.eyes.BodyForward();
                forward.y = 0f;
                wanted += forward.normalized * 4f;
            }
            Vector3? ground = Npcs.Ground(wanted, 3f);
            string refusal = ground == null ? "BadGround" : Refusal(ground.Value);
            if (refusal != null)
            {
                Reply(refusal);
                return;
            }
            if (action == "spawn")
            {
                Member member = Create(group, ground.Value, null);
                if (member == null)
                    Reply("Failed");
                else
                    Reply("Spawned", member.Npc.displayName);
                return;
            }

            // Інакше збережене місце додалося б двічі: зараз і під час підготовки карти
            if (!_built)
                Build();
            Point point = new Point { Group = group.Name, X = here.x, Y = here.y, Z = here.z };
            _data.Points.Add(point);
            Save();
            AddSlots(group, PlaceOf(point));
            Reply("Added", group.Name, group.PerPlace);
            if (_paused)
                Reply("Paused");
        }

        private string Describe(string player)
        {
            if (_settings.Groups.Count == 0)
                return Text("NoGroups", player);
            StringBuilder text = new StringBuilder();
            if (_paused)
                text.AppendLine(Text("Paused", player));
            foreach (Group group in _settings.Groups)
            {
                if (!group.Enabled)
                {
                    text.AppendLine(Text("Disabled", player, group.Name));
                    continue;
                }
                List<Slot> slots = _slots.Where(s => s.Group == group).ToList();
                text.Append(Text("List", player, group.Name, slots.Count(s => s.Member != null && Npcs.Alive(s.Member.Npc)), slots.Count,
                    slots.Select(s => s.Place).Distinct().Count()));
                if (!IsActive(group))
                    text.Append(", " + Text("Resting", player, group.Hours));
                text.AppendLine();
                int extra = _npcs.Values.Count(m => m.Group == group && m.Slot == null && Npcs.Alive(m.Npc));
                if (extra > 0)
                    text.AppendLine(Text("ListExtra", player, group.Name, extra));
            }
            return text.ToString().TrimEnd();
        }
        #endregion

        #region API
        private bool IsCustomNpc(BaseEntity entity) => MemberOf(entity) != null;
        private string GetNpcGroup(BaseEntity entity) => MemberOf(entity)?.Group.Name;

        /// <summary>Одноразовий NPC групи. null, якщо групи немає або там не можна ходити.</summary>
        private BaseEntity SpawnNpc(string name, Vector3 place)
        {
            Group group = Find(name ?? string.Empty);
            Vector3? ground = group == null || !Npcs.Ready ? null : Npcs.Ground(place, 5f);
            return ground == null ? null : Create(group, ground.Value, null)?.Npc;
        }
        #endregion
    }
}
