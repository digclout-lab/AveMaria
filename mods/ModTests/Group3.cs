using System.Collections;
using System.Linq;
using UnityEngine;

namespace Oxide.Plugins
{
    public sealed partial class ModTests
    {
        private IEnumerator Test_ServerRewards()
        {
            var rewards = plugins.Find("ServerRewards");
            int start = rewards.Call<int>("CheckPoints", _anna.userID);
            Check("points added", rewards.Call<bool>("AddPoints", _anna.userID, 100));
            Equal("balance", start + 100, rewards.Call<int>("CheckPoints", _anna.userID));
            Check("string id works too", rewards.Call<bool>("TakePoints", _anna.UserIDString, 40));
            Equal("after taking", start + 60, rewards.Call<int>("CheckPoints", _anna.userID));
            Check("can not go below zero", !rewards.Call<bool>("TakePoints", _anna.userID, 1000000));
            string menu = Say(_anna, "/s");
            Check("shop opens", Contains(menu, "AddUI"), menu);
            Run("server.save");
            yield return new WaitForSeconds(1f);
        }

        private IEnumerator Test_GUIShop()
        {
            var economics = plugins.Find("Economics");
            Run("perms.grant group default guishop.use");
            economics.Call("SetBalance", _anna.UserIDString, 100000.0);
            Empty(_anna);
            yield return new WaitForSeconds(12f); // картинки меню завантажуються з інтернету
            string menu = Say(_anna, "/shop");
            Check("shop opens", Contains(menu, "AddUI"), menu);
            yield return new WaitForSeconds(0.5f);
            RunAs(_anna, "shop.buy Tool Hammer 1");
            string bought = string.Join("\n", Sent.Where(s => s.Key == _anna.userID).Select(s => s.Value).Skip(System.Math.Max(0, Sent.Count(s => s.Key == _anna.userID) - 2)));
            Check("money taken: " + economics.Call<double>("Balance", _anna.UserIDString), economics.Call<double>("Balance", _anna.UserIDString) < 100000.0, bought);
            Equal("item received", 1, Count(_anna, "hammer"));
        }

        private IEnumerator Test_Backpacks()
        {
            var backpacks = plugins.Find("Backpacks");
            Run("perms.grant group default backpacks.use");
            Empty(_anna);
            Say(_anna, "/backpack");
            yield return new WaitForSeconds(1f);
            ItemContainer container = backpacks.Call<ItemContainer>("API_GetBackpackContainer", _anna.userID);
            Check("container exists", container != null);
            Check("player is looting it", _anna.inventory.loot.IsLooting() && _anna.inventory.loot.containers.Contains(container));
            Item wood = ItemManager.CreateByName("wood", 500);
            int woodId = wood.info.itemid;
            Check("item goes in", container != null && wood.MoveToContainer(container));
            _anna.net.UpdateSubscriptions(int.MaxValue, int.MaxValue);
            Check("still sees the backpack after moving", _anna.net.subscriber.subscribed.Any(g => container.entityOwner != null && g == container.entityOwner.net.group));
            _anna.EndLooting();
            yield return null;
            Equal("amount through the API", 500, backpacks.Call<int>("API_GetBackpackItemAmount", _anna.userID, woodId));
            Check("no access without permission to others", !Contains(Say(_bohdan, "/viewbackpack Anna"), "opened"));
            Run("server.save");
            yield return new WaitForSeconds(1.5f);
            Check("saved", System.IO.File.Exists(ModFile("Backpacks", $"data/Backpacks/{_anna.UserIDString}.json")));
            Run("harmony.unload Backpacks");
            yield return new WaitForSeconds(1f);
            Run("harmony.load Backpacks");
            yield return new WaitForSeconds(2f);
            Equal("items survive a reload", 500, plugins.Find("Backpacks").Call<int>("API_GetBackpackItemAmount", _anna.userID, woodId));
        }

        private IEnumerator Test_RemoverTool()
        {
            BuildingBlock block = Build(Foundation, Near(2.5f, 0), _anna);
            yield return new WaitForSeconds(0.5f);
            Empty(_anna);
            foreach (string cost in new[] { "wood", "stones", "metal.fragments", "metal.refined" })
                _anna.GiveItem(ItemManager.CreateByName(cost, 1000));
            string answer = Say(_anna, "/remove");
            Check("needs permission", _anna.GetComponents<MonoBehaviour>().All(c => c.GetType().Name != "ToolRemover"), answer);
            Run("perms.grant group default removertool.normal");
            answer = Say(_anna, "/remove");
            Check("tool is on", _anna.GetComponents<MonoBehaviour>().Any(c => c.GetType().Name == "ToolRemover"), answer);
            Check("the block stays", !block.IsDestroyed);

            // Гравець дивиться на фундамент і натискає кнопку
            MonoBehaviour tool = _anna.GetComponents<MonoBehaviour>().First(c => c.GetType().Name == "ToolRemover");
            Vector3 aim = block.WorldSpaceBounds().ToBounds().center - _anna.eyes.position;
            _anna.serverInput.current.aimAngles = Quaternion.LookRotation(aim).eulerAngles;
            _anna.eyes.NetworkUpdate(Quaternion.LookRotation(aim));
            for (int i = 0; i < 60 && !block.IsDestroyed; i++)
            {
                _anna.serverInput.current.aimAngles = Quaternion.LookRotation(aim).eulerAngles;
                _anna.serverInput.previous.buttons = 0;
                _anna.serverInput.current.buttons = (int)BUTTON.FIRE_PRIMARY;
                yield return null;
            }
            _anna.serverInput.current.buttons = 0;
            string last = string.Join(" | ", Sent.Where(s => s.Key == _anna.userID && !s.Value.StartsWith("AddUI")).Select(s => s.Value).Reverse().Take(4));
            Check("the block is removed", block.IsDestroyed, last + $"; can interact {_anna.CanInteract()}, distance {Vector3.Distance(_anna.eyes.position, block.transform.position)}");
            if (tool)
                Say(_anna, "/remove");
            yield return null;
            Check("tool is off", _anna.GetComponents<MonoBehaviour>().All(c => c.GetType().Name != "ToolRemover"));
        }

        private IEnumerator Test_AdminRadar()
        {
            string answer = Say(_anna, "/radar");
            Check("ordinary player can not", _anna.GetComponents<MonoBehaviour>().All(c => c.GetType().Name != "Radar"), answer);
            answer = Say(_admin, "/radar");
            yield return new WaitForSeconds(2f);
            Check("admin can", _admin.GetComponents<MonoBehaviour>().Any(c => c.GetType().Name == "Radar"), answer);
            Check("it draws other players", Sent.Any(s => s.Key == _admin.userID && Contains(s.Value, "ddraw")));
            Say(_admin, "/radar");
            yield return new WaitForSeconds(0.5f);
            Check("off", _admin.GetComponents<MonoBehaviour>().All(c => c.GetType().Name != "Radar"));
        }
    }
}
