using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Oxide.Core.Plugins;
using Rust;
using UnityEngine;

namespace Oxide.Plugins
{
    public sealed partial class ModTests
    {
        private static List<BaseEntity> ConvoyParts(Plugin convoy) =>
            BaseNetworkable.serverEntities.OfType<BaseEntity>().Where(e => convoy.Call<bool>("IsConvoyEntity", e)).ToList();

        private static ulong[] Ids(IEnumerable<BaseEntity> entities) => entities.Select(e => e.net.ID.Value).ToArray();

        /// <summary>Що з колишніх частин конвою ще є на сервері.</summary>
        private static string StillThere(ulong[] ids) => string.Join(", ", BaseNetworkable.serverEntities.Where(e => ids.Contains(e.net.ID.Value)).Select(e => e.ShortPrefabName));

        /// <summary>Місце якнайдалі від доріг, щоб охорона не бачила гравців.</summary>
        private static Vector3 FarFromRoads()
        {
            Vector3[] roads = TerrainMeta.Path.Roads.SelectMany(r => r.Path.Points).Where((p, i) => i % 5 == 0).ToArray();
            float half = TerrainMeta.Size.x * 0.45f, best = -1f;
            Vector3 place = Vector3.zero;
            for (int i = 0; i < 2000; i++)
            {
                Vector3 point = new Vector3(UnityEngine.Random.Range(-half, half), 0, UnityEngine.Random.Range(-half, half));
                point.y = TerrainMeta.HeightMap.GetHeight(point);
                if (point.y < 1f)
                    continue;
                float distance = roads.Length == 0 ? 0f : roads.Min(r => Vector3.Distance(r, point));
                if (distance > best)
                    (best, place) = (distance, point);
            }
            Debug.Log($"[TEST] players wait {best:0} m from the nearest road");
            return place;
        }

        private static void Blast(BasePlayer attacker, BaseCombatEntity target)
        {
            for (int i = 0; i < 20 && target && !target.IsDestroyed && !target.IsDead(); i++)
                target.Hurt(Hit(attacker, target, DamageType.Explosion, 100000f));
        }

