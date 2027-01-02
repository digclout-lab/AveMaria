using HarmonyLib;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace RustServerManager
{
    /// <summary>
    /// Кількість памʼяток на новій карті. Правила лежать у тому самому JSON, що й решта налаштувань генерації
    /// (world.configfile або world.configstring): "MonumentCounts": { "частина шляху": кількість }.
    /// </summary>
    internal static class MapRules
    {
        private const string Key = "MonumentCounts";
        private const int MaxCount = 100;

        private static WorldConfig _source;
        private static Dictionary<string, int> _counts = new Dictionary<string, int>();
        private static readonly Dictionary<string, int> _placed = new Dictionary<string, int>();

        /// <summary>Гра читає налаштування на початку створення світу, тому беремо їх під час першого звернення.</summary>
        private static Dictionary<string, int> Counts
        {
            get
            {
                if (_source == World.Config)
                    return _counts;
                _source = World.Config;
                _counts = new Dictionary<string, int>();
                _placed.Clear();
                try
                {
                    if (!string.IsNullOrEmpty(_source?.JsonString) && JObject.Parse(_source.JsonString)[Key] is JObject rules)
                        foreach (KeyValuePair<string, JToken> rule in rules)
                            if (rule.Key.Length > 0)
                                _counts[rule.Key.ToLowerInvariant()] = Mathf.Clamp((int)rule.Value, 0, MaxCount);
                }
                catch (Exception e)
                {
                    _counts.Clear();
                    Debug.LogError($"[MapRules] {Key} is ignored: {e.Message}");
                }
                return _counts;
            }
        }

        /// <summary>
        /// Список памʼяток, які гра спробує поставити: скільки разів шлях є у списку, стільки й буде спроб.
        /// Різновиди однієї памʼятки (правило підходить кільком файлам) чергуються, перший залежить від seed.
        /// </summary>
        [HarmonyPatch(typeof(Prefab), "FindPrefabNames")]
        private static class NamesPatch
        {
            private static void Postfix(bool useProbabilities, bool useWorldConfig, ref string[] __result)
            {
                if (!useProbabilities || !useWorldConfig || World.Networked || Counts.Count == 0)
                    return;
                List<string> names = __result.ToList();
                foreach (KeyValuePair<string, int> rule in Counts)
                {
                    string[] kinds = names.Where(n => n.Contains(rule.Key)).Distinct().ToArray();
                    if (kinds.Length == 0)
                        continue;
                    names.RemoveAll(n => n.Contains(rule.Key));
                    for (int i = 0; i < rule.Value; i++)
                        names.Add(kinds[(World.Seed + i) % kinds.Length]);
                }
                names.Sort();
                __result = names.ToArray();
            }
        }

        /// <summary>У частини груп є власна межа, менша за список: для груп із нашими правилами її знімаємо (0 = увесь список).</summary>
        [HarmonyPatch(typeof(PlaceMonuments), nameof(PlaceMonuments.Process))]
        private static class LimitPatch
        {
            private static void Prefix(PlaceMonuments __instance)
            {
                if (World.Networked || Counts.Count == 0)
                    return;
                // Якщо карту не вдалося викласти для завантаження, гравці отримають памʼятки списком від сервера.
                // Без цього клієнт розставив би їх сам і нічого не знав би про наші кількості.
                World.Transfer = true;
                string[] folders = (__instance.ResourceFolder ?? "").Split(',');
                if (Counts.Keys.Any(rule => folders.Any(f => rule.Contains(f + "/"))))
                    __instance.TargetCount = 0;
            }
        }

        [HarmonyPatch(typeof(World), nameof(World.AddPrefab))]
        private static class PlacedPatch
        {
            private static void Prefix(string category, Prefab prefab)
            {
                if (category != "Monument" || Counts.Count == 0)
                    return;
                foreach (string rule in Counts.Keys)
                    if (prefab.Name.Contains(rule))
                        _placed[rule] = (_placed.TryGetValue(rule, out int n) ? n : 0) + 1;
            }
        }

        [HarmonyPatch(typeof(WorldSerialization), nameof(WorldSerialization.Save), typeof(string))]
        private static class ReportPatch
        {
            private static void Prefix()
            {
                foreach (KeyValuePair<string, int> rule in Counts)
                    Debug.Log($"[MapRules] {rule.Key}: {(_placed.TryGetValue(rule.Key, out int n) ? n : 0)} of {rule.Value}");
            }
        }
    }
}
