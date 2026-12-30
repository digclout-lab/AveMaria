using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Oxide.Plugins
{
    public sealed partial class ModTests
    {
        private IEnumerator Test_Kits()
        {
            // Оплата через Economics замість скрапу
            string config = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "HarmonyConfig", "Kits", "config.json"));
            File.WriteAllText(config, File.ReadAllText(config).Replace("\"Scrap\"", "\"Economics\""));
            Run("harmony.unload Kits");
            yield return new WaitForSeconds(1f);
            Run("harmony.load Kits");
            yield return new WaitForSeconds(2f);
            var kits = plugins.Find("Kits");
            Check("old permissions moved", permission.UserHasPermission(_anna.UserIDString, "kits.old"));
            Check("old groups moved", permission.UserHasPermission(_bohdan.UserIDString, "kits.vip") && !permission.UserHasPermission(_anna.UserIDString, "kits.vip"));
            Check("server owner manages kits", permission.UserHasPermission(_admin.UserIDString, "kits.admin"));

            List<string> names = new List<string>();
            kits.Call("GetKitNames", names);
            Check("kits are read", names.Contains("free") && names.Contains("vip") && names.Contains("paid"), string.Join(", ", names));

            int wood = _anna.inventory.GetAmount(-151838493);
            string answer = Say(_anna, "/kit free");
            Equal("free kit", 100, _anna.inventory.GetAmount(-151838493) - wood);
            Say(_anna, "/kit free");
            Equal("cooldown", 100, _anna.inventory.GetAmount(-151838493) - wood);

            wood = _anna.inventory.GetAmount(-151838493);
            Say(_anna, "/kit vip");
            Equal("needs permission", 0, _anna.inventory.GetAmount(-151838493) - wood);
            Run($"perms.grant user {_anna.UserIDString} kits.vip");
            Say(_anna, "/kit vip");
            Equal("permission from the shared list", 200, _anna.inventory.GetAmount(-151838493) - wood);

            var money = plugins.Find("Economics");
            money.Call("SetBalance", _anna.UserIDString, 30.0);
            wood = _anna.inventory.GetAmount(-151838493);
            Say(_anna, "/kit paid");
            Equal("not enough money", 0, _anna.inventory.GetAmount(-151838493) - wood);
            money.Call("SetBalance", _anna.UserIDString, 80.0);
            Say(_anna, "/kit paid");
            Equal("bought", 300, _anna.inventory.GetAmount(-151838493) - wood);
            Equal("money is taken", 30.0, money.Call<double>("Balance", _anna.UserIDString));

            // Такої споруди немає: набір не видано, гроші повернулися
            money.Call("SetBalance", _anna.UserIDString, 80.0);
            wood = _anna.inventory.GetAmount(-151838493);
            Say(_anna, "/kit house");
            Equal("no building, no kit", 0, _anna.inventory.GetAmount(-151838493) - wood);
            Equal("money is returned", 80.0, money.Call<double>("Balance", _anna.UserIDString));

            Check("other mods give kits", kits.Call("GiveKit", _bohdan, "free") is true);
            Check("isKit", kits.Call<bool>("isKit", "free") && !kits.Call<bool>("isKit", "nothing"));
            Check("unknown kit", kits.Call("GiveKit", _bohdan, "nothing") is string);
            yield return new WaitForSeconds(0.5f);
        }
    }
}