        private IEnumerator Test_RoadConvoy()
        {
            Plugin convoy = plugins.Find("RoadConvoy"), economics = plugins.Find("Economics");
            Vector3 anna = _anna.transform.position, bohdan = _bohdan.transform.position, admin = _admin.transform.position;
            Vector3 hideout = FarFromRoads();
            Put(_anna, hideout);
            Put(_bohdan, hideout + Vector3.right);
            Put(_admin, hideout + Vector3.forward);

            Check("nothing at first", Contains(Say(_anna, "/convoy"), "no convoy") && !convoy.Call<bool>("IsConvoyActive"));
            int sent = Sent.Count;
            RunAs(_anna, "convoy.start");
            Check("a player can not start it", !convoy.Call<bool>("IsConvoyActive"));
            string answer = Run("convoy.start");
            if (Contains(answer, "no suitable road"))
            {
                Debug.Log($"[TEST] this map has no road for the convoy ({TerrainMeta.Path.Roads.Count} roads)");
                Check("not started without a road", !convoy.Call<bool>("IsConvoyActive"));
                yield break;
            }
            Check("started", convoy.Call<bool>("IsConvoyActive"), answer);
            Check("announced", Sent.Skip(sent).Any(s => s.Key == _anna.userID && Contains(s.Value, "armed convoy")));
            Check("second start is refused", Contains(Run("convoy.start"), "already"));
            if (!convoy.Call<bool>("IsConvoyActive"))
                yield break;
            yield return new WaitForSeconds(1.5f);

            List<BaseEntity> parts = ConvoyParts(convoy);
            BradleyAPC tank = parts.OfType<BradleyAPC>().FirstOrDefault();
            ModularCar[] cars = parts.OfType<ModularCar>().ToArray();
            HackableLockedCrate crate = parts.OfType<HackableLockedCrate>().FirstOrDefault();
            Check("Bradley, two cars and a crate", tank && cars.Length == 2 && crate, string.Join(", ", parts.Select(p => p.ShortPrefabName)));
            if (!tank || cars.Length == 0 || !crate)
                yield break;
            Equal("cars got their modules", 7, cars.Sum(c => c.AttachedModuleEntities.Count));
            Check("nothing of it is saved", !parts.Any(p => BaseEntity.saveList.Contains(p)), string.Join(", ", parts.Where(p => BaseEntity.saveList.Contains(p)).Select(p => p.ShortPrefabName)));
            Check("crate is on a car", crate.GetParentEntity() is ModularCar && Vector3.Distance(crate.transform.position, crate.GetParentEntity().transform.position) < 5f, crate.transform.localPosition);
            Debug.Log($"[TEST] crate at {crate.transform.localPosition} on {crate.GetParentEntity()?.ShortPrefabName}");
            Equal("own loot", 7, crate.inventory.GetAmount(ItemManager.FindItemDefinition("scrap").itemid, false));
            Check("markers", parts.OfType<MapMarkerGenericRadius>().Count() == 1 && parts.OfType<VendingMachineMapMarker>().Count() == 1);

            BaseCombatEntity[] all = new BaseCombatEntity[] { tank }.Concat(cars).ToArray();
            Vector3[] from = all.Select(v => v.transform.position).ToArray();
            yield return new WaitForSeconds(3f);
            for (int i = 0; i < all.Length; i++)
            {
                float height = all[i].transform.position.y - TerrainMeta.HeightMap.GetHeight(all[i].transform.position);
                Debug.Log($"[TEST] {all[i].ShortPrefabName} moved {Vector3.Distance(from[i], all[i].transform.position):0.0} m, {height:0.00} m over the terrain, tilt {Vector3.Angle(Vector3.up, all[i].transform.up):0}");
                Check($"vehicle {i} drives", Vector3.Distance(from[i], all[i].transform.position) > 2f, all[i].transform.position);
                Check($"vehicle {i} is not tilted over", Vector3.Angle(Vector3.up, all[i].transform.up) < 45f);
            }
            Vector3 marker = parts.OfType<MapMarkerGenericRadius>().First().transform.position;
            Check("marker follows", Vector3.Distance(marker, crate.transform.position) < 25f, Vector3.Distance(marker, crate.transform.position));
            Check("Bradley holds fire on the move", !tank.DoAI);

            BuildingBlock block = Build(Foundation, hideout + new Vector3(8, 0, 0), _anna);
            float health = block.health;
            block.Hurt(new HitInfo(cars[0], block, DamageType.Collision, 1000f, block.transform.position));
            Equal("a moving car does not break a house", health, block.health);
            block.Kill();
            float alive = _bohdan.health;
            _bohdan.Hurt(new HitInfo(cars[0], _bohdan, DamageType.Blunt, 1000f, _bohdan.transform.position));
            Equal("nor kills a player", alive, _bohdan.health);

            crate.RPC_Hack(new BaseEntity.RPCMessage { player = _anna });
            Check("no hacking on the move", !crate.IsBeingHacked());
            cars[0].MountPlayer(_anna);
            Check("nobody can drive it away", !_anna.isMounted);

            // Перший напад: удар по машині
            float carHealth = cars[1].health;
            cars[1].Hurt(Hit(_anna, cars[1], DamageType.Explosion, 100000f));
            Check("a car can not be destroyed", !cars[1].IsDestroyed && !cars[1].IsDead() && cars[1].health >= carHealth);
            yield return new WaitForSeconds(0.5f);
            List<NPCPlayer> guards = ConvoyParts(convoy).OfType<NPCPlayer>().ToList();
            Check("guards appear", guards.Count > 0, Run("convoy.status"));
            Debug.Log($"[TEST] {guards.Count} guards of 8, {string.Join(", ", guards.Select(g => Vector3.Distance(g.transform.position, tank.transform.position).ToString("0")))} m from Bradley");
            Check("stopped", Contains(Run("convoy.status"), "stopped") && tank.DoAI, Run("convoy.status"));
            Vector3 stop = tank.transform.position;
            sent = Sent.Count;
            crate.RPC_Hack(new BaseEntity.RPCMessage { player = _anna });
            Check("no hacking with guards alive", !crate.IsBeingHacked());
            Check("the player is told why", Sent.Skip(sent).Any(s => s.Key == _anna.userID && Contains(s.Value, "Kill all the guards")));
            yield return new WaitForSeconds(2f);
            Check("stands still", Vector3.Distance(stop, tank.transform.position) < 0.1f, Vector3.Distance(stop, tank.transform.position));

            // Ніхто не воює: охорона сідає в машини і конвой їде далі
            for (int i = 0; i < 15 && !Contains(Run("convoy.status"), "driving"); i++)
                yield return new WaitForSeconds(1f);
            Check("drives on without a fight", Contains(Run("convoy.status"), "driving"), Run("convoy.status"));
            Check("guards are gone", !ConvoyParts(convoy).OfType<NPCPlayer>().Any());
            stop = tank.transform.position;
            yield return new WaitForSeconds(2f);
            Check("moves again", Vector3.Distance(stop, tank.transform.position) > 1f);

            // Другий напад: до перемоги
            double money = economics?.Call<double>("Balance", _anna.UserIDString) ?? 0, friend = economics?.Call<double>("Balance", _bohdan.UserIDString) ?? 0;
            cars[0].Hurt(Hit(_anna, cars[0], DamageType.Bullet, 10f));
            yield return new WaitForSeconds(0.5f);
            guards = ConvoyParts(convoy).OfType<NPCPlayer>().ToList();
            Check("guards appear again", guards.Count > 0);
            foreach (NPCPlayer guard in guards)
                Blast(_bohdan, guard);
            Check("guards die", guards.All(g => !g || g.IsDestroyed || g.IsDead()));
            yield return new WaitForSeconds(1.5f);
            crate.RPC_Hack(new BaseEntity.RPCMessage { player = _anna });
            Check("no hacking while Bradley is alive", !crate.IsBeingHacked());
            Blast(_anna, tank);
            Check("Bradley dies", !tank || tank.IsDestroyed || tank.IsDead());
            yield return new WaitForSeconds(2.5f);
            Check("victory", Contains(Run("convoy.status"), "defeated"), Run("convoy.status"));
            if (economics == null)
                Debug.Log("[TEST] Economics is not loaded, the reward is not checked");
            else
            {
                double annaGot = economics.Call<double>("Balance", _anna.UserIDString) - money, bohdanGot = economics.Call<double>("Balance", _bohdan.UserIDString) - friend;
                Debug.Log($"[TEST] reward: Anna {annaGot}, Bohdan {bohdanGot}");
                Check("both are paid, 1000 in total", annaGot > 0 && bohdanGot > 0 && System.Math.Abs(annaGot + bohdanGot - 1000) <= 1, annaGot + bohdanGot);
            }
            crate.RPC_Hack(new BaseEntity.RPCMessage { player = _anna });
            Check("hacking starts", crate.IsBeingHacked());
            yield return new WaitForSeconds(6f);
            Check("hacked in the configured time", crate.IsFullyHacked() && crate.isLootable, crate.hackSeconds);

            ulong[] ids = Ids(parts.Where(p => p && !p.IsDestroyed && p.net != null).Concat(ConvoyParts(convoy)));
            answer = Run("convoy.stop");
            yield return new WaitForSeconds(1f);
            Check("removed by command", !convoy.Call<bool>("IsConvoyActive"), answer);
            Equal($"nothing is left of {ids.Length}", "", StillThere(ids));

            Run("convoy.start");
            yield return new WaitForSeconds(0.5f);
            ModularCar car = ConvoyParts(convoy).OfType<ModularCar>().First();
            car.Hurt(Hit(_anna, car, DamageType.Bullet, 10f));
            yield return new WaitForSeconds(0.5f);
            ids = Ids(ConvoyParts(convoy));
            Check("on the road with guards before unloading", ConvoyParts(convoy).OfType<NPCPlayer>().Any());
            Run("harmony.unload RoadConvoy");
            yield return new WaitForSeconds(1f);
            Equal($"unloading leaves nothing of {ids.Length}", "", StillThere(ids));
            Run("harmony.load RoadConvoy");
            yield return new WaitForSeconds(1f);

            Put(_anna, anna);
            Put(_bohdan, bohdan);
            Put(_admin, admin);
        }
    }
}
