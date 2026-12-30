using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Rust;
using UnityEngine;

namespace Oxide.Plugins
{
    public sealed partial class ModTests
    {
        private const string NpcGroup = "test guards";

        private List<HumanNPC> CustomNpcsOf(string group) => BaseNetworkable.serverEntities.OfType<HumanNPC>()
            .Where(n => !n.IsDestroyed && !n.IsDead() && plugins.Find("CustomNpcs")?.Call<string>("GetNpcGroup", n) == group).ToList();

        private IEnumerator Test_CustomNpcs()
        {
            var mod = plugins.Find("CustomNpcs");
            var economics = plugins.Find("Economics");
            Vector3 admin = _admin.transform.position, anna = _anna.transform.position, bohdan = _bohdan.transform.position;
            Check("needs permission", Contains(Say(_anna, "/customnpcs list"), "not allowed"));
            Run($"perms.grant user {_admin.UserIDString} customnpcs.admin");

            // Навігація карти будується після запуску сервера
            string answer = "";
            for (int i = 0; i < 90; i++)
            {
                answer = Say(_admin, "/customnpcs add " + NpcGroup);
                if (!Contains(answer, "not ready"))
                    break;
                yield return new WaitForSeconds(1f);
            }
            Check("place saved", Contains(answer, "Place saved"), answer);
            Check("unknown group", Contains(Say(_admin, "/customnpcs add nobody"), "no enabled group"));
            for (int i = 0; i < 20 && CustomNpcsOf(NpcGroup).Count == 0; i++)
                yield return new WaitForSeconds(0.5f);
            HumanNPC npc = CustomNpcsOf(NpcGroup).FirstOrDefault();
            Check("NPC came", npc != null);
            if (npc == null)
                yield break;
            yield return new WaitForSeconds(1.5f);

            Check("API knows it", mod.Call<bool>("IsCustomNpc", npc) && !mod.Call<bool>("IsCustomNpc", _anna));
            Check("at the place", Vector3.Distance(npc.transform.position, admin) < 12f, npc.transform.position);
            Equal("health", 222f, npc.MaxHealth());
            Equal("name", "Testbot", npc.displayName);
            Equal("clothes", "hoodie pants", string.Join(" ", npc.inventory.containerWear.itemList.Select(i => i.info.shortname).OrderBy(n => n)));
            Equal("weapon", "smg.mp5", string.Join(" ", npc.inventory.containerBelt.itemList.Select(i => i.info.shortname)));
            Check("weapon in hands", npc.GetHeldEntity() is BaseProjectile, npc.GetHeldEntity());
            Equal("walks near its place", 3f, npc.Brain.Navigator.MaxRoamDistanceFromHome);

            float health = npc.health;
            npc.Hurt(Hit(_anna, npc, DamageType.Bullet, 5f));
            Check("players can hurt it", npc.health < health, npc.health);
            Check("knows who hit it", npc.Brain.Senses.Memory.IsPlayerKnown(_anna));

            HumanNPC friend = mod.Call("SpawnNpc", NpcGroup, npc.transform.position + new Vector3(3, 0, 0)) as HumanNPC;
            Check("spawned by the API", friend != null && mod.Call<string>("GetNpcGroup", friend) == NpcGroup);
            if (friend != null)
            {
                float before = friend.health;
                friend.Hurt(new HitInfo(npc, friend, DamageType.Bullet, 20f, friend.transform.position));
                Equal("NPCs do not hurt each other", before, friend.health);
                friend.Kill();
            }
            answer = Run("customnpcs list");
            Check("list", Contains(answer, NpcGroup + ": 1 of 1"), answer);
            Debug.Log("[TEST] groups: " + answer.Replace("\n", " | "));

            double money = economics?.Call<double>("Balance", _bohdan.UserIDString) ?? 0;
            HashSet<NPCPlayerCorpse> old = new HashSet<NPCPlayerCorpse>(BaseNetworkable.serverEntities.OfType<NPCPlayerCorpse>());
            npc.Die(Hit(_bohdan, npc, DamageType.Bullet, 1000f));
            NPCPlayerCorpse corpse = BaseNetworkable.serverEntities.OfType<NPCPlayerCorpse>().FirstOrDefault(c => !old.Contains(c));
            Check("corpse", corpse != null);
            Equal("extra loot and nothing else", "scrap 7", corpse == null ? null : string.Join(" ", corpse.containers[0].itemList.Select(i => i.info.shortname + " " + i.amount)));
            Equal("corpse name", "Testbot", corpse?.playerName);
            Check("everyone knows", Sent.Any(s => s.Key == _anna.userID && Contains(s.Value, "Bohdan killed Testbot")));
            if (economics == null)
                Debug.Log("[TEST] Economics is not loaded, the reward is not checked");
            else
                Equal("reward", money + 50, economics.Call<double>("Balance", _bohdan.UserIDString));

            yield return new WaitForSeconds(5f);
            Equal("does not come back next to a player", 0, CustomNpcsOf(NpcGroup).Count);
            Vector3 away = new Vector3(20, 0, 20);
            foreach (BasePlayer player in new[] { _admin, _anna, _bohdan })
            {
                Vector3 place = player.transform.position + away;
                place.y = TerrainMeta.HeightMap.GetHeight(place) + 0.1f;
                Put(player, place);
            }
            yield return new WaitForSeconds(3f);
            Equal("came back", 1, CustomNpcsOf(NpcGroup).Count);
            Put(_admin, admin);
            Put(_anna, anna);
            Put(_bohdan, bohdan);

            Say(_admin, "/customnpcs clear");
            yield return new WaitForSeconds(1.5f);
            Equal("cleared", 0, CustomNpcsOf(NpcGroup).Count);
            Say(_admin, "/customnpcs respawn");
            yield return new WaitForSeconds(6f);
            Equal("respawned", 1, CustomNpcsOf(NpcGroup).Count);
            Say(_admin, "/customnpcs spawn " + NpcGroup);
            Equal("one more by command", 2, CustomNpcsOf(NpcGroup).Count);

            List<HumanNPC> all = BaseNetworkable.serverEntities.OfType<HumanNPC>().Where(n => mod.Call<bool>("IsCustomNpc", n)).ToList();
            Run("harmony.unload CustomNpcs");
            yield return new WaitForSeconds(1f);
            Check("unload removes all NPCs", all.Count > 1 && all.All(n => !n || n.IsDestroyed), all.Count);
            Run("harmony.load CustomNpcs");
            yield return new WaitForSeconds(6f);
            Equal("saved place is remembered", 1, CustomNpcsOf(NpcGroup).Count);
            answer = Say(_admin, "/customnpcs remove");
            Check("place forgotten", Contains(answer, "forgotten"), answer);
            yield return new WaitForSeconds(1f);
            Equal("its NPC is gone", 0, CustomNpcsOf(NpcGroup).Count);
        }
    }
}
