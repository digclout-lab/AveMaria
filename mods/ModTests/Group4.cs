using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Rust.Ai.Gen2;
using Rust.Ai.Gen2.Nav;
using UnityEngine;

namespace Oxide.Plugins
{
    public sealed partial class ModTests
    {
        private static List<BaseEntity> Around(Vector3 position, float radius)
        {
            List<BaseEntity> list = new List<BaseEntity>();
            Vis.Entities(position, radius, list, Rust.Layers.Mask.Construction | Rust.Layers.Mask.Deployed);
            return list.Where(e => !e.IsDestroyed).Distinct().ToList();
        }

        /// <summary>Рівне сухе місце: навколо в межах радіуса ні води, ні круч.</summary>
        private static Vector3 DryPlace(float radius)
        {
            float half = World.Size * 0.45f;
            for (int i = 0; i < 20000; i++)
            {
                Vector3 place = new Vector3(Random.Range(-half, half), 0, Random.Range(-half, half));
                place.y = TerrainMeta.HeightMap.GetHeight(place);
                bool good = place.y > 2f;
                for (int a = 0; a < 360 && good; a += 30)
                    foreach (float r in new[] { radius / 2, radius })
                    {
                        float height = TerrainMeta.HeightMap.GetHeight(place + Quaternion.Euler(0, a, 0) * Vector3.forward * r);
                        good &= height > 1f && Mathf.Abs(height - place.y) < r * 0.6f;
                    }
                if (good && !Physics.CheckSphere(place + Vector3.up * 3f, 6f, LayerMask.GetMask("World", "Construction")))
                    return place;
            }
            throw new System.InvalidOperationException("no dry place on this map");
        }

        private IEnumerator Test_CopyPaste()
        {
            var paste = plugins.Find("CopyPaste");
            for (int i = 0; i < 60 && !paste.Call<bool>("IsPasteReady"); i++) // дані Steam
                yield return new WaitForSeconds(1f);
            Vector3 place = Near(0, 25);
            place.y = TerrainMeta.HeightMap.GetHeight(place) + 1f;
            BuildingBlock block = Build(Foundation, place, _anna);
            Build(Foundation, place + new Vector3(3, 0, 0), _anna, block.buildingID);
            StorageContainer box = Spawn<StorageContainer>(Box, place + new Vector3(0, 0.1f, 0), _anna);
            yield return null;
            ItemManager.CreateByName("scrap", 77).MoveToContainer(box.inventory);
            yield return new WaitForSeconds(0.5f);

            object answer = paste.Call("TryCopy", place, Vector3.zero, "testhouse", 0f, new string[0], null, null);
            for (int i = 0; i < 40 && !File.Exists(ModFile("CopyPaste", "data/copypaste/testhouse.json")); i++)
                yield return new WaitForSeconds(0.25f);
            Check("saved to a file", File.Exists(ModFile("CopyPaste", "data/copypaste/testhouse.json")), answer);

            Vector3 target = place + new Vector3(0, 40, 0);
            answer = paste.Call("TryPasteFromVector3", target, 0f, "testhouse", new[] { "stability", "false", "autoheight", "false" });
            for (int i = 0; i < 40 && Around(target, 8f).Count < 3; i++)
                yield return new WaitForSeconds(0.25f);
            yield return new WaitForSeconds(1f);
            List<BaseEntity> pasted = Around(target, 8f);
            Equal("foundations pasted", 2, pasted.OfType<BuildingBlock>().Count());
            StorageContainer copy = pasted.OfType<StorageContainer>().FirstOrDefault();
            Check("box pasted with its items", copy && copy.inventory.GetAmount(ItemManager.FindItemDefinition("scrap").itemid, true) == 77, answer);
            foreach (BaseEntity entity in pasted)
                if (!entity.IsDestroyed)
                    entity.Kill();
            Check("needs permission", !Contains(Say(_anna, "/paste testhouse"), "success"));
        }

