using System;
using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Oxide.Plugins
{
    public sealed partial class ModTests
    {
        private IEnumerator Test_Shared()
        {
            Check("perms.show lists mods", Contains(Run("perms.show"), "group default"), Run("perms.show"));
            Check("unknown permission refused", Contains(Run("perms.grant user Anna nothing.here"), "does not exist"));
            permission.RegisterPermission("modtests.one", this);
            Check("no permission at first", !permission.UserHasPermission(_anna.UserIDString, "modtests.one"));
            Run("perms.grant user Anna modtests.one");
            Check("granted by name", permission.UserHasPermission(_anna.UserIDString, "modtests.one"));
            Run("perms.revoke user Anna modtests.one");
            Check("revoked", !permission.UserHasPermission(_anna.UserIDString, "modtests.one"));
            Run("perms.group add vip");
            Run("perms.grant group vip modtests.*");
            Run($"perms.usergroup add {_bohdan.UserIDString} vip");
            Check("permission through group and *", permission.UserHasPermission(_bohdan.UserIDString, "modtests.one"));
            Check("others do not get it", !permission.UserHasPermission(_anna.UserIDString, "modtests.one"));
            Run("perms.group remove vip");
            Check("group removed", !permission.UserHasPermission(_bohdan.UserIDString, "modtests.one"));
            Say(_anna, "hello there");
            yield return new WaitForSeconds(0.5f); // гра перевіряє повідомлення у фоні
            Check("ordinary chat still works", ConVar.Chat.History.Any(c => c.Message == "hello there" && c.UserId == _anna.UserIDString));

            int ticks = 0;
            Timer repeating = timer.Repeat(0.1f, 3, () => ticks++);
            Timer stopped = timer.Once(0.1f, () => ticks += 100);
            stopped.Destroy();
            yield return new WaitForSeconds(1f);
            Equal("timer runs 3 times, stopped one does not", 3, ticks);
            Check("timer is finished", repeating.Destroyed);
        }

        private IEnumerator Test_Economics()
        {
            var economics = plugins.Find("Economics");
            // Винагороду могли дати попередні перевірки
            economics.Call("SetBalance", _bohdan.UserIDString, 1000.0);
            Equal("start balance", 1000, economics.Call<double>("Balance", _anna.UserIDString));
            Check("deposit", economics.Call<bool>("Deposit", _anna.UserIDString, 500.0));
            Check("int amount and ulong id", economics.Call<bool>("Deposit", _anna.userID, 100));
            Equal("balance after deposits", 1600, economics.Call<double>("Balance", _anna.UserIDString));
            Check("can not take more than there is", !economics.Call<bool>("Withdraw", _anna.UserIDString, 5000.0));
            Check("/balance", Contains(Say(_anna, "/balance"), "1,600") || Contains(Say(_anna, "/balance"), "1600"), Say(_anna, "/balance"));
            Run("perms.grant group default economics.transfer");
            string answer = Say(_anna, "/transfer Bohdan 600");
            Equal("sender after /transfer: " + answer, 1000, economics.Call<double>("Balance", _anna.UserIDString));
            Equal("receiver after /transfer", 1600, economics.Call<double>("Balance", _bohdan.UserIDString));
            Say(_anna, "/deposit Anna 1000000");
            Equal("/deposit needs permission", 1000, economics.Call<double>("Balance", _anna.UserIDString));
            Run("deposit Anna 50");
            Equal("deposit from the server console", 1050, economics.Call<double>("Balance", _anna.UserIDString));
            Run("server.save");
            yield return new WaitForSeconds(2f);
            string file = ModFile("Economics", "data/Economics.json");
            Check("saved with the world", File.Exists(file) && File.ReadAllText(file).Contains("1050"));
        }

        private IEnumerator Test_QuickSmelt()
        {
            // У налаштуваннях для перевірки: швидкість ×20, вихід металу ×2
            BaseOven oven = Spawn<BaseOven>("assets/prefabs/deployable/furnace/furnace.prefab", _anna.transform.position + new Vector3(6, 0, 6), _anna);
            yield return null;
            Private(oven, "SVSwitch", Message(_anna, true));
            yield return null;
            ItemManager.CreateByName("wood", 200).MoveToContainer(oven.inventory);
            ItemManager.CreateByName("metal.ore", 30).MoveToContainer(oven.inventory);
            Private(oven, "SVSwitch", Message(_anna, true));
            Check("on without permission works as in the game", oven.IsOn());
            Private(oven, "SVSwitch", Message(_anna, false));
            Check("off", !oven.IsOn());
            Run("perms.grant group default quicksmelt.use");
            Private(oven, "SVSwitch", Message(_anna, true));
            Check("on", oven.IsOn());
            yield return new WaitForSeconds(5f);
            int metal = oven.inventory.GetAmount(ItemManager.FindItemDefinition("metal.fragments").itemid, false);
            int ore = oven.inventory.GetAmount(ItemManager.FindItemDefinition("metal.ore").itemid, false);
            Check("smelts 20 times faster", ore <= 15, $"ore {ore}, metal {metal}");
            Equal("output x2", (30 - ore) * 2, metal);
            Private(oven, "SVSwitch", Message(_anna, false));
            Check("off again", !oven.IsOn());
            Private(oven, "SVSwitch", Message(_anna, true));
            Run("harmony.unload QuickSmelt");
            yield return null;
            Check("keeps burning after unload", oven.IsOn());
            Run("harmony.load QuickSmelt");
            yield return new WaitForSeconds(1f);
            oven.Kill();
        }

        private static BaseEntity.RPCMessage Message(BasePlayer player, bool value)
        {
            Network.NetRead read = Facepunch.Pool.Get<Network.NetRead>();
            byte[] bytes = { value ? (byte)1 : (byte)0 };
            read.Start(0UL, "", bytes);
            return new BaseEntity.RPCMessage { player = player, connection = player.net.connection, read = read };
        }

        private IEnumerator Test_StackSizeController()
        {
            ItemDefinition wood = ItemManager.FindItemDefinition("wood");
            int vanilla = wood.stackable;
            yield return new WaitForSeconds(3f);
            string answer = Run("stacksizecontroller.setstack wood 5000");
            Item item = ItemManager.Create(wood, 1);
            Equal("wood stack: " + answer, 5000, item.MaxStackable());
            item.amount = 4000;
            Empty(_anna);
            _anna.GiveItem(item);
            _anna.GiveItem(ItemManager.Create(wood, 900));
            Equal("4900 wood in one slot", 1, _anna.inventory.containerMain.itemList.Concat(_anna.inventory.containerBelt.itemList).Count(i => i.info == wood));
            string search = Run("stacksizecontroller.itemsearch wood");
            Check("search shows a table", Contains(search, "wood") && search.Contains("\n"), search);
            RunAs(_anna, "stacksizecontroller.setstack wood 77");
            Equal("players can not change it", 5000, ItemManager.Create(wood, 1).MaxStackable());
            Run("harmony.unload StackSizeController");
            yield return null;
            Equal("back to the game's size after unload", vanilla, wood.stackable);
            Run("harmony.load StackSizeController");
            yield return new WaitForSeconds(3f);
            Equal("remembered after reload", 5000, ItemManager.Create(wood, 1).MaxStackable());
            Empty(_anna);
        }

        private IEnumerator Test_GatherRates()
        {
            Check("shows the rates", Contains(Say(_anna, "/gather"), "Tools: x1"), Say(_anna, "/gather"));
            RunAs(_anna, "gather.rate tool * 9");
            Check("players can not change them", Contains(Run("gather.rate"), "Tools: x1"), Run("gather.rate"));
            Check("wrong item refused", Contains(Run("gather.rate tool nothing 2"), "no item"));

            int once = Mine();
            Run("gather.rate tool stones 3");
            Equal("stones x3", once * 3, Mine());
            Run("gather.rate tool * 5");
            Equal("an item rate beats *", once * 3, Mine());
            Run("gather.rate tool stones default");
            Equal("* works for the rest", once * 5, Mine());
            Run("gather.rate tool * 100");
            int big = Mine();
            Check("large amounts are split into stacks once", big == once * 100, big + " of " + once * 100);
            Run("gather.rate tool * 1");

            Equal("pickup without a multiplier", 50, PickUp());
            Run("gather.rate pickup * 4");
            Equal("pickup x4", 200, PickUp());
            Equal("tools are not affected", once, Mine());
            Run("gather.rate pickup * 1");
            Empty(_anna);
            yield break;
        }

        private int Mine()
        {
            Empty(_anna);
            ResourceEntity ore = Spawn<ResourceEntity>("assets/bundled/prefabs/autospawn/resource/ores/stone-ore.prefab", _anna.transform.position + Vector3.forward * 3f);
            ResourceDispenser dispenser = ore.GetComponent<ResourceDispenser>();
            ItemAmount stones = dispenser.containedItems.First(i => i.itemDef.shortname == "stones");
            dispenser.GiveResourceFromItem(_anna, stones, 1f, 0f, null);
            ore.Kill();
            return Count(_anna, "stones");
        }

        private int PickUp()
        {
            Empty(_anna);
            CollectibleEntity wood = Spawn<CollectibleEntity>("assets/bundled/prefabs/autospawn/collectable/wood/wood-collectable.prefab", _anna.transform.position + Vector3.forward);
            wood.DoPickup(_anna, false);
            return Count(_anna, "wood");
        }
    }
}
