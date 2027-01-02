using HarmonyLib;
using Newtonsoft.Json;
using Oxide.Core.Plugins;
using Rust.Ai.Gen2;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace RustServerManager.Mods
{
    /// <summary>Предмет, який може впасти з NPC або лежати в ящику.</summary>
    public sealed class LootEntry
    {
        [JsonProperty("Item")] public string Item = "scrap";
        [JsonProperty("From")] public int Min = 5;
        [JsonProperty("To")] public int Max = 15;
        [JsonProperty("Chance, percent")] public float Chance = 100f;
        [JsonProperty("Skin")] public ulong Skin;

        internal static void Fill(ItemContainer container, IEnumerable<LootEntry> loot)
        {
            foreach (LootEntry entry in loot)
            {
                if (UnityEngine.Random.Range(0f, 100f) >= entry.Chance)
                    continue;
                int amount = UnityEngine.Random.Range(Math.Max(1, entry.Min), Math.Max(entry.Min, entry.Max) + 1);
                Item item = ItemManager.CreateByName(entry.Item, amount, entry.Skin);
                if (item == null)
                {
                    Debug.LogWarning($"[{Host.Plugin?.Name}] There is no item {entry.Item}");
                    continue;
                }
                if (container.itemList.Count >= container.capacity)
                    container.capacity = container.itemList.Count + 1;
                if (!item.MoveToContainer(container))
                    item.Remove();
            }
        }
    }

    /// <summary>Як виглядає і поводиться NPC.</summary>
    public sealed class NpcLook
    {
        [JsonProperty("Names (one is picked)", ObjectCreationHandling = ObjectCreationHandling.Replace)] public List<string> Names = new List<string> { "Guard" };
        [JsonProperty("Health")] public float Health = 150f;
        [JsonProperty("Damage multiplier")] public float Damage = 1f;
        [JsonProperty("Speed multiplier")] public float Speed = 1f;
        [JsonProperty("Sees players from, metres")] public float Sight = 30f;
        [JsonProperty("Walks around its place within, metres")] public float Roam = 15f;
        [JsonProperty("Clothes", ObjectCreationHandling = ObjectCreationHandling.Replace)] public List<string> Wear = new List<string>();
        [JsonProperty("Weapon (empty = the usual one)")] public string Weapon = string.Empty;
        [JsonProperty("Kit from the Kits mod instead of clothes and weapon")] public string Kit = string.Empty;
        [JsonProperty("Keep the usual loot of the game")] public bool UsualLoot = true;
        [JsonProperty("Extra loot", ObjectCreationHandling = ObjectCreationHandling.Replace)] public List<LootEntry> Loot = new List<LootEntry>();
    }

    /// <summary>NPC, яких створив цей мод.</summary>
    internal static class Npcs
    {
        internal const string Scientist = "assets/rust.ai/agents/npcplayer/humannpc/scientist/scientistnpc_roam.prefab",
            Zombie = "assets/prefabs/npc/scarecrow/scarecrow.prefab";

        private static readonly Dictionary<ulong, NpcLook> Mine = new Dictionary<ulong, NpcLook>();
        private static readonly Dictionary<ulong, string> Names = new Dictionary<ulong, string>();
        private static readonly Dictionary<ulong, BasePlayer> Targets = new Dictionary<ulong, BasePlayer>();

        internal static bool IsMine(BaseEntity entity) => entity is NPCPlayer && entity.net != null && Mine.ContainsKey(entity.net.ID.Value);

        /// <summary>Прохідна точка поруч. null, якщо NPC там не може ходити.</summary>
        internal static Vector3? Ground(Vector3 near, float radius)
        {
            near.y = Math.Max(near.y, TerrainMeta.HeightMap.GetHeight(near));
            if (!RustNavMeshHelpers.SamplePosition(near, out var hit, radius, 25))
                return null;
            Vector3 place = hit.position;
            return WaterLevel.GetOverallWaterDepth(place, true, true, null) > 0.5f ? (Vector3?)null : place;
        }

        internal static bool Ready => Rust.Ai.Gen2.Nav.RustNavigation.Instance && Rust.Ai.Gen2.Nav.RustNavigation.Instance.IsDefaultNavmeshBuilt();

        internal static NPCPlayer Spawn(string prefab, NpcLook look, Vector3 place)
        {
            NPCPlayer npc = GameManager.server.CreateEntity(prefab, place, Quaternion.Euler(0, UnityEngine.Random.Range(0f, 360f), 0)) as NPCPlayer;
            if (!npc)
                return null;
            npc.enableSaving = false; // після перезапуску мод створить нових
            npc.startHealth = look.Health;
            npc.Spawn();
            if (npc.IsDestroyed)
                return null;

            npc.InitializeHealth(look.Health, look.Health);
            Mine[npc.net.ID.Value] = look;
            if (look.Names.Count > 0)
                npc.displayName = Names[npc.net.ID.Value] = look.Names[UnityEngine.Random.Range(0, look.Names.Count)];
            Dress(npc, look);

            npc.SendNetworkUpdate();
            return npc;
        }

        /// <summary>Мозок готовий лише за кадр після появи NPC, тому налаштовуємо його тоді.</summary>
        [HarmonyPatch(typeof(BaseAIBrain), nameof(BaseAIBrain.InitializeAI))]
        private static class BrainPatch
        {
            private static void Postfix(BaseAIBrain __instance)
            {
                if (Mine.Count == 0 || !(__instance.GetBaseEntity() is NPCPlayer npc) || npc.net == null || !Mine.TryGetValue(npc.net.ID.Value, out NpcLook look))
                    return;
                Tune(npc, __instance, look);
                if (Targets.TryGetValue(npc.net.ID.Value, out BasePlayer target))
                {
                    Targets.Remove(npc.net.ID.Value);
                    if (target)
                        Attack(npc, target);
                }
            }
        }

        private static void Tune(NPCPlayer npc, BaseAIBrain brain, NpcLook look)
        {
            brain.SenseRange = look.Sight;
            brain.TargetLostRange = Math.Max(brain.TargetLostRange, look.Sight * 1.5f);
            brain.Senses?.Init(npc, brain, brain.MemoryDuration, look.Sight, brain.TargetLostRange, brain.VisionCone, brain.CheckVisionCone,
                brain.CheckLOS, brain.IgnoreNonVisionSneakers, brain.ListenRange, brain.HostileTargetsOnly, false, brain.IgnoreSafeZonePlayers,
                brain.SenseTypes, brain.RefreshKnownLOS);
            BaseNavigator navigator = brain.Navigator;
            if (navigator)
            {
                navigator.MaxRoamDistanceFromHome = look.Roam;
                navigator.BestRoamPointMaxDistance = look.Roam;
                navigator.Speed *= look.Speed;
                navigator.CanPathFindToChaseTargetIfNoMovePoint = true;
                navigator.CanUseRandomMovePointIfNonFound = true;
            }
        }

        /// <summary>Гра завжди показує власні імена вчених, тому підставляємо своє.</summary>
        [HarmonyPatch(typeof(ScientistNPC), nameof(ScientistNPC.displayName), MethodType.Getter)]
        private static class NamePatch
        {
            private static void Postfix(ScientistNPC __instance, ref string __result)
            {
                if (Names.Count > 0 && __instance.net != null && Names.TryGetValue(__instance.net.ID.Value, out string name))
                    __result = name;
            }
        }

        private static void Dress(NPCPlayer npc, NpcLook look)
        {
            if (!string.IsNullOrEmpty(look.Kit))
            {
                Plugin kits = Bus.Find("Kits");
                if (kits != null)
                {
                    npc.inventory.Strip();
                    kits.Call("GiveKit", npc, look.Kit);
                    npc.EquipTest();
                    return;
                }
                Debug.LogWarning($"[{Host.Plugin.Name}] The Kits mod is not loaded, kit {look.Kit} is not given");
            }
            if (look.Wear.Count > 0)
            {
                npc.inventory.containerWear.Clear();
                ItemManager.DoRemoves();
                foreach (string name in look.Wear)
                    Give(npc.inventory.containerWear, name);
            }
            if (!string.IsNullOrEmpty(look.Weapon))
            {
                npc.inventory.containerBelt.Clear();
                ItemManager.DoRemoves();
                Give(npc.inventory.containerBelt, look.Weapon);
                npc.EquipTest();
            }
        }

        private static void Give(ItemContainer container, string name)
        {
            Item item = ItemManager.CreateByName(name);
            if (item == null)
                Debug.LogWarning($"[{Host.Plugin.Name}] There is no item {name}");
            else if (!item.MoveToContainer(container))
                item.Remove();
            else if (item.GetHeldEntity() is BaseProjectile gun)
                gun.primaryMagazine.contents = gun.primaryMagazine.capacity;
        }

        /// <summary>Місце, біля якого NPC гуляє, коли нікого не бачить.</summary>
        internal static void SetHome(NPCPlayer npc, Vector3 place) => npc.GetComponent<BaseAIBrain>()?.Events?.Memory?.Position?.Set(place, 4);

        internal static void Attack(NPCPlayer npc, BasePlayer target)
        {
            BaseAIBrain brain = npc.GetComponent<BaseAIBrain>();
            if (!brain || brain.Senses?.Memory == null || brain.Events?.Memory == null)
            {
                if (brain && npc.net != null)
                    Targets[npc.net.ID.Value] = target;
                return;
            }
            brain.Senses.Memory.SetKnown(target, npc, brain.Senses);
            brain.Events.Memory.Entity.Set(target, 0);
        }

        internal static void Go(NPCPlayer npc, Vector3 place, bool run) =>
            npc.GetComponent<BaseAIBrain>()?.Navigator?.SetDestination(place, run ? BaseNavigator.NavigationSpeed.Fast : BaseNavigator.NavigationSpeed.Normal, 0f, 0f);

        internal static bool Alive(BaseCombatEntity npc) => npc && !npc.IsDestroyed && !npc.IsDead();

        internal static void Clear(IEnumerable<NPCPlayer> list)
        {
            foreach (NPCPlayer npc in list.ToArray())
                if (npc && !npc.IsDestroyed)
                    npc.Kill();
        }

        internal static void ForgetAll()
        {
            Mine.Clear();
            Names.Clear();
            Targets.Clear();
        }

        [HarmonyPatch(typeof(HumanNPC), nameof(HumanNPC.ApplyLoot))]
        private static class ScientistLootPatch
        {
            private static void Postfix(HumanNPC __instance, NPCPlayerCorpse __0) => Loot(__instance, __0);
        }

        [HarmonyPatch(typeof(ScarecrowNPC), nameof(ScarecrowNPC.ApplyLoot))]
        private static class ZombieLootPatch
        {
            private static void Postfix(ScarecrowNPC __instance, NPCPlayerCorpse __0) => Loot(__instance, __0);
        }

        private static void Loot(NPCPlayer npc, NPCPlayerCorpse corpse)
        {
            if (npc.net == null || !Mine.TryGetValue(npc.net.ID.Value, out NpcLook look) || corpse?.containers == null || corpse.containers.Length == 0)
                return;
            if (!look.UsualLoot)
            {
                corpse.containers[0].Clear();
                ItemManager.DoRemoves();
            }
            LootEntry.Fill(corpse.containers[0], look.Loot);
        }

        [HarmonyPatch(typeof(BaseCombatEntity), nameof(BaseCombatEntity.Hurt), typeof(HitInfo))]
        private static class DamagePatch
        {
            private static void Prefix(HitInfo __0) => Scale(__0);
        }

        private static void Scale(HitInfo info)
        {
            if (info?.Initiator is NPCPlayer npc && npc.net != null && Mine.TryGetValue(npc.net.ID.Value, out NpcLook look) && look.Damage != 1f)
                info.damageTypes.ScaleAll(look.Damage);
        }

        [HarmonyPatch(typeof(BaseNetworkable), nameof(BaseNetworkable.Kill))]
        private static class KillPatch
        {
            private static void Prefix(BaseNetworkable __instance)
            {
                if (Mine.Count > 0 && __instance is NPCPlayer && __instance.net != null)
                {
                    Mine.Remove(__instance.net.ID.Value);
                    Names.Remove(__instance.net.ID.Value);
                    Targets.Remove(__instance.net.ID.Value);
                }
            }
        }
    }
}
