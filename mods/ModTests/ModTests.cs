using HarmonyLib;
using Oxide.Core.Plugins;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace Oxide.Plugins
{
    /// <summary>
    /// Перевірка модів на справжньому сервері з несправжніми гравцями. Не для робочого сервера:
    /// нічого не робить без змінної RSMPRO_TESTS (all або назви модів через кому), а після перевірки вимикає сервер.
    /// </summary>
    [Info("Mod Tests", "Rust Server Manager PRO", "1.0.0")]
    public sealed partial class ModTests : RustPlugin
    {
        /// <summary>Усе, що сервер надіслав гравцям: чат, команди, меню.</summary>
        private static readonly List<KeyValuePair<ulong, string>> Sent = new List<KeyValuePair<ulong, string>>();
        private static readonly List<string> Errors = new List<string>();
        private int _passed, _failed;
        private string _section;
        private static string Section => (RustServerManager.Mods.Host.Plugin as ModTests)?._section;
        private BasePlayer _admin, _anna, _bohdan;

        private void OnServerInitialized()
        {
            string wanted = Environment.GetEnvironmentVariable("RSMPRO_TESTS");
            if (string.IsNullOrEmpty(wanted))
                return;
            Application.logMessageReceived += OnLog;
            ServerMgr.Instance.StartCoroutine(RunAll(wanted == "all" ? null : wanted.Split(',')));
        }

        private void Unload() => Application.logMessageReceived -= OnLog;

        private static void OnLog(string text, string stack, LogType type)
        {
            if (type == LogType.Exception || type == LogType.Error)
                Errors.Add(text + "\n" + stack);
            if (type == LogType.Exception && Section == null)
                Debug.Log("[TEST] FAIL before the tests: " + stack.Replace("\n", " | "));
            if (type == LogType.Exception && Section == null)
                Run("quit");
        }

        private IEnumerator RunAll(string[] wanted)
        {
            // Якщо перевірка зависне, сервер усе одно вимкнеться
            timer.Once(float.TryParse(Environment.GetEnvironmentVariable("RSMPRO_LIMIT"), out float limit) ? limit : 240f, () =>
            {
                Debug.Log("[TEST] FAIL timeout in " + _section);
                Run("quit");
            });
            yield return new WaitForSeconds(3f);
            // Гравці, що лишилися в збереженому світі від минулої перевірки
            foreach (BasePlayer old in BasePlayer.sleepingPlayerList.Where(p => p.userID >= 76561199900000001 && p.userID <= 76561199900000003).ToArray())
                old.Kill();
            yield return new WaitForSeconds(1f);
            Vector3 center = FlatGround();
            _admin = Join(76561199900000001, "Admin", center);
            _anna = Join(76561199900000002, "Anna", center + new Vector3(4, 0, 0));
            _bohdan = Join(76561199900000003, "Bohdan", center + new Vector3(0, 0, 4));
            ServerUsers.Set(_admin.userID, ServerUsers.UserGroup.Owner, "Admin", "", -1);
            _admin.net.connection.authLevel = 2;
            _admin.SetPlayerFlag(BasePlayer.PlayerFlags.IsAdmin, true);
            yield return new WaitForSeconds(1f);

            foreach (MethodInfo test in GetType().GetMethods(BindingFlags.Instance | BindingFlags.NonPublic).Where(m => m.Name.StartsWith("Test_")).OrderBy(m => m.Name))
            {
                _section = test.Name.Substring(5);
                if (wanted != null && !wanted.Contains(_section))
                    continue;
                bool ofMod = _section != "Shared" && _section != "Prefabs";
                if (ofMod && plugins.Find(_section) == null)
                {
                    Check("loaded", false);
                    continue;
                }
                Errors.Clear();
                Sent.Clear();
                IEnumerator steps = (IEnumerator)test.Invoke(this, null);
                while (true)
                {
                    object current;
                    try
                    {
                        if (!steps.MoveNext())
                            break;
                        current = steps.Current;
                    }
                    catch (Exception e)
                    {
                        Check("no exception: " + e, false);
                        break;
                    }
                    yield return current;
                }
                if (ofMod)
                    yield return CheckUnload();
                foreach (BasePlayer player in new[] { _admin, _anna, _bohdan })
                    if (player && !player.playerCollider.enabled)
                        Debug.Log($"[TEST] after {_section} {player.displayName} has no collider: sleeping {player.IsSleeping()}, dead {player.IsDead()}, loading {player.IsReceivingSnapshot}, parent {player.GetParentEntity()}");
                foreach (string error in Errors.Where(e => e.Contains(_section)).Distinct().Take(5))
                    Check("no errors in log: " + error, false);
            }
            Debug.Log($"[TEST] DONE passed {_passed}, failed {_failed}");
            yield return new WaitForSeconds(1f);
            Run("quit");
        }

        /// <summary>NPC ходять лише там, де гра вже проклала стежки. Без збереженої карти це кілька хвилин.</summary>
        private static IEnumerator WaitForNavmesh()
        {
            float start = Time.realtimeSinceStartup;
            while (!Rust.Ai.Gen2.Nav.RustNavigation.Instance || !Rust.Ai.Gen2.Nav.RustNavigation.Instance.IsDefaultNavmeshBuilt())
                yield return new WaitForSeconds(1f);
            Debug.Log($"[TEST] navmesh is ready after {Time.realtimeSinceStartup - start:0} s");
        }

        /// <summary>Мод прибирає за собою і вмикається знову без перезапуску сервера.</summary>
        private IEnumerator CheckUnload()
        {
            string name = _section;
            string id = "rsmpro." + name;
            string[] own = ConsoleSystem.Index.Server.Dict.Values.Where(c => c.Description == plugins.Find(name)?.Title).Select(c => c.FullName).ToArray();
            Run("harmony.unload " + name);
            yield return new WaitForSeconds(1f);
            Check("unloaded", plugins.Find(name) == null);
            Check("patches removed", !Harmony.GetAllPatchedMethods().Any(m => Harmony.GetPatchInfo(m)?.Owners.Any(o => o == id) == true));
            string[] left = own.Where(c => !c.StartsWith("perms.") && ConsoleSystem.Index.Server.Dict.ContainsKey(c)).ToArray();
            Check($"{own.Length} commands removed {string.Join(" ", left)}", left.Length == 0);
            Run("harmony.load " + name);
            yield return new WaitForSeconds(2f);
            Check("loaded again", plugins.Find(name) != null);
        }

        #region Helpers
        private void Check(string what, bool ok, object got = null)
        {
            if (ok)
                _passed++;
            else
                _failed++;
            Debug.Log($"[TEST] {(ok ? "ok  " : "FAIL")} {_section}: {what}{(ok || got == null ? "" : $" (got {got})")}");
        }

        private void Equal(string what, object expected, object got) => Check(what, Equals(expected?.ToString(), got?.ToString()), $"{got ?? "null"}, expected {expected ?? "null"}");

        private static BasePlayer Join(ulong id, string name, Vector3 position)
        {
            Network.Connection connection = new Network.Connection
            {
                userid = id, ownerid = id, guid = id, username = name, connected = true, authStatusSteam = "ok", ipaddress = "127.0.0.1:1", os = "test"
            };
            BasePlayer player = (BasePlayer)GameManager.server.CreateEntity("assets/prefabs/player/player.prefab", position);
            player.lifestate = BaseCombatEntity.LifeState.Alive;
            player.ResetLifeStateOnSpawn = false;
            player.limitNetworking = true; // так само робить гра
            player.Spawn();
            player.limitNetworking = false;
            connection.player = player;
            player.PlayerInit(connection);
            player.SetPlayerFlag(BasePlayer.PlayerFlags.ReceivingSnapshot, false);
            player.EndSleeping();
            player.health = 100f;
            return player;
        }

        private static Vector3 FlatGround()
        {
            Vector3 best = Vector3.zero;
            float bestSlope = float.MaxValue;
            for (int i = 0; i < 20000; i++)
            {
                Vector3 point = new Vector3(UnityEngine.Random.Range(-400f, 400f), 0, UnityEngine.Random.Range(-400f, 400f));
                point.y = TerrainMeta.HeightMap.GetHeight(point);
                float slope = TerrainMeta.HeightMap.GetSlope(point);
                // У мирних містах і поруч з ними шкоди немає
                if (TerrainMeta.Path.Monuments.Any(m => m && Vector3.Distance(m.transform.position, point) < (m.IsSafeZone ? 250f : 100f)))
                    continue;
                if (point.y > 2f && slope < bestSlope && !Physics.CheckSphere(point + Vector3.up * 8f, 6f, Rust.Layers.Mask.World | Rust.Layers.Mask.Construction, QueryTriggerInteraction.Ignore))
                    (best, bestSlope) = (point, slope);
            }
            Debug.Log($"[TEST] ground {best}, slope {bestSlope}");
            return best;
        }

        private static string Run(string command) => ConsoleSystem.Run(ConsoleSystem.Option.Server.Quiet(), command) ?? "";
        private static void RunAs(BasePlayer player, string command) => ConsoleSystem.Run(ConsoleSystem.Option.Server.FromConnection(player.net.connection).Quiet(), command);

        /// <summary>Гравець пише в чат. Повертає все, що сервер йому відповів.</summary>
        private static string Say(BasePlayer player, string text)
        {
            int before = Sent.Count;
            player.NextChatTime = 0f;
            RunAs(player, "chat.say \"" + text.Replace("\"", "\\\"") + "\"");
            return string.Join("\n", Sent.Skip(before).Where(s => s.Key == player.userID).Select(s => s.Value));
        }

        private static T Spawn<T>(string prefab, Vector3 position, BasePlayer owner = null) where T : BaseEntity
        {
            T entity = (T)GameManager.server.CreateEntity(prefab, position);
            entity.OwnerID = owner ? owner.userID : 0;
            entity.Spawn();
            return entity;
        }

        private static int Count(BasePlayer player, string item) => player.inventory.GetAmount(ItemManager.FindItemDefinition(item).itemid);
        private static void Empty(BasePlayer player) => player.inventory.Strip();
        private static bool Contains(string text, string part) => text.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;
        private static string ModFile(string mod, string file) => Path.Combine(Path.GetFullPath(Path.Combine(Application.dataPath, "..")), "HarmonyConfig", mod, file);

        private static object Private(object target, string method, params object[] args) =>
            target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Invoke(target, args);

        [HarmonyPatch(typeof(ConsoleNetwork), nameof(ConsoleNetwork.SendClientCommand), typeof(List<Network.Connection>), typeof(string), typeof(object[]))]
        private static class CommandToManyPatch
        {
            private static void Prefix(List<Network.Connection> cn, string strCommand, object[] args)
            {
                foreach (Network.Connection connection in cn)
                    Sent.Add(new KeyValuePair<ulong, string>(connection.userid, strCommand + " " + string.Join(" ", args ?? new object[0])));
            }
        }

        [HarmonyPatch(typeof(ConsoleNetwork), nameof(ConsoleNetwork.SendClientCommand), typeof(Network.Connection), typeof(string), typeof(object[]))]
        private static class CommandPatch
        {
            private static void Prefix(Network.Connection cn, string strCommand, object[] args) =>
                Sent.Add(new KeyValuePair<ulong, string>(cn?.userid ?? 0, strCommand + " " + string.Join(" ", args ?? new object[0])));
        }
        #endregion
    }
}
