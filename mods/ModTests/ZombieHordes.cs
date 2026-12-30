using System.Collections;
using System.Linq;
using Rust;
using UnityEngine;

namespace Oxide.Plugins
{
    /// <summary>Орди: поява, спільний напад, нагорода, ріст, прибирання.</summary>
    public sealed partial class ModTests
    {
        private ScarecrowNPC[] HordeZombies() => BaseNetworkable.serverEntities.OfType<ScarecrowNPC>()
            .Where(z => !z.IsDestroyed && !z.IsDead() && plugins.Find("ZombieHordes")?.Call<bool>("IsHordeZombie", z) == true).ToArray();

        private int HordeCount() => plugins.Find("ZombieHordes").Call<int>("GetHordeCount");

        private static float Middle(ScarecrowNPC[] zombies, BasePlayer player) =>
            zombies.Where(z => z && !z.IsDestroyed).Select(z => Vector3.Distance(z.transform.position, player.transform.position)).DefaultIfEmpty(-1f).Average();

        private IEnumerator Test_ZombieHordes()
        {
            Vector3 admin = _admin.transform.position, anna = _anna.transform.position, bohdan = _bohdan.transform.position;
            Check("spawn needs permission", Contains(Say(_admin, "/horde spawn 4"), "not allowed"));
            Run($"perms.grant user {_admin.UserIDString} zombiehordes.admin");
            for (int i = 0; i < 60 && !Contains(Say(_admin, "/horde list"), "no hordes"); i++)
                yield return new WaitForSeconds(1f);
            Check("list is empty", Contains(Say(_admin, "/horde list"), "no hordes"));
            Check("console can not spawn near itself", Contains(Run("horde.spawn 4"), "player"));

            // Адміністратор літає, решта далеко: спершу орді нема на кого нападати
            _admin.modelState.flying = true;
            foreach (BasePlayer player in new[] { _anna, _bohdan })
            {
                Vector3 far = admin + new Vector3(player == _anna ? -60f : 45f, 0f, 0f);
                far.y = TerrainMeta.HeightMap.GetHeight(far) + 0.1f;
                Put(player, far);
                player.health = 100f;
            }

            string answer = Say(_admin, "/horde spawn 4");
            for (int i = 0; i < 60 && Contains(answer, "preparing"); i++)
            {
                yield return new WaitForSeconds(1f);
                answer = Say(_admin, "/horde spawn 4");
            }
            ScarecrowNPC[] zombies = HordeZombies();
            Equal("size: " + answer, 4, zombies.Length);
            Equal("one horde", 1, HordeCount());
            Check("near the admin", zombies.All(z => Vector3.Distance(z.transform.position, admin) < 20f), Middle(zombies, _admin));
            Check("health and name", zombies.All(z => z.health == 120f && z.MaxHealth() == 120f && z.displayName == "Walker"),
                string.Join(", ", zombies.Select(z => $"{z.displayName} {z.health}/{z.MaxHealth()}")));
            Check("not saved", zombies.All(z => !z.enableSaving));
            answer = Run("horde.list");
            Check("list shows size and place", Contains(answer, "4 zombies") && Contains(answer, MapHelper.PositionToString(admin)), answer);

            yield return new WaitForSeconds(4f);
            Check("alive after start", zombies.All(z => !z.IsDestroyed && !z.IsDead()));
            Check("on the navmesh", zombies.All(z => z.Brain.Navigator && z.Brain.Navigator.Agent.isOnNavMesh));
            Check("admin in noclip is ignored", !Contains(Run("horde.list"), "attacking"), Run("horde.list"));

            // Удар по одному піднімає всіх
            float before = Middle(zombies, _bohdan);
            zombies[0].Hurt(Hit(_bohdan, zombies[0], DamageType.Bullet, 5f));
            Check("others know the attacker", zombies.All(z => z.Brain.Senses.Memory.Players.Contains(_bohdan)),
                zombies.Count(z => z.Brain.Senses.Memory.Players.Contains(_bohdan)));
            Check("list shows the target", Contains(Run("horde.list"), "attacking Bohdan"), Run("horde.list"));
            yield return new WaitForSeconds(5f);
            float after = Middle(zombies, _bohdan);
            Check("the horde goes to the attacker", after < before - 5f, $"{before} -> {after}");
            _bohdan.health = 100f;
            // Поки орда йшла, вона могла когось убити і вирости
            int size = HordeZombies().Length;

            // Нагорода
            var economics = plugins.Find("Economics");
            double money = economics?.Call<double>("Balance", _bohdan.UserIDString) ?? 0;
            zombies[0].Hurt(Hit(_bohdan, zombies[0], DamageType.Bullet, 5000f));
            Check("killed", zombies[0].IsDestroyed || zombies[0].IsDead());
            Equal("horde is smaller", size - 1, HordeZombies().Length);
            if (economics == null)
                Debug.Log("[TEST] Economics is not loaded, reward is not checked");
            else
                Equal("reward", money + 25, economics.Call<double>("Balance", _bohdan.UserIDString));

            // Ріст
            size = HordeZombies().Length;
            Vector3 place = zombies[1].transform.position;
            NPCPlayer guard = Spawn<NPCPlayer>("assets/rust.ai/agents/npcplayer/humannpc/scientist/scientistnpc_roam.prefab", place + Vector3.forward);
            guard.Hurt(new HitInfo(zombies[1], guard, DamageType.Slash, 5000f, guard.transform.position));
            yield return new WaitForSeconds(0.5f);
            Equal("grew after killing an NPC", size + 1, HordeZombies().Length);

            foreach (ScarecrowNPC zombie in HordeZombies())
                zombie.Hurt(Hit(_bohdan, zombie, DamageType.Bullet, 5000f));
            Equal("no zombies", 0, HordeZombies().Length);
            Equal("horde is gone", 0, HordeCount());

            // Прибирання
            Say(_admin, "/horde spawn 2");
            Say(_admin, "/horde spawn 100");
            Equal("size limit", 8, HordeZombies().Length);
            Check("clear", Contains(Say(_admin, "/horde clear"), "removed: 2") && HordeZombies().Length == 0);
            Say(_admin, "/horde spawn");
            zombies = HordeZombies();
            Equal("size from the settings", 3, zombies.Length);
            Run("harmony.unload ZombieHordes");
            yield return new WaitForSeconds(1f);
            Check("unload leaves no zombies", zombies.All(z => !z || z.IsDestroyed));
            Run("harmony.load ZombieHordes");
            yield return new WaitForSeconds(2f);

            _admin.modelState.flying = false;
            Put(_admin, admin);
            Put(_anna, anna);
            Put(_bohdan, bohdan);
            _bohdan.health = 100f;
        }
    }
}