        private IEnumerator Test_RaidableBases()
        {
            var raids = plugins.Find("RaidableBases");
            yield return WaitForNavmesh();
            Check("console command exists", ConsoleSystem.Index.Server.Dict.ContainsKey("global.rbevent"));
            Check("no raid here", !raids.Call<bool>("EventTerritory", _anna.transform.position));

            // Невелика база зі скринею та шафою, збережена через CopyPaste
            Vector3 place = DryPlace(20f);
            place.y += 1f;
            BuildingBlock block = Build(Foundation, place, _anna);
            for (int x = -1; x < 2; x++)
                for (int z = -1; z < 2; z++)
                    if (x != 0 || z != 0)
                        Build(Foundation, place + new Vector3(x * 3, 0, z * 3), _anna, block.buildingID);
            Spawn<StorageContainer>(Box, place + new Vector3(0, 0.1f, 0), _anna);
            Spawn<StorageContainer>(Box, place + new Vector3(3, 0.1f, 0), _anna);
            Spawn<BuildingPrivlidge>("assets/prefabs/deployable/tool cupboard/cupboard.tool.deployed.prefab", place + new Vector3(-3, 0.1f, 0), _anna);
            yield return new WaitForSeconds(0.5f);
            string file = ModFile("CopyPaste", "data/copypaste/RaidBase1.json");
            object answer = plugins.Find("CopyPaste").Call("TryCopy", place, Vector3.zero, "RaidBase1", 0f, new string[0], null, null);
            for (int i = 0; i < 40 && !File.Exists(file); i++)
                yield return new WaitForSeconds(0.25f);
            Check("base saved", File.Exists(file), answer);
            foreach (BaseEntity entity in Around(place, 8f))
                if (!entity.IsDestroyed)
                    entity.Kill();

            Run("harmony.unload RaidableBases");
            yield return new WaitForSeconds(1f);
            Run("harmony.load RaidableBases");
            raids = null;
            for (int i = 0; i < 90 && !(raids = plugins.Find("RaidableBases")); i++)
                yield return new WaitForSeconds(1f);
            HashSet<BuildingPrivlidge> before = new HashSet<BuildingPrivlidge>(BaseNetworkable.serverEntities.OfType<BuildingPrivlidge>());
            BuildingPrivlidge raid = null;
            for (int i = 0; i < 110 && !raid; i++)
            {
                if (i % 30 == 10)
                {
                    // Адміністратор дивиться згори на місце для бази
                    _admin.MovePosition(place + new Vector3(0, 40, 0));
                    _admin.eyes.NetworkUpdate(Quaternion.LookRotation(Vector3.down));
                    Debug.Log("[TEST] rbe: " + Say(_admin, "/rbe RaidBase1"));
                }
                yield return new WaitForSeconds(1f);
                raid = BaseNetworkable.serverEntities.OfType<BuildingPrivlidge>().FirstOrDefault(p => !before.Contains(p));
            }
            Check("raid base appeared", raid);
            if (!raid)
                yield break;
            yield return new WaitForSeconds(8f);
            Check("raid territory", raids.Call<bool>("EventTerritory", raid.transform.position));
            List<StorageContainer> boxes = Around(raid.transform.position, 20f).OfType<StorageContainer>().Where(b => b.ShortPrefabName.Contains("box")).ToList();
            Check($"boxes have loot: {string.Join(", ", boxes.Select(b => b.inventory.itemList.Count))}", boxes.Any(b => b.inventory.itemList.Count > 0));
            for (int i = 0; i < 40 && !BaseNetworkable.serverEntities.OfType<ScientistNPC>().Any(n => Vector3.Distance(n.transform.position, raid.transform.position) < 60f); i++)
                yield return new WaitForSeconds(1f);
            int guards = BaseNetworkable.serverEntities.OfType<ScientistNPC>().Count(n => Vector3.Distance(n.transform.position, raid.transform.position) < 60f);
            Check($"raid guards: {guards} at {raid.transform.position}", guards >= 1 && guards <= 4);
        }
    }
}
