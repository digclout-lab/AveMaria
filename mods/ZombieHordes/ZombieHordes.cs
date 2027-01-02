using RustServerManager.Mods;
using Newtonsoft.Json;
using Oxide.Core;
using Oxide.Core.Plugins;
using Rust.Ai;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace Oxide.Plugins
{
    /// <summary>Орди зомбі, які гуртом ходять картою.</summary>
    [Info("Zombie Hordes", "Rust Server Manager PRO", "1.0.1")]
    [Description("Groups of zombies that roam the map and attack together")]
    public sealed class ZombieHordes : RustPlugin
    {
        private const string PermissionAdmin = "zombiehordes.admin";
        private const float TickSeconds = 3f, ManagerSeconds = 5f;
        /// <summary>Найдовший перехід за раз: гра не будує надто далеких шляхів.</summary>
        private const float Leg = 100f;
        private const float RoamAroundSpot = 6f, NearSpot = 12f, StragglerDistance = 20f, MergeDistance = 20f, StuckNoPlayers = 60f;
        private const int StuckTicks = 20;

        private sealed class Kind
        {
            [JsonProperty("Weight (how often it is chosen)")] public float Weight = 1f;
            [JsonProperty("Zombie")] public NpcLook Look = new NpcLook();
        }

        private sealed class Settings
        {
            [JsonProperty("Hordes on the map")] public int Count = 5;
            [JsonProperty("Zombies in a new horde, from")] public int StartMin = 4;
            [JsonProperty("Zombies in a new horde, to")] public int StartMax = 8;
            [JsonProperty("Most zombies in one horde")] public int MaxSize = 15;
            [JsonProperty("New horde instead of a destroyed one after, seconds")] public float RespawnDelay = 900f;
            [JsonProperty("Roams within this distance of the place where it appeared, metres (0 = the whole map)")] public float Roam = 400f;
            [JsonProperty("The whole horde attacks a player whom one zombie sees within, metres")] public float Sight = 40f;
            [JsonProperty("Forgets a player whom nobody sees after, seconds")] public float Forget = 20f;
            [JsonProperty("Hordes that meet join together")] public bool Merge = true;
            [JsonProperty("A new zombie appears where the horde killed a player or an NPC")] public bool Growth = true;
            [JsonProperty("Only at night")] public bool OnlyAtNight;
            [JsonProperty("Do not appear in safe zones")] public bool AvoidSafeZones = true;
            [JsonProperty("Do not appear closer to buildings with a tool cupboard than, metres (0 = anywhere)")] public float AvoidBuildings = 50f;
            [JsonProperty("Do not appear closer to players than, metres")] public float AvoidPlayers = 100f;
            [JsonProperty("Economics money for a killed zombie (0 = none)")] public double Reward;

            [JsonProperty("Kinds of zombies", ObjectCreationHandling = ObjectCreationHandling.Replace)]
            public List<Kind> Kinds = new List<Kind>
            {
                new Kind { Weight = 70f, Look = new NpcLook { Names = new List<string> { "Zombie", "Walker" }, Health = 200f } },
                new Kind { Weight = 20f, Look = new NpcLook { Names = new List<string> { "Runner" }, Health = 120f, Speed = 1.3f } },
                new Kind { Weight = 10f, Look = new NpcLook { Names = new List<string> { "Brute" }, Health = 500f, Damage = 1.5f, Speed = 0.8f } }
            };
        }

        private sealed class Member
        {
            internal NPCPlayer Npc;
            internal BaseAIBrain Brain;
            internal NpcLook Look;
            internal Vector3 Spot;
            internal bool Ready, Running;
            internal int Stuck;

            internal Vector3 Position => Npc.transform.position;
            internal bool Fights => Brain.CurrentState != null && (Brain.CurrentState.StateType == AIState.Chase || Brain.CurrentState.StateType == AIState.Attack);
        }

        private sealed class Horde
        {
            internal readonly List<Member> Members = new List<Member>();
            internal Vector3 Home, Goal;
            internal bool Natural, Resting;
            internal float GoalUntil, TargetUntil;
            internal BasePlayer Target;
            internal Timer Timer;

            /// <summary>Орда там, де її ватажок: середнє зіпсував би один відсталий.</summary>
            internal Vector3 Position => Members[0].Position;
        }

        [PluginReference] private Plugin Economics;

        private readonly List<Horde> _hordes = new List<Horde>();
        private readonly Dictionary<BaseEntity, Horde> _owners = new Dictionary<BaseEntity, Horde>();
        /// <summary>Коли зʼявляться орди, яких бракує.</summary>
        private readonly List<float> _due = new List<float>();
        private Settings _settings;
        private bool _started;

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
            _settings.MaxSize = Math.Max(1, _settings.MaxSize);
            _settings.StartMin = Mathf.Clamp(_settings.StartMin, 1, _settings.MaxSize);
            _settings.StartMax = Mathf.Clamp(_settings.StartMax, _settings.StartMin, _settings.MaxSize);
            _settings.Kinds = _settings.Kinds?.Where(k => k?.Look != null).ToList() ?? new List<Kind>();
            if (_settings.Kinds.Count == 0)
                _settings.Kinds = new Settings().Kinds;
            SaveConfig();
        }

        protected override void LoadDefaultMessages() => lang.RegisterMessages(new Dictionary<string, string>
        {
            ["NoPermission"] = "You are not allowed to use this command",
            ["Usage"] = "/horde list - where the hordes are\n/horde spawn [size] - a horde near you\n/horde clear - remove all hordes\n/horde respawn - remove all hordes and create new ones now",
            ["None"] = "There are no hordes",
            ["List"] = "Hordes: {0}",
            ["Line"] = "{0}: {1} zombies",
            ["LineFight"] = "{0}: {1} zombies, attacking {2}",
            ["OnlyPlayer"] = "Only a player in the game can do this: the horde appears near you",
            ["NotReady"] = "The server is still preparing the map for NPCs, try later",
            ["NoPlace"] = "Zombies can not walk here",
            ["Spawned"] = "A horde of {0} zombies appeared",
            ["Cleared"] = "Hordes removed: {0}",
            ["Respawning"] = "Hordes removed: {0}. New ones will appear in a moment",
            ["Reward"] = "You got {0} for the zombie"
        }, this);

        private void Init() => permission.RegisterPermission(PermissionAdmin, this);

        private void OnServerInitialized() => timer.Every(ManagerSeconds, Manage);

        private void Unload()
        {
            RemoveAll();
            // На випадок зомбі, який уже не в орді, але ще на карті
            Npcs.Clear(BaseNetworkable.serverEntities.OfType<ScarecrowNPC>().Where(Npcs.IsMine));
            Npcs.ForgetAll();
        }

        private string Text(string key, BasePlayer player, params object[] args) => string.Format(lang.GetMessage(key, this, player?.UserIDString), args);
        #endregion

        #region Hordes on the map
        private static bool IsNight => TOD_Sky.Instance && TOD_Sky.Instance.IsNight;

        private void Manage()
        {
            if (!Npcs.Ready)
                return;
            float now = Time.realtimeSinceStartup;
            if (_settings.OnlyAtNight && !IsNight)
            {
                foreach (Horde horde in _hordes.Where(h => h.Natural && !h.Target).ToArray())
                    Remove(horde);
                _due.Clear();
                _started = false;
                return;
            }

            int missing = _settings.Count - _hordes.Count(h => h.Natural) - _due.Count;
            for (int i = 0; i < missing; i++)
                _due.Add(_started ? now + _settings.RespawnDelay : now);
            _started = true;

            // Не більше однієї орди за раз, щоб сервер не завмирав
            int ready = _due.FindIndex(time => time <= now);
            if (ready >= 0 && FindPlace() is Vector3 place && SpawnHorde(place, UnityEngine.Random.Range(_settings.StartMin, _settings.StartMax + 1), true) != null)
                _due.RemoveAt(ready);
        }

        private Vector3? FindPlace()
        {
            float half = World.Size * 0.48f;
            for (int i = 0; i < 30; i++)
            {
                Vector3 point = new Vector3(UnityEngine.Random.Range(-half, half), 0f, UnityEngine.Random.Range(-half, half));
                point.y = TerrainMeta.HeightMap.GetHeight(point);
                if (point.y > 0.5f && Npcs.Ground(point, 5f) is Vector3 place && MayAppear(place))
                    return place;
            }
            return null;
        }

        private bool MayAppear(Vector3 place)
        {
            foreach (BasePlayer player in BasePlayer.activePlayerList)
                if (Vector3.Distance(player.transform.position, place) < _settings.AvoidPlayers)
                    return false;
            if (_settings.AvoidSafeZones && IsSafe(place))
                return false;
            if (_settings.AvoidBuildings <= 0f)
                return true;
            List<BuildingBlock> blocks = new List<BuildingBlock>();
            Vis.Entities(place, _settings.AvoidBuildings, blocks, Rust.Layers.Mask.Construction);
            return !blocks.Any(b => b.GetBuilding()?.HasBuildingPrivileges() == true);
        }

        private static bool IsSafe(Vector3 place) =>
            TriggerSafeZone.IsBoundsInsideSafeZone(new OBB(place, Quaternion.identity, new Bounds(Vector3.up, Vector3.one)), false);

        private Horde SpawnHorde(Vector3 place, int size, bool natural)
        {
            Horde horde = new Horde { Home = place, Goal = place, Natural = natural, Resting = true, GoalUntil = Time.realtimeSinceStartup + 10f };
            for (int i = 0; i < size; i++)
                AddZombie(horde, Around(place, 3f, 7f));
            if (horde.Members.Count == 0)
                return null;
            _hordes.Add(horde);
            horde.Timer = timer.Every(TickSeconds, () => Tick(horde));
            Interface.CallHook("OnHordeSpawned", place, horde.Members.Count);
            return horde;
        }

        /// <summary>Прохідне місце неподалік, а якщо такого немає, то сама точка.</summary>
        private static Vector3 Around(Vector3 center, float from, float to)
        {
            for (int i = 0; i < 4; i++)
            {
                Vector2 way = UnityEngine.Random.insideUnitCircle.normalized * UnityEngine.Random.Range(from, to);
                if (Npcs.Ground(center + new Vector3(way.x, 0f, way.y), 2f) is Vector3 place)
                    return place;
            }
            return center;
        }

        private bool AddZombie(Horde horde, Vector3 place)
        {
            NpcLook look = PickLook();
            NPCPlayer npc = Npcs.Spawn(Npcs.Zombie, look, place);
            if (!npc)
                return false;
            BaseAIBrain brain = npc.GetComponent<BaseAIBrain>();
            if (!brain)
            {
                npc.Kill();
                return false;
            }
            // Інакше зомбі біля памʼятки завмирає, коли поруч немає гравців, і відстає від орди
            brain.AllowedToSleep = false;
            horde.Members.Add(new Member { Npc = npc, Brain = brain, Look = look, Spot = place });
            _owners[npc] = horde;
            return true;
        }

        private NpcLook PickLook()
        {
            float roll = UnityEngine.Random.Range(0f, _settings.Kinds.Sum(k => Math.Max(0f, k.Weight)));
            foreach (Kind kind in _settings.Kinds)
                if (kind.Weight > 0f && (roll -= kind.Weight) <= 0f)
                    return kind.Look;
            return _settings.Kinds[0].Look;
        }

        private void Remove(Horde horde)
        {
            horde.Timer?.Destroy();
            _hordes.Remove(horde);
            foreach (Member member in horde.Members)
                _owners.Remove(member.Npc);
            Npcs.Clear(horde.Members.Select(m => m.Npc));
            horde.Members.Clear();
        }

        private int RemoveAll()
        {
            int count = _hordes.Count;
            foreach (Horde horde in _hordes.ToArray())
                Remove(horde);
            return count;
        }
        #endregion

        #region Behaviour
        private void Tick(Horde horde)
        {
            for (int i = horde.Members.Count - 1; i >= 0; i--)
                if (!Npcs.Alive(horde.Members[i].Npc))
                    Lose(horde, horde.Members[i], null);
            if (horde.Members.Count == 0)
                return;

            foreach (Member member in horde.Members)
                if (!member.Ready)
                    Prepare(member);

            float now = Time.realtimeSinceStartup;
            if (!ReferenceEquals(horde.Target, null))
            {
                if (!IsPrey(horde.Target))
                    ForgetTarget(horde);
                else if (Sees(horde, horde.Target))
                    horde.TargetUntil = now + _settings.Forget;
                else if (now > horde.TargetUntil)
                    ForgetTarget(horde);
            }
            if (!horde.Target && FindTarget(horde) is BasePlayer found)
            {
                horde.Target = found;
                horde.TargetUntil = now + _settings.Forget;
            }

            if (horde.Target)
                foreach (Member member in horde.Members)
                    Attack(member, horde.Target);
            else if (!TryMerge(horde))
                Walk(horde, now);
        }

        /// <summary>Мозок NPC запускається на кадр пізніше за появу, тому частину налаштувань можна дати тільки тепер.</summary>
        private static void Prepare(Member member)
        {
            BaseNavigator navigator = member.Brain.Navigator;
            if (!navigator || member.Brain.Events == null || member.Brain.Senses == null)
                return;
            // Гра сама водить зомбі навколо «дому», коли їм нічого робити. Дім пересуваємо разом з ордою,
            // тому власна прогулянка гри веде туди ж, куди й ми, а не заважає.
            if (member.Npc is ScarecrowNPC zombie)
                zombie.RoamAroundHomePoint = true;
            navigator.BestRoamPointMaxDistance = RoamAroundSpot;
            navigator.MaxRoamDistanceFromHome = RoamAroundSpot;
            member.Brain.Senses.ignorePlayer = player => !player.IsNpc && !IsPrey(player);
            Npcs.SetHome(member.Npc, member.Spot);
            member.Ready = true;
        }

        private static bool IsPrey(BasePlayer player) =>
            player && !player.IsNpc && !player.IsDestroyed && !player.IsDead() && !player.IsSleeping() && !player.IsSpectating() && !player.IsInTutorial
            && !(player.IsFlying && (player.IsAdmin || player.IsDeveloper)) && !player.InSafeZone()
            && !SimpleAIMemory.PlayerIgnoreList.Contains(player); // невидимі адміністратори

        private bool Sees(Horde horde, BasePlayer player)
        {
            foreach (Member member in horde.Members)
                if (Vector3.Distance(member.Position, player.transform.position) <= _settings.Sight && member.Npc is ScarecrowNPC zombie && zombie.CanSeeTarget(player))
                    return true;
            return false;
        }

        private BasePlayer FindTarget(Horde horde)
        {
            BasePlayer best = null;
            float bestDistance = _settings.Sight;
            foreach (Member member in horde.Members)
            {
                List<BaseEntity> known = member.Brain.Senses?.Memory?.Targets;
                if (known == null)
                    continue;
                foreach (BaseEntity entity in known)
                {
                    if (!(entity is BasePlayer player) || !IsPrey(player))
                        continue;
                    float distance = Vector3.Distance(member.Position, player.transform.position);
                    if (distance <= bestDistance)
                        (best, bestDistance) = (player, distance);
                }
            }
            return best;
        }

        private void Alert(Horde horde, BasePlayer attacker)
        {
            if (!IsPrey(attacker))
                return;
            horde.TargetUntil = Time.realtimeSinceStartup + _settings.Forget;
            if (horde.Target == attacker)
                return;
            // Поки орда бачить попередню жертву, вона її не кидає
            if (horde.Target && IsPrey(horde.Target) && Sees(horde, horde.Target))
                return;
            ForgetTarget(horde);
            horde.Target = attacker;
            foreach (Member member in horde.Members)
                Attack(member, attacker);
        }

        private static void Attack(Member member, BasePlayer target)
        {
            BaseAIBrain brain = member.Brain;
            if (!member.Ready || !Npcs.Alive(member.Npc))
                return;
            Npcs.Attack(member.Npc, target);
            if (member.Fights)
                return;
            if (Vector3.Distance(member.Position, target.transform.position) <= brain.SenseRange)
            {
                AIStateContainer chase = brain.AIDesign?.GetFirstStateContainerOfType(AIState.Chase);
                if (chase != null)
                {
                    brain.Events.Memory.Entity.Set(target, Math.Max(0, chase.InputMemorySlot));
                    if (brain.SwitchToState(AIState.Chase, chase.ID))
                        return;
                }
            }
            // Здалеку гра не дає зомбі гнатися, тому спершу підводимо його ближче
            Npcs.Go(member.Npc, Npcs.Ground(target.transform.position, 5f) ?? target.transform.position, true);
        }

        private static void ForgetTarget(Horde horde)
        {
            BasePlayer target = horde.Target;
            horde.Target = null;
            if (ReferenceEquals(target, null))
                return;
            foreach (Member member in horde.Members)
            {
                SimpleAIMemory memory = member.Brain ? member.Brain.Senses?.Memory : null;
                AIMemoryBank<BaseEntity> slots = member.Brain ? member.Brain.Events?.Memory?.Entity : null;
                if (memory == null || slots == null)
                    continue;
                memory.All.RemoveAll(seen => ReferenceEquals(seen.Entity, target));
                memory.Players.Remove(target);
                memory.Targets.Remove(target);
                memory.Threats.Remove(target);
                memory.LOS.Remove(target);
                for (int i = 0; i < slots.slotCount; i++)
                    if (ReferenceEquals(slots.Get(i), target))
                        slots.Remove(i);
            }
        }

        private void Walk(Horde horde, float now)
        {
            if (!horde.Resting && Vector3.Distance(horde.Position, horde.Goal) < NearSpot)
            {
                horde.Resting = true;
                horde.GoalUntil = now + UnityEngine.Random.Range(10f, 30f);
            }
            if (now > horde.GoalUntil)
                PickGoal(horde, now);

            foreach (Member member in horde.Members)
                if (member.Ready && !member.Fights)
                    Lead(horde, member);
        }

        private void PickGoal(Horde horde, float now)
        {
            Member leader = horde.Members[0];
            BaseNavigator navigator = leader.Brain.Navigator;
            if (!leader.Ready || !navigator)
                return;
            for (int i = 0; i < 4; i++)
            {
                Vector2 way = UnityEngine.Random.insideUnitCircle;
                way = _settings.Roam > 0f ? way * _settings.Roam : way.normalized * UnityEngine.Random.Range(Leg / 2f, Leg);
                Vector3 far = (_settings.Roam > 0f ? horde.Home : horde.Position) + new Vector3(way.x, 0f, way.y);
                Vector3 point = Vector3.MoveTowards(horde.Position, far, Leg);
                point.y = TerrainMeta.HeightMap.GetHeight(point);
                if (Vector3.Distance(point, horde.Position) < Leg / 4f || !(Npcs.Ground(point, 5f) is Vector3 goal) || _settings.AvoidSafeZones && IsSafe(goal))
                    continue;
                // Гра відмовляє, якщо туди немає суцільного шляху
                if (!navigator.SetDestination(goal, BaseNavigator.NavigationSpeed.Normal, 0f, 0f))
                    continue;
                horde.Goal = goal;
                horde.Resting = false;
                horde.GoalUntil = now + 180f;
                foreach (Member member in horde.Members)
                    Assign(member, member == leader ? goal : Around(goal, 2f, 6f));
                return;
            }
            // Можливо, застряг сам ватажок: хай наступного разу веде інший
            horde.Members.RemoveAt(0);
            horde.Members.Add(leader);
        }

        private static void Assign(Member member, Vector3 spot)
        {
            member.Spot = spot;
            Npcs.SetHome(member.Npc, spot);
        }

        private static void Lead(Horde horde, Member member)
        {
            BaseNavigator navigator = member.Brain.Navigator;
            if (!navigator || Vector3.Distance(member.Position, member.Spot) < NearSpot)
            {
                member.Stuck = 0;
                return;
            }
            float behind = Vector3.Distance(member.Position, horde.Position);
            bool run = behind > StragglerDistance;
            if (navigator.Moving && run == member.Running && Vector3.Distance(navigator.Destination, member.Spot) < NearSpot)
            {
                member.Stuck = 0;
                return;
            }
            member.Running = run;
            if (navigator.SetDestination(member.Spot, run ? BaseNavigator.NavigationSpeed.Fast : BaseNavigator.NavigationSpeed.Normal, 0f, 0f))
            {
                member.Stuck = 0;
                return;
            }
            // Шляху до своїх немає вже хвилину: переносимо, якщо цього ніхто не побачить
            if (++member.Stuck < StuckTicks || !run)
                return;
            member.Stuck = 0;
            foreach (BasePlayer player in BasePlayer.activePlayerList)
                if (Vector3.Distance(player.transform.position, member.Position) < StuckNoPlayers || Vector3.Distance(player.transform.position, horde.Position) < StuckNoPlayers)
                    return;
            navigator.Warp(Around(horde.Position, 2f, 5f));
        }

        private bool TryMerge(Horde horde)
        {
            if (!_settings.Merge)
                return false;
            Horde other = _hordes.FirstOrDefault(h => h != horde && h.Members.Count > 0 && h.Members.Count + horde.Members.Count <= _settings.MaxSize
                && Npcs.Alive(h.Members[0].Npc) && Vector3.Distance(h.Position, horde.Position) < MergeDistance);
            if (other == null)
                return false;
            Horde big = other.Members.Count > horde.Members.Count ? other : horde, small = big == horde ? other : horde;
            small.Timer?.Destroy();
            _hordes.Remove(small);
            foreach (Member member in small.Members)
            {
                _owners[member.Npc] = big;
                Assign(member, Around(big.Goal, 2f, 6f));
            }
            big.Members.AddRange(small.Members);
            small.Members.Clear();
            big.Natural |= small.Natural;
            return true;
        }
        #endregion

        #region Damage and death
        private void OnEntityTakeDamage(BaseCombatEntity entity, HitInfo info)
        {
            if (entity is ScarecrowNPC && info?.InitiatorPlayer is BasePlayer attacker && attacker && !attacker.IsNpc && _owners.TryGetValue(entity, out Horde horde))
                Alert(horde, attacker);
        }

        private void OnEntityDeath(BaseCombatEntity entity, HitInfo info)
        {
            if (_owners.Count == 0 || !(entity is BasePlayer victim))
                return;
            if (_owners.TryGetValue(victim, out Horde horde))
            {
                BasePlayer killer = info?.InitiatorPlayer ? info.InitiatorPlayer : victim.lastAttacker as BasePlayer;
                if (!killer || killer.IsNpc)
                    killer = null;
                Lose(horde, horde.Members.Find(m => m.Npc == victim), killer);
                Reward(killer);
                return;
            }
            if (!_settings.Growth || !info?.Initiator || !_owners.TryGetValue(info.Initiator, out Horde winner))
                return;
            Vector3 place = victim.transform.position;
            NextTick(() =>
            {
                if (_hordes.Contains(winner) && winner.Members.Count < _settings.MaxSize && Npcs.Ground(place, 5f) is Vector3 ground)
                    AddZombie(winner, ground);
            });
        }

        private void Lose(Horde horde, Member member, BasePlayer killer)
        {
            if (member == null)
                return;
            Vector3 place = member.Npc ? member.Position : horde.Goal;
            horde.Members.Remove(member);
            _owners.Remove(member.Npc);
            if (horde.Members.Count > 0)
                return;
            horde.Timer?.Destroy();
            _hordes.Remove(horde);
            Interface.CallHook("OnHordeKilled", place, killer);
        }

        private void Reward(BasePlayer killer)
        {
            if (!killer || _settings.Reward <= 0 || Economics == null || !Economics.Call<bool>("Deposit", killer.UserIDString, _settings.Reward))
                return;
            SendReply(killer, Text("Reward", killer, _settings.Reward.ToString("0.##", CultureInfo.InvariantCulture)));
        }
        #endregion

        #region API
        private bool IsHordeZombie(BaseEntity entity) => entity && _owners.ContainsKey(entity);
        private int GetHordeCount() => _hordes.Count;
        #endregion

        #region Commands
        [ChatCommand("horde")]
        private void HordeChat(BasePlayer player, string command, string[] args) =>
            SendReply(player, Execute(player, args.Length > 0 ? args[0].ToLower() : "", args.Length > 1 ? args[1] : ""));

        [ConsoleCommand("horde.list")]
        private void HordeList(ConsoleSystem.Arg arg) => arg.ReplyWith(Execute(arg.Player(), "list", ""));

        [ConsoleCommand("horde.spawn")]
        private void HordeSpawn(ConsoleSystem.Arg arg) => arg.ReplyWith(Execute(arg.Player(), "spawn", arg.GetString(0, "")));

        [ConsoleCommand("horde.clear")]
        private void HordeClear(ConsoleSystem.Arg arg) => arg.ReplyWith(Execute(arg.Player(), "clear", ""));

        [ConsoleCommand("horde.respawn")]
        private void HordeRespawn(ConsoleSystem.Arg arg) => arg.ReplyWith(Execute(arg.Player(), "respawn", ""));

        /// <summary>player порожній, коли команду дала консоль сервера.</summary>
        private string Execute(BasePlayer player, string action, string value)
        {
            if (player && !permission.UserHasPermission(player.UserIDString, PermissionAdmin))
                return Text("NoPermission", player);
            switch (action)
            {
                case "list":
                    Horde[] alive = _hordes.Where(h => h.Members.Count > 0 && h.Members[0].Npc).ToArray();
                    return alive.Length == 0 ? Text("None", player) : Text("List", player, alive.Length) + "\n" + string.Join("\n", alive.Select(h =>
                        Text(h.Target ? "LineFight" : "Line", player, MapHelper.PositionToString(h.Position), h.Members.Count, h.Target ? h.Target.displayName : "")));
                case "spawn":
                    if (!player)
                        return Text("OnlyPlayer", null);
                    if (!Npcs.Ready)
                        return Text("NotReady", player);
                    if (!int.TryParse(value, out int size))
                        size = UnityEngine.Random.Range(_settings.StartMin, _settings.StartMax + 1);
                    Horde horde = Npcs.Ground(player.transform.position, 10f) is Vector3 place ? SpawnHorde(place, Mathf.Clamp(size, 1, _settings.MaxSize), false) : null;
                    return horde == null ? Text("NoPlace", player) : Text("Spawned", player, horde.Members.Count);
                case "clear":
                    return Text("Cleared", player, RemoveAll());
                case "respawn":
                    int count = RemoveAll();
                    _due.Clear();
                    _started = false;
                    return Text("Respawning", player, count);
                default:
                    return Text("Usage", player);
            }
        }
        #endregion
    }
}
