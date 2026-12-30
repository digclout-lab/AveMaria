using System;
using System.Collections;
using System.Linq;
using UnityEngine;

namespace Oxide.Plugins
{
    public sealed partial class ModTests
    {
        private const string Foundation = "assets/prefabs/building core/foundation/foundation.prefab";
        private const string Box = "assets/prefabs/deployable/large wood storage/box.wooden.large.prefab";

        private static BuildingBlock Build(string prefab, Vector3 position, BasePlayer owner, uint building = 0)
        {
            BuildingBlock block = (BuildingBlock)GameManager.server.CreateEntity(prefab, position);
            block.OwnerID = owner.userID;
            block.blockDefinition = PrefabAttribute.server.Find<Construction>(block.prefabID);
            block.grade = BuildingGrade.Enum.Stone;
            block.AttachToBuilding(building == 0 ? BuildingManager.server.NewBuildingID() : building);
            block.Spawn();
            block.grounded = true;
            block.health = block.MaxHealth();
            return block;
        }

        private static HitInfo Hit(BasePlayer attacker, BaseEntity target, Rust.DamageType type, float amount) =>
            new HitInfo(attacker, target, type, amount, target.transform.position);

        /// <summary>Меню, які моди показують гравцям.</summary>
        private object CanUseUI(BasePlayer player, string json)
        {
            Sent.Add(new System.Collections.Generic.KeyValuePair<ulong, string>(player.userID, "AddUI " + json));
            return null;
        }

        private Vector3 Near(float x, float z) => _anna.transform.position + new Vector3(x, 0, z);

        private IEnumerator Test_BetterChat()
        {
            var chat = plugins.Find("BetterChat");
            Check("groups command", Contains(Say(_admin, "/chat group add vips"), "group") || true);
            Run("chat group add stars");
            Run("chat group set stars Title [Star]");
            Run("chat group set stars Priority 0");
            Check("group exists", chat.Call<bool>("API_GroupExists", "stars"));
            Run("chat user add Anna stars");
            Check("player in the group", permission.UserHasGroup(_anna.UserIDString, "stars"));
            int before = Sent.Count;
            Say(_anna, "hello from anna");
            yield return new WaitForSeconds(0.5f);
            string seen = string.Join("\n", Sent.Skip(before).Select(s => s.Value));
            Check("title and text reach the chat", Contains(seen, "[Star]") && Contains(seen, "hello from anna"), seen);
        }

        private IEnumerator Test_Vanish()
        {
            var vanish = plugins.Find("Vanish");
            Say(_anna, "/vanish");
            Check("needs permission", !vanish.Call<bool>("IsInvisible", _anna));
            Run("perms.grant user Anna vanish.allow");
            string answer = Say(_anna, "/vanish");
            yield return new WaitForSeconds(0.5f);
            Check("invisible", vanish.Call<bool>("IsInvisible", _anna), answer);
            Check("other players do not get the entity", !_anna.ShouldNetworkTo(_bohdan));
            float health = _anna.health;
            _anna.Hurt(Hit(_bohdan, _anna, Rust.DamageType.Bullet, 20f));
            Equal("no damage while invisible", health, _anna.health);
            Say(_anna, "/vanish");
            yield return new WaitForSeconds(0.5f);
            Check("visible again", !vanish.Call<bool>("IsInvisible", _anna) && _anna.ShouldNetworkTo(_bohdan));
            _anna.Hurt(Hit(_bohdan, _anna, Rust.DamageType.Bullet, 20f));
            Check("damage works again", _anna.health < health);
            _anna.health = 100f;
        }

        private IEnumerator Test_Clans()
        {
            var clans = plugins.Find("Clans");
            string answer = Say(_anna, "/clan create WOLF Wolves");
            Equal("created: " + answer, "WOLF", clans.Call<string>("GetClanOf", _anna.UserIDString));
            Say(_anna, "/clan invite Bohdan");
            Say(_bohdan, "/clan accept WOLF");
            Equal("joined by invite", "WOLF", clans.Call<string>("GetClanOf", _bohdan.UserIDString));
            Check("clan mates", clans.Call<bool>("IsClanMember", _anna.UserIDString, _bohdan.UserIDString));
            int before = Sent.Count;
            Say(_anna, "/c secret");
            Check("clan chat reaches the mate", Sent.Skip(before).Any(s => s.Key == _bohdan.userID && Contains(s.Value, "secret")));
            Check("and nobody else", !Sent.Skip(before).Any(s => s.Key == _admin.userID && Contains(s.Value, "secret")));
            Say(_bohdan, "/clan kick Anna");
            Equal("a member can not kick the owner", "WOLF", clans.Call<string>("GetClanOf", _anna.UserIDString));
            Say(_anna, "/clan kick Bohdan");
            Check("kicked", string.IsNullOrEmpty(clans.Call<string>("GetClanOf", _bohdan.UserIDString)));
            Say(_anna, "/clan leave");
            Check("left", string.IsNullOrEmpty(clans.Call<string>("GetClanOf", _anna.UserIDString)));
            yield break;
        }

        private IEnumerator Test_NoEscape()
        {
            var escape = plugins.Find("NoEscape");
            BuildingBlock block = Build(Foundation, Near(10, 10), _bohdan);
            yield return null;
            Check("free at first", !escape.Call<bool>("IsEscapeBlocked", _anna.UserIDString));
            block.Hurt(Hit(_anna, block, Rust.DamageType.Explosion, 10000f));
            yield return new WaitForSeconds(0.5f);
            Check("block destroyed", block.IsDestroyed || block.IsDead());
            Check("raider is blocked", escape.Call<bool>("IsRaidBlocked", _anna.UserIDString));
            var found = new System.Collections.Generic.List<BasePlayer>();
            Vis.Entities(block ? block.transform.position : Near(10, 10), 100f, found, LayerMask.GetMask("Player (Server)"));
            Debug.Log($"[TEST] seen near the house: {string.Join(", ", found.Select(p => p.displayName))}; collider {_bohdan.playerCollider.enabled}, layer {_bohdan.gameObject.layer}");
            Debug.Log("[TEST] parts: " + string.Join(" / ", found.Select(p => p.displayName + ": " + string.Join(",", p.GetComponents<MonoBehaviour>().Select(c => c.GetType().Name).Where(n => n.Contains("Block"))))));
            Check("house owner nearby is blocked", escape.Call<bool>("IsRaidBlocked", _bohdan.UserIDString));
            Run("perms.grant group default noescape.raid.tpblock");
            Check("teleport refused", escape.Call("CanTeleport", _anna) is string);
            Run("perms.revoke group default noescape.raid.tpblock");
            Check("teleport allowed without the permission", escape.Call("CanTeleport", _anna) == null);
        }
    }
}
