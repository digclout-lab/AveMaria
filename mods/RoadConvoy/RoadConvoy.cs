using RustServerManager.Mods;
using HarmonyLib;
using Newtonsoft.Json;
using Oxide.Core;
using Oxide.Core.Plugins;
using Rust;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Oxide.Plugins
{
    /// <summary>Подія: броньовані машини везуть дорогою замкнений ящик.</summary>
    [Info("Road Convoy", "Rust Server Manager PRO", "1.0.1")]
    [Description("Armed vehicles carry a locked crate along a road")]
    public sealed class RoadConvoy : RustPlugin
    {
        private const string PermissionAdmin = "roadconvoy.admin",
            Bradley = "assets/prefabs/npc/m2bradley/bradleyapc.prefab",
            Car = "assets/content/vehicles/modularcar/car_chassis_4module.entity.prefab",
            Crate = "assets/prefabs/deployable/chinooklockedcrate/codelockedhackablecrate.prefab",
            Circle = "assets/prefabs/tools/map/genericradiusmarker.prefab",
            Label = "assets/prefabs/deployable/vendingmachine/vending_mapmarker.prefab";
        private const int GroundMask = Layers.Mask.Default | Layers.Mask.World | Layers.Mask.Terrain;
        private const float MarkerPeriod = 3f;

        private enum State { None, Driving, Stopped, Won }

        #region Settings
        private sealed class VehicleSettings
        {
            [JsonProperty("Prefab")] public string Prefab = Bradley;
            [JsonProperty("Modules of the car, from front to back", ObjectCreationHandling = ObjectCreationHandling.Replace)] public List<string> Modules = new List<string>();
            [JsonProperty("Health (Bradley only, other vehicles can not be destroyed)")] public float Health = 1000f;
            [JsonProperty("Guards")] public int Guards = 2;
            [JsonProperty("Carries the crate")] public bool Crate;
            [JsonProperty("Raise above the road, metres")] public float Raise;
        }

        private sealed class Settings
        {
            [JsonProperty("Starts by itself")] public bool Auto = true;
            [JsonProperty("Minutes between convoys, from")] public float MinMinutes = 60f;
            [JsonProperty("Minutes between convoys, to")] public float MaxMinutes = 120f;
            [JsonProperty("Players online to start by itself")] public int Players = 3;
            [JsonProperty("Lasts, minutes")] public float Minutes = 45f;
            [JsonProperty("Crate stays after the victory, minutes")] public float CrateMinutes = 20f;
            [JsonProperty("Vanishes when there are no players within, metres")] public float VanishDistance = 100f;
            [JsonProperty("Vanishes anyway this many minutes later")] public float VanishLimit = 10f;

            [JsonProperty("Speed, metres per second")] public float Speed = 5f;
            [JsonProperty("Distance between vehicles, metres")] public float Spacing = 13f;
            [JsonProperty("Shortest suitable road, metres")] public float RoadLength = 500f;
            [JsonProperty("Vehicles in order", ObjectCreationHandling = ObjectCreationHandling.Replace)]
            public List<VehicleSettings> Vehicles = new List<VehicleSettings>
            {
                new VehicleSettings(),
                new VehicleSettings { Prefab = Car, Guards = 3, Crate = true, Modules = new List<string> { "vehicle.1mod.cockpit.with.engine", "vehicle.1mod.passengers.armored", "vehicle.2mod.flatbed" } },
                new VehicleSettings { Prefab = Car, Guards = 3, Modules = new List<string> { "vehicle.1mod.cockpit.with.engine", "vehicle.1mod.passengers.armored", "vehicle.1mod.passengers.armored", "vehicle.1mod.storage" } }
            };

            [JsonProperty("Guard")] public NpcLook Guard = new NpcLook { Names = new List<string> { "Convoy Guard" }, Sight = 60f, Roam = 12f };
            [JsonProperty("Drives on after seconds without a fight")] public float CalmSeconds = 120f;
            [JsonProperty("Crates that Bradley drops")] public int BradleyCrates = 3;

            [JsonProperty("Hack time, seconds (not longer than hackablelockedcrate.requiredhackseconds)")] public float HackSeconds = 600f;
            [JsonProperty("Use own loot for the crate instead of the game's")] public bool OwnLoot;
            [JsonProperty("Own loot", ObjectCreationHandling = ObjectCreationHandling.Replace)] public List<LootEntry> Loot = new List<LootEntry> { new LootEntry { Item = "scrap", Min = 200, Max = 400 } };
            [JsonProperty("Reward for the victory (Economics, divided by damage, 0 = none)")] public double Reward = 1000;

            [JsonProperty("Circle on the map")] public bool ShowCircle = true;
            [JsonProperty("Circle radius")] public float CircleRadius = 0.2f;
            [JsonProperty("Circle colour")] public string CircleColor = "#d9531e";
            [JsonProperty("Name on the map")] public bool ShowName = true;
        }

        private Settings _settings;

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
            _settings.Speed = Mathf.Clamp(_settings.Speed, 0.5f, 20f);
            _settings.Spacing = Mathf.Max(_settings.Spacing, 6f);
            SaveConfig();
        }

        protected override void LoadDefaultMessages() => lang.RegisterMessages(new Dictionary<string, string>
        {
            ["Started"] = "An armed convoy with a locked crate is on the road in {0}. Stop it and take the crate!",
            ["Stopped"] = "The convoy is under attack in {0}, the guards are out!",
            ["MovesOn"] = "The attack is over, the convoy drives on",
            ["Victory"] = "The convoy in {0} is defeated, the crate can be hacked now",
            ["Ended"] = "The convoy is gone",
            ["Reward"] = "Your share for the convoy: {0}",
            ["CrateLocked"] = "Kill all the guards and the Bradley first",
            ["VehicleLocked"] = "You can not use convoy vehicles",
            ["Marker"] = "Convoy",
            ["None"] = "There is no convoy now",
            ["WhereDriving"] = "The convoy is driving in {0}",
            ["WhereStopped"] = "The convoy is stopped in {0}, guards left: {1}",
            ["WhereWon"] = "The convoy in {0} is defeated, its crate is still there",
            ["NoPermission"] = "You are not allowed to control the convoy",
            ["Already"] = "The convoy is already on the road",
            ["NoRoad"] = "There is no suitable road on this map, the convoy can not start",
            ["NoCrate"] = "The list of convoy vehicles in the settings is empty",
            ["Failed"] = "The convoy could not start, see the server log",
            ["StartedReply"] = "The convoy started in {0}",
            ["StoppedReply"] = "The convoy is removed"
        }, this);
        #endregion

        #region Route
        /// <summary>Замкнена лінія: правою смугою до кінця дороги, розворот і назад.</summary>
        private sealed class Route
        {
            private readonly Vector3[] _points;
            private readonly float[] _marks;
            internal float Length => _marks[_marks.Length - 1];

            private Route(List<Vector3> loop)
            {
                loop.Add(loop[0]);
                _points = loop.ToArray();
                _marks = new float[_points.Length];
                for (int i = 1; i < _points.Length; i++)
                    _marks[i] = _marks[i - 1] + Vector3.Distance(_points[i - 1], _points[i]);
            }

            internal Vector3 At(float distance)
            {
                distance = Mathf.Repeat(distance, Length);
                int index = Array.BinarySearch(_marks, distance);
                if (index < 0)
                    index = ~index;
                index = Mathf.Clamp(index, 1, _marks.Length - 1);
                return Vector3.Lerp(_points[index - 1], _points[index], Mathf.InverseLerp(_marks[index - 1], _marks[index], distance));
            }

            internal static List<Vector3> Line(PathList road)
            {
                List<Vector3> line = new List<Vector3>();
                PathInterpolator path = road.Path;
                if (path?.Points == null)
                    return line;
                // Початок і кінець дороги бувають обрізані: там вона заходить у монумент
                int last = Math.Min(path.MaxIndex, path.Points.Length - 1);
                for (int i = Math.Max(0, path.MinIndex); i <= last; i++)
                    if (line.Count == 0 || Vector3.Distance(line[line.Count - 1], path.Points[i]) > 0.5f)
                        line.Add(path.Points[i]);
                return line;
            }

            internal static float Measure(List<Vector3> line)
            {
                float length = 0f;
                for (int i = 1; i < line.Count; i++)
                    length += Vector3.Distance(line[i - 1], line[i]);
                return length;
            }

            internal static Route Build(PathList road)
            {
                List<Vector3> line = Line(road);
                float side = Mathf.Clamp(road.Width * 0.2f, 1.5f, 3f);
                if (road.Path.Circular)
                {
                    if (Vector3.Distance(line[0], line[line.Count - 1]) < 0.5f)
                        line.RemoveAt(line.Count - 1);
                    return new Route(Lane(line, side, true));
                }
                List<Vector3> loop = Lane(line, side, false);
                Turn(loop, line, side);
                line.Reverse();
                loop.AddRange(Lane(line, side, false));
                Turn(loop, line, side);
                return new Route(loop);
            }

            private static Vector3 Right(Vector3 from, Vector3 to) => Vector3.Cross(Vector3.up, to - from).normalized;

            private static List<Vector3> Lane(List<Vector3> line, float side, bool closed)
            {
                List<Vector3> lane = new List<Vector3>(line.Count);
                for (int i = 0; i < line.Count; i++)
                {
                    Vector3 before = i > 0 ? line[i - 1] : closed ? line[line.Count - 1] : line[i];
                    Vector3 after = i < line.Count - 1 ? line[i + 1] : closed ? line[0] : line[i];
                    lane.Add(line[i] + Right(before, after) * side);
                }
                return lane;
            }

            private static void Turn(List<Vector3> loop, List<Vector3> line, float side)
            {
                Vector3 end = line[line.Count - 1], right = Right(line[line.Count - 2], end);
                for (int angle = 30; angle < 180; angle += 30)
                    loop.Add(end + Quaternion.AngleAxis(-angle, Vector3.up) * right * side);
            }
        }

        private Route FindRoute()
        {
            List<PathList> roads = TerrainMeta.Path ? TerrainMeta.Path.Roads : null;
            if (roads == null)
                return null;
            float need = Mathf.Max(_settings.RoadLength, _settings.Vehicles.Count * _settings.Spacing);
            List<PathList> fit = roads.Where(r => r?.Path != null && Route.Measure(Route.Line(r)) >= need).ToList();
            // Стежки вузькі й нерівні, беремо їх лише тоді, коли нормальних доріг немає
            List<PathList> wide = fit.Where(r => r.Hierarchy < 2).ToList();
            if (wide.Count > 0)
                fit = wide;
            return fit.Count == 0 ? null : Route.Build(fit[UnityEngine.Random.Range(0, fit.Count)]);
        }
        #endregion

        #region Vehicles
        /// <summary>Гра повертає обʼєкти в запас і видає знову, тому свій упізнаємо ще й за номером.</summary>
        private sealed class Part
        {
            internal readonly BaseEntity Entity;
            internal readonly ulong Id;

            internal Part(BaseEntity entity)
            {
                Entity = entity;
                Id = entity.net.ID.Value;
            }

            internal bool Exists => Entity && !Entity.IsDestroyed && Entity.net != null && Entity.net.ID.Value == Id;
        }

        private sealed class Vehicle
        {
            internal VehicleSettings Settings;
            internal Part Part;
            internal float Distance, Half, Height;
            internal float Front, Back, FrontGoal, BackGoal;
            internal Vector3 Up = Vector3.up, UpGoal = Vector3.up;
            internal int Crew;
            internal readonly List<NPCPlayer> Out = new List<NPCPlayer>();
            internal bool Alive => Part.Exists && !(Part.Entity is BaseCombatEntity body && body.IsDead());
            internal BradleyAPC Tank => Alive ? Part.Entity as BradleyAPC : null;
        }

        private sealed class Driver : MonoBehaviour
        {
            internal RoadConvoy Convoy;

            private void FixedUpdate()
            {
                try
                {
                    Convoy?.Drive(Time.fixedDeltaTime);
                }
                catch (Exception e)
                {
                    RoadConvoy convoy = Convoy;
                    Convoy = null;
                    convoy.PrintError("Driving failed, the convoy is removed: " + e);
                    convoy.End();
                }
            }
        }

        private static RoadConvoy _instance;
        [PluginReference] private Plugin Economics;

        private readonly List<Vehicle> _vehicles = new List<Vehicle>();
        private readonly List<Part> _parts = new List<Part>();
        private readonly HashSet<ulong> _ids = new HashSet<ulong>();
        private readonly Dictionary<ulong, float> _damage = new Dictionary<ulong, float>();
        private State _state;
        private Route _route;
        private Driver _driver;
        private Part _crate;
        private Vehicle _carrier;
        private MapMarkerGenericRadius _circle;
        private VendingMachineMapMarker _label;
        private Timer _tick, _next;
        private int _probe;
        private bool _settled;
        private float _stoppedAt, _lastFight, _lastOrder, _endAt, _markersAt;

        private Vector3 Place => _crate != null && _crate.Exists ? _crate.Entity.transform.position
            : _vehicles.FirstOrDefault(v => v.Part.Exists)?.Part.Entity.transform.position ?? Vector3.zero;
        private string Grid => MapHelper.PositionToString(Place);
        private int GuardsLeft => _vehicles.Sum(v => v.Out.Count(IsAlive));

        private static bool IsAlive(NPCPlayer npc) => Npcs.Alive(npc) && Npcs.IsMine(npc);

        private Part Own(BaseEntity entity)
        {
            Part part = new Part(entity);
            _parts.Add(part);
            _ids.Add(part.Id);
            return part;
        }

        private static T Create<T>(string prefab, Vector3 place, Quaternion rotation, Action<T> prepare = null) where T : BaseEntity
        {
            BaseEntity entity = GameManager.server.CreateEntity(prefab, place, rotation);
            if (!entity)
                throw new InvalidOperationException("There is no prefab " + prefab);
            try
            {
                if (!(entity is T wanted))
                    throw new InvalidOperationException($"{prefab} is {entity.GetType().Name}, expected {typeof(T).Name}");
                entity.enableSaving = false;
                prepare?.Invoke(wanted);
                entity.Spawn();
                if (entity.IsDestroyed)
                    throw new InvalidOperationException($"The game removed {prefab} at once");
                return wanted;
            }
            catch
            {
                if (entity && !entity.IsDestroyed)
                    entity.Kill();
                throw;
            }
        }

        /// <summary>Модулі, сидіння, баки — усе, що гра причепила до машини.</summary>
        private static IEnumerable<BaseEntity> WithChildren(BaseEntity entity)
        {
            yield return entity;
            if (entity.children != null)
                foreach (BaseEntity child in entity.children)
                    if (child && !(child is BasePlayer))
                        foreach (BaseEntity inner in WithChildren(child))
                            yield return inner;
        }

        private static void ForgetInSaves(BaseEntity entity)
        {
            foreach (BaseEntity part in WithChildren(entity))
                part.EnableSaving(false);
        }

        private static void Freeze(BaseEntity entity)
        {
            Rigidbody body = entity.GetComponent<Rigidbody>();
            if (body)
            {
                body.collisionDetectionMode = CollisionDetectionMode.Discrete;
                body.interpolation = RigidbodyInterpolation.None;
                body.isKinematic = true;
            }
            if (entity is BaseModularVehicle car)
                car.DisablePhysics();
        }

        private void SpawnVehicle(VehicleSettings settings, float distance)
        {
            Vector3 place = _route.At(distance);
            Quaternion rotation = Quaternion.LookRotation(_route.At(distance + 1f) - _route.At(distance - 1f));
            BaseEntity entity = Create<BaseEntity>(settings.Prefab, place, rotation, e =>
            {
                // Своїх учених Bradley не висаджує, охорону ставить мод
                if (e is BradleyAPC tank)
                    tank.ScientistSpawns = new List<BradleyAPC.ScientistSpawnGroup>();
            });
            Vehicle vehicle = new Vehicle { Settings = settings, Part = Own(entity), Distance = distance, Crew = Math.Max(0, settings.Guards) };
            _vehicles.Add(vehicle);
            Freeze(entity);

            if (entity is BradleyAPC apc)
            {
                apc.DoAI = false;
                apc.maxCratesToSpawn = Mathf.Clamp(_settings.BradleyCrates, 0, 12);
                apc.InitializeHealth(settings.Health, settings.Health);
                // Ця перевірка ламає барикади й недобудови гравців на шляху
                apc.CancelInvoke(apc.BuildingCheck);
            }
            else if (entity is BaseModularVehicle car)
            {
                car.immuneToDecay = true;
                foreach (string name in settings.Modules)
                {
                    Item item = ItemManager.CreateByName(name);
                    if (item == null || !car.TryAddModule(item))
                    {
                        PrintWarning($"Module {name} does not fit {settings.Prefab}");
                        item?.Remove();
                    }
                }
            }
            ForgetInSaves(entity);

            vehicle.Half = Mathf.Clamp(entity.bounds.extents.z * 0.6f, 1f, 3f);
            vehicle.Height = WheelHeight(entity) + settings.Raise;
            Probe(vehicle);
            (vehicle.Front, vehicle.Back, vehicle.Up) = (vehicle.FrontGoal, vehicle.BackGoal, vehicle.UpGoal);
            Move(vehicle);
        }

        /// <summary>Наскільки початок координат машини вище за низ коліс.</summary>
        private static float WheelHeight(BaseEntity entity)
        {
            float low = float.MaxValue;
            foreach (WheelCollider wheel in entity.GetComponentsInChildren<WheelCollider>())
            {
                float center = entity.transform.InverseTransformPoint(wheel.transform.TransformPoint(wheel.center)).y;
                low = Mathf.Min(low, center - wheel.radius - wheel.suspensionDistance * 0.5f);
            }
            return low == float.MaxValue ? 0f : Mathf.Clamp(-low, -1f, 3f);
        }

        private static float Ground(Vector3 point, out Vector3 normal)
        {
            normal = Vector3.up;
            if (!Physics.Raycast(point + Vector3.up * 2.5f, Vector3.down, out RaycastHit hit, 5f, GroundMask, QueryTriggerInteraction.Ignore))
                return 0f;
            float height = hit.point.y - point.y;
            if (height > 1.2f) // уламок на дорозі, а не сама дорога
                return 0f;
            if (hit.normal.y > 0.7f)
                normal = hit.normal;
            return height;
        }

        private void Probe(Vehicle vehicle)
        {
            vehicle.FrontGoal = Ground(_route.At(vehicle.Distance + vehicle.Half), out Vector3 front);
            vehicle.BackGoal = Ground(_route.At(vehicle.Distance - vehicle.Half), out Vector3 back);
            vehicle.UpGoal = (front + back).normalized;
        }

        private void Move(Vehicle vehicle)
        {
            Vector3 front = _route.At(vehicle.Distance + vehicle.Half) + Vector3.up * vehicle.Front;
            Vector3 back = _route.At(vehicle.Distance - vehicle.Half) + Vector3.up * vehicle.Back;
            Quaternion rotation = Quaternion.LookRotation(front - back, vehicle.Up);
            vehicle.Part.Entity.transform.SetPositionAndRotation((front + back) / 2f + rotation * Vector3.up * vehicle.Height, rotation);
        }

        /// <summary>Позиції гравцям розсилає сама гра, коли бачить, що обʼєкт зрушив.</summary>
        private void Drive(float seconds)
        {
            if (_state != State.Driving || _vehicles.Count == 0)
                return;
            // За один крок землю під собою перевіряє лише одна машина
            _probe = (_probe + 1) % _vehicles.Count;
            for (int i = 0; i < _vehicles.Count; i++)
            {
                Vehicle vehicle = _vehicles[i];
                vehicle.Distance = Mathf.Repeat(vehicle.Distance + _settings.Speed * seconds, _route.Length);
                if (!vehicle.Alive)
                    continue;
                if (i == _probe)
                    Probe(vehicle);
                float step = _settings.Speed * 0.6f * seconds;
                vehicle.Front = Mathf.MoveTowards(vehicle.Front, vehicle.FrontGoal, step);
                vehicle.Back = Mathf.MoveTowards(vehicle.Back, vehicle.BackGoal, step);
                vehicle.Up = Vector3.Slerp(vehicle.Up, vehicle.UpGoal, 4f * seconds);
                Move(vehicle);
            }
        }
        #endregion

        #region Crate
        private void SpawnCrate()
        {
            _carrier = _vehicles.FirstOrDefault(v => v.Settings.Crate) ?? _vehicles[_vehicles.Count / 2];
            BaseEntity body = _carrier.Part.Entity;
            HackableLockedCrate crate = Create<HackableLockedCrate>(Crate, body.transform.position, body.transform.rotation, c =>
            {
                c.shouldDecay = false;
                c.shouldParent = true;
                if (_settings.OwnLoot)
                    c.minSecondsBetweenRefresh = c.maxSecondsBetweenRefresh = 0f;
                c.SetParent(body);
                c.transform.localPosition = Vector3.up * 1.5f;
                c.transform.localRotation = Quaternion.identity;
            });
            _crate = Own(crate);
            Freeze(crate);
            // Свою позначку гра ставить на місці, де ящик зʼявився. Наша їде за ним
            if (crate.mapMarkerInstance && !crate.mapMarkerInstance.IsDestroyed)
                crate.mapMarkerInstance.Kill();
            crate.mapMarkerInstance = null;

            if (_settings.OwnLoot)
            {
                bool closed = crate.inventory.HasFlag(ItemContainer.Flag.NoItemInput);
                crate.inventory.SetFlag(ItemContainer.Flag.NoItemInput, false);
                crate.inventory.Clear();
                ItemManager.DoRemoves();
                LootEntry.Fill(crate.inventory, _settings.Loot);
                crate.inventory.SetFlag(ItemContainer.Flag.NoItemInput, closed);
            }
            PutCrate();
        }

        /// <summary>Ставить ящик на кузов: на останню платформу, а як її немає, то на середину машини.</summary>
        private void PutCrate()
        {
            if (!_crate.Exists || !_carrier.Part.Exists)
                return;
            Transform car = _carrier.Part.Entity.transform, crate = _crate.Entity.transform;
            BaseEntity bed = _carrier.Part.Entity.children.LastOrDefault(c => c is BaseVehicleModule && c.ShortPrefabName.Contains("flatbed")) ?? _carrier.Part.Entity;
            Vector3 middle = bed.transform.TransformPoint(bed.bounds.center);
            Physics.SyncTransforms();
            Ray ray = new Ray(middle + car.up * 6f, -car.up);
            float best = float.MaxValue;
            foreach (Collider part in bed.GetComponentsInChildren<Collider>())
                if (part.enabled && !part.isTrigger && !(part is WheelCollider) && !part.transform.IsChildOf(crate) && part.Raycast(ray, out RaycastHit hit, 12f))
                    best = Mathf.Min(best, hit.distance);
            crate.SetPositionAndRotation(best == float.MaxValue ? bed.transform.TransformPoint(bed.bounds.center + Vector3.up * bed.bounds.extents.y) : ray.GetPoint(best), car.rotation);
            _crate.Entity.SendNetworkUpdate();
        }

        private bool MayHack(BaseEntity crate, BasePlayer player)
        {
            if (_state == State.None || _state == State.Won || !IsConvoyEntity(crate))
                return true;
            if (player)
                SendReply(player, Text("CrateLocked", player));
            return false;
        }

        [HarmonyPatch(typeof(HackableLockedCrate), nameof(HackableLockedCrate.RPC_Hack))]
        private static class HackPatch
        {
            private static bool Prefix(HackableLockedCrate __instance, BaseEntity.RPCMessage __0, out bool __state)
            {
                __state = __instance.IsBeingHacked() || __instance.IsFullyHacked();
                return __state || _instance == null || _instance.MayHack(__instance, __0.player);
            }

            private static void Postfix(HackableLockedCrate __instance, bool __state)
            {
                if (__state || _instance == null || !__instance.IsBeingHacked() || !_instance.IsConvoyEntity(__instance))
                    return;
                // Потрібний час у гри спільний для всіх ящиків, тому нашому зараховуємо різницю
                float need = HackableLockedCrate.requiredHackSeconds;
                __instance.hackSeconds = Mathf.Clamp(need - _instance._settings.HackSeconds, 0f, need);
                __instance.ClientRPC(RpcTarget.NetworkGroup("UpdateHackProgress"), (int)__instance.hackSeconds, (int)need);
            }
        }
        #endregion

        #region Event
        private void Init()
        {
            _instance = this;
            permission.RegisterPermission(PermissionAdmin, this);
        }

        private void OnServerInitialized() => Schedule();

        private void Unload()
        {
            _next?.Destroy();
            Clear();
            Npcs.ForgetAll();
            _instance = null;
        }

        private void Schedule()
        {
            _next?.Destroy();
            _next = null;
            if (_settings.Auto)
                _next = timer.Once(UnityEngine.Random.Range(_settings.MinMinutes, Mathf.Max(_settings.MinMinutes, _settings.MaxMinutes)) * 60f, StartByItself);
        }

        private void StartByItself()
        {
            if (_state != State.None)
                return;
            if (BasePlayer.activePlayerList.Count < _settings.Players)
            {
                _next = timer.Once(60f, StartByItself);
                return;
            }
            string problem = Begin();
            if (problem == null)
                return;
            PrintWarning(Text(problem, null));
            Schedule();
        }

        /// <summary>Повертає ключ повідомлення про перешкоду або null, якщо конвой виїхав.</summary>
        private string Begin()
        {
            if (_state != State.None)
                return "Already";
            if (_settings.Vehicles.Count == 0)
                return "NoCrate";
            _route = FindRoute();
            if (_route == null)
                return "NoRoad";
            try
            {
                float start = FreeStart();
                for (int i = 0; i < _settings.Vehicles.Count; i++)
                    SpawnVehicle(_settings.Vehicles[i], Mathf.Repeat(start - i * _settings.Spacing, _route.Length));
                SpawnCrate();
                SpawnMarkers();
                _driver = new GameObject("RoadConvoy").AddComponent<Driver>();
                _driver.Convoy = this;
            }
            catch (Exception e)
            {
                PrintError("The convoy did not start: " + e);
                Clear();
                return "Failed";
            }
            _next?.Destroy();
            _next = null;
            _settled = false;
            _state = State.Driving;
            _endAt = Time.time + _settings.Minutes * 60f;
            _tick = timer.Every(1f, Tick);
            Announce("Started", Grid);
            Interface.CallHook("OnConvoyStart", Place);
            return null;
        }

        /// <summary>Місце на дорозі, де машини не зʼявляться на очах у гравців.</summary>
        private float FreeStart()
        {
            float start = 0f;
            for (int attempt = 0; attempt < 30; attempt++)
            {
                start = UnityEngine.Random.Range(0f, _route.Length);
                if (!_settings.Vehicles.Select((v, i) => _route.At(start - i * _settings.Spacing)).Any(place => IsAnyoneNear(place, 80f)))
                    break;
            }
            return start;
        }

        private static bool IsAnyoneNear(Vector3 place, float distance)
        {
            foreach (BasePlayer player in BasePlayer.activePlayerList)
                if (player && !player.IsDead() && (player.transform.position - place).sqrMagnitude < distance * distance)
                    return true;
            return false;
        }

        private void Tick()
        {
            if (_state == State.None)
                return;
            if (!_settled)
            {
                // Модулі стають на місце не одразу, тож ящик і збереження перевіряємо ще раз
                _settled = true;
                foreach (Vehicle vehicle in _vehicles.Where(v => v.Part.Exists))
                    ForgetInSaves(vehicle.Part.Entity);
                PutCrate();
            }
            foreach (Vehicle vehicle in _vehicles)
                vehicle.Crew -= vehicle.Out.RemoveAll(npc => !IsAlive(npc));

            float now = Time.time;
            if (_state == State.Stopped && now - _stoppedAt > 1f)
            {
                if (GuardsLeft == 0 && _vehicles.All(v => !v.Tank))
                    Win();
                else if (now - _lastFight > _settings.CalmSeconds)
                    DriveOn();
            }
            if (!_crate.Exists)
            {
                if (_state != State.Won)
                {
                    End();
                    return;
                }
                _endAt = Mathf.Min(_endAt, now + 30f);
            }
            if (now >= _endAt && MayVanish(now))
            {
                End();
                return;
            }
            if (now >= _markersAt)
                MoveMarkers();
        }

        private bool MayVanish(float now)
        {
            if (_state == State.Stopped && now - _lastFight < 30f || _crate.Exists && ((HackableLockedCrate)_crate.Entity).IsBeingHacked())
                return false;
            return now >= _endAt + _settings.VanishLimit * 60f || !_vehicles.Any(v => v.Part.Exists && IsAnyoneNear(v.Part.Entity.transform.position, _settings.VanishDistance));
        }

        private void Halt(BasePlayer attacker)
        {
            if (_state != State.Driving)
                return;
            _state = State.Stopped;
            _stoppedAt = _lastFight = _lastOrder = Time.time;
            foreach (Vehicle vehicle in _vehicles)
            {
                BradleyAPC tank = vehicle.Tank;
                if (tank)
                {
                    tank.DoAI = true;
                    if (attacker)
                        tank.AddOrUpdateTarget(attacker, attacker.transform.position, 1f);
                }
                if (vehicle.Part.Exists)
                    SendGuards(vehicle, attacker);
            }
            Announce("Stopped", Grid);
            Interface.CallHook("OnConvoyStop", Place, attacker);
        }

        private void SendGuards(Vehicle vehicle, BasePlayer target)
        {
            Vector3 center = vehicle.Part.Entity.transform.position;
            float turn = UnityEngine.Random.Range(0f, 360f);
            for (int i = 0; i < vehicle.Crew; i++)
            {
                Vector3? place = null;
                for (int attempt = 0; attempt < 8 && place == null; attempt++)
                {
                    Vector3 side = Quaternion.Euler(0f, turn + i * 360f / vehicle.Crew + attempt * 25f, 0f) * Vector3.forward;
                    place = Npcs.Ground(center + side * (5f + attempt), 3f);
                    if (place != null && Mathf.Abs(place.Value.y - center.y) > 5f)
                        place = null;
                }
                // Кому не знайшлося місця, той лишається в машині і перемозі не заважає
                NPCPlayer guard = place == null ? null : Npcs.Spawn(Npcs.Scientist, _settings.Guard, place.Value);
                if (!guard)
                    continue;
                vehicle.Out.Add(guard);
                if (target)
                    Npcs.Attack(guard, target);
            }
            if (vehicle.Out.Count < vehicle.Crew)
                PrintWarning($"Only {vehicle.Out.Count} of {vehicle.Crew} guards found walkable ground near {center}");
        }

        private void DriveOn()
        {
            foreach (Vehicle vehicle in _vehicles)
            {
                RemoveGuards(vehicle);
                BradleyAPC tank = vehicle.Tank;
                if (!tank)
                    continue;
                tank.DoAI = false;
                tank.mainGunTarget = null;
                tank.targetList.Clear();
            }
            _state = State.Driving;
            Announce("MovesOn");
        }

        private static void RemoveGuards(Vehicle vehicle)
        {
            Npcs.Clear(vehicle.Out.Where(IsAlive));
            vehicle.Out.Clear();
        }

        private void Win()
        {
            _state = State.Won;
            _endAt = Time.time + _settings.CrateMinutes * 60f;
            Announce("Victory", Grid);
            float total = _damage.Values.Sum();
            if (_settings.Reward <= 0 || total <= 0f || Economics == null)
                return;
            foreach (KeyValuePair<ulong, float> pair in _damage)
            {
                double share = Math.Round(_settings.Reward * pair.Value / total);
                if (share < 1 || !Economics.Call<bool>("Deposit", pair.Key.ToString(), share))
                    continue;
                BasePlayer player = BasePlayer.FindByID(pair.Key);
                if (player)
                    SendReply(player, Text("Reward", player, share));
            }
        }

        private void End()
        {
            if (_state == State.None)
                return;
            bool won = _state == State.Won;
            Vector3 place = Place;
            Clear();
            Schedule();
            Announce("Ended");
            Interface.CallHook("OnConvoyEnd", place, won);
        }

        /// <summary>Прибирає все, навіть якщо конвой зʼявився лише наполовину.</summary>
        private void Clear()
        {
            _state = State.None;
            _tick?.Destroy();
            _tick = null;
            if (_driver)
            {
                _driver.Convoy = null;
                UnityEngine.Object.Destroy(_driver.gameObject);
            }
            _driver = null;
            foreach (Vehicle vehicle in _vehicles)
                RemoveGuards(vehicle);
            // Причеплене зазвичай зникає разом з машиною, але перевіряємо і його
            foreach (Part part in _parts.Where(p => p.Exists).Reverse().SelectMany(p => WithChildren(p.Entity)).Where(e => e.net != null).Select(e => new Part(e)).ToList())
            {
                if (!part.Exists)
                    continue;
                try
                {
                    part.Entity.Kill();
                }
                catch (Exception e)
                {
                    PrintError($"{part.Entity} was not removed: {e}");
                }
            }
            _parts.Clear();
            _ids.Clear();
            _vehicles.Clear();
            _damage.Clear();
            _crate = null;
            _carrier = null;
            _circle = null;
            _label = null;
            _route = null;
        }
        #endregion

        #region Markers
        private void SpawnMarkers()
        {
            if (_settings.ShowCircle)
            {
                _circle = Create<MapMarkerGenericRadius>(Circle, Place, Quaternion.identity, m =>
                {
                    m.radius = _settings.CircleRadius;
                    m.alpha = 0.6f;
                    m.color1 = ColorUtility.TryParseHtmlString(_settings.CircleColor, out Color color) ? color : Color.red;
                    m.color2 = Color.black;
                });
                Own(_circle);
            }
            if (_settings.ShowName)
            {
                _label = Create<VendingMachineMapMarker>(Label, Place, Quaternion.identity, m => m.markerShopName = Text("Marker", null));
                Own(_label);
            }
            MoveMarkers();
        }

        private void MoveMarkers()
        {
            _markersAt = Time.time + MarkerPeriod;
            Vector3 place = Place;
            if (_circle && !_circle.IsDestroyed)
            {
                _circle.transform.position = place;
                _circle.SendNetworkUpdate();
                _circle.SendUpdate();
            }
            if (_label && !_label.IsDestroyed)
            {
                _label.transform.position = place;
                _label.SendNetworkUpdate();
            }
        }
        #endregion

        #region Damage
        /// <summary>Хто напав: сам гравець або власник турелі чи пастки.</summary>
        private static BasePlayer Attacker(HitInfo info)
        {
            BasePlayer player = info.InitiatorPlayer;
            if (!player && info.Initiator && !(info.Initiator is BasePlayer) && info.Initiator.OwnerID.IsSteamId())
                player = BasePlayer.FindByID(info.Initiator.OwnerID);
            return player && !player.IsNpc && player.userID.IsSteamId() ? player : null;
        }

        private object OnEntityTakeDamage(BaseCombatEntity entity, HitInfo info)
        {
            if (_state == State.None || !entity || info == null)
                return null;
            bool byConvoy = info.Initiator && IsConvoyEntity(info.Initiator);
            if (IsConvoyEntity(entity))
            {
                if (byConvoy)
                    return true;
                BasePlayer attacker = Attacker(info);
                if (attacker)
                    Attacked(attacker);
                bool mortal = entity is BradleyAPC || entity is NPCPlayer;
                return mortal && !info.damageTypes.Has(DamageType.Collision) ? null : (object)true;
            }
            if (!byConvoy)
                return null;

            if (entity is BasePlayer player && !player.IsNpc)
            {
                if (player.IsSleeping())
                    return true;
                if (_state == State.Stopped)
                    _lastFight = Time.time;
            }
            // На ходу машини нікого не давлять і нічого не ламають
            return _state == State.Driving || info.damageTypes.Has(DamageType.Collision) ? (object)true : null;
        }

        private void Attacked(BasePlayer attacker)
        {
            float now = Time.time;
            _lastFight = now;
            if (_state == State.Driving)
                NextTick(() => Halt(attacker)); // не створюємо охорону посеред обробки вибуху
            else if (_state == State.Stopped && now - _lastOrder > 2f)
            {
                _lastOrder = now;
                foreach (NPCPlayer guard in _vehicles.SelectMany(v => v.Out).Where(IsAlive))
                    Npcs.Attack(guard, attacker);
            }
        }

        /// <summary>Скільки здоровʼя справді зняв гравець: за це ділимо винагороду.</summary>
        [HarmonyPatch(typeof(BaseCombatEntity), nameof(BaseCombatEntity.Hurt), typeof(HitInfo))]
        private static class DamagePatch
        {
            // Після смертельного удару танк уже знищено, тому належність до конвою перевіряємо заздалегідь
            private static void Prefix(BaseCombatEntity __instance, out float __state) =>
                __state = _instance != null && _instance._state != State.None && (__instance is BradleyAPC || __instance is NPCPlayer) && _instance.IsConvoyEntity(__instance) ? __instance.health : 0f;

            private static void Postfix(BaseCombatEntity __instance, HitInfo __0, float __state)
            {
                if (__state <= 0f || _instance == null || __0 == null)
                    return;
                // Знищений обʼєкт гра готує до повторного використання і повертає йому здоровʼя
                float taken = __state - (__instance.IsDestroyed || __instance.IsDead() ? 0f : Mathf.Max(0f, __instance.health));
                if (taken <= 0f)
                    return;
                BasePlayer attacker = Attacker(__0);
                if (!attacker)
                    return;
                _instance._damage.TryGetValue(attacker.userID, out float before);
                _instance._damage[attacker.userID] = before + taken;
            }
        }

        private object CanLootEntity(BasePlayer player, StorageContainer container)
        {
            if (_state == State.None || !IsConvoyEntity(container))
                return null;
            if (container is HackableLockedCrate)
                return MayHack(container, player) ? null : (object)false;
            SendReply(player, Text("VehicleLocked", player));
            return false;
        }

        [HarmonyPatch(typeof(BaseMountable), nameof(BaseMountable.MountPlayer))]
        private static class MountPatch
        {
            private static bool Prefix(BaseMountable __instance, BasePlayer __0)
            {
                if (_instance == null || _instance._state == State.None || !_instance.IsConvoyEntity(__instance))
                    return true;
                if (__0)
                    _instance.SendReply(__0, _instance.Text("VehicleLocked", __0));
                return false;
            }
        }

        // Верхня турель стріляє навіть з вимкненим DoAI, якщо бачить двох гравців
        [HarmonyPatch(typeof(BradleyAPC), nameof(BradleyAPC.DoWeapons))]
        private static class WeaponsPatch
        {
            private static bool Prefix(BradleyAPC __instance) => __instance.DoAI || _instance == null || !_instance.IsConvoyEntity(__instance);
        }

        // Напрямні біля монументів забирають Bradley на свій маршрут
        [HarmonyPatch(typeof(BradleyAPC), nameof(BradleyAPC.OnSplinePathTrigger))]
        private static class SplinePatch
        {
            private static bool Prefix(BradleyAPC __instance) => _instance == null || !_instance.IsConvoyEntity(__instance);
        }
        #endregion

        #region API
        private bool IsConvoyActive() => _state != State.None;

        private bool IsConvoyEntity(BaseEntity entity)
        {
            if (_state == State.None || !entity)
                return false;
            // Гравець на машині теж її дитина, але частиною конвою від того не стає
            if (entity is BasePlayer)
                return Npcs.IsMine(entity);
            for (BaseEntity part = entity; part; part = part.GetParentEntity())
                if (part.net != null && _ids.Contains(part.net.ID.Value))
                    return true;
            return false;
        }
        #endregion

        #region Commands
        private string Text(string key, BasePlayer player, params object[] args) => string.Format(lang.GetMessage(key, this, player?.UserIDString), args);

        private void Announce(string key, params object[] args)
        {
            foreach (BasePlayer player in BasePlayer.activePlayerList)
                SendReply(player, Text(key, player, args));
        }

        private string Describe(BasePlayer player)
        {
            switch (_state)
            {
                case State.Driving:
                    return Text("WhereDriving", player, Grid);
                case State.Stopped:
                    return Text("WhereStopped", player, Grid, GuardsLeft);
                case State.Won:
                    return Text("WhereWon", player, Grid);
                default:
                    return Text("None", player);
            }
        }

        [ChatCommand("convoy")]
        private void Where(BasePlayer player, string command, string[] args) => SendReply(player, Describe(player));

        private bool Allowed(ConsoleSystem.Arg arg)
        {
            BasePlayer player = arg.Player();
            if (!player || player.IsAdmin || permission.UserHasPermission(player.UserIDString, PermissionAdmin))
                return true;
            arg.ReplyWith(Text("NoPermission", player));
            return false;
        }

        [ConsoleCommand("convoy.start")]
        private void StartCommand(ConsoleSystem.Arg arg)
        {
            if (!Allowed(arg))
                return;
            string problem = Begin();
            arg.ReplyWith(problem == null ? Text("StartedReply", arg.Player(), Grid) : Text(problem, arg.Player()));
        }

        [ConsoleCommand("convoy.stop")]
        private void StopCommand(ConsoleSystem.Arg arg)
        {
            if (!Allowed(arg))
                return;
            bool active = _state != State.None;
            End();
            arg.ReplyWith(Text(active ? "StoppedReply" : "None", arg.Player()));
        }

        [ConsoleCommand("convoy.status")]
        private void StatusCommand(ConsoleSystem.Arg arg)
        {
            if (Allowed(arg))
                arg.ReplyWith(Describe(arg.Player()));
        }
        #endregion
    }
}
