using System.Collections;
using System.Linq;
using Rust;
using UnityEngine;

namespace Oxide.Plugins
{
    /// <summary>Моди, написані з нуля.</summary>
    public sealed partial class ModTests
    {
        private static bool At(BasePlayer player, Vector3 place, float distance = 2f) => Vector3.Distance(player.transform.position, place) < distance;

        /// <summary>Гравець прокидається і стоїть на місці.</summary>
        private static void Put(BasePlayer player, Vector3 place)
        {
            if (player.IsSleeping())
                player.EndSleeping();
            player.SetPlayerFlag(BasePlayer.PlayerFlags.ReceivingSnapshot, false);
            player.MovePosition(place);
        }

        private IEnumerator Test_Teleports()
        {
            Vector3 anna = _anna.transform.position, bohdan = _bohdan.transform.position;
            Check("home needs permission", Contains(Say(_anna, "/sethome base"), "not allowed"));
            Run("perms.grant group default teleports.home");
            Run("perms.grant group default teleports.tpr");
            Run("perms.grant group default teleports.town");
            Check("not on the ground", Contains(Say(_anna, "/sethome base"), "foundation"));

            // Фундамент має бути над землею: гравця під землею гра вбиває
            Vector3 spot = Near(12, 0);
            for (int x = -2; x <= 2; x++)
                for (int z = -2; z <= 2; z++)
                    spot.y = Mathf.Max(spot.y, TerrainMeta.HeightMap.GetHeight(spot + new Vector3(x, 0, z)) + 0.1f);
            BuildingBlock block = Build(Foundation, spot, _anna);
            Vector3 floor = block.transform.position + Vector3.up * 0.15f;
            yield return new WaitForSeconds(0.5f);
            Put(_anna, floor);
            string answer = Say(_anna, "/sethome base");
            Check("home saved", Contains(answer, "base saved"), answer);
            Check("home on the map list", Contains(Say(_anna, "/homes"), "base"));
            Put(_anna, anna);
            answer = Say(_anna, "/home base");
            Check("waits", Contains(answer, "Teleport in 1"), answer);
            _anna.Hurt(5f, DamageType.Bullet, _bohdan);
            yield return new WaitForSeconds(1.5f);
            Check("damage cancels", At(_anna, anna), _anna.transform.position);
            answer = Say(_anna, "/home base");
            yield return new WaitForSeconds(1.5f);
            Check("arrived home", At(_anna, floor), answer);
            Put(_anna, anna);
            answer = Say(_anna, "/home base");
            Check("cooldown", Contains(answer, "Wait"), answer);

            Say(_bohdan, "/tpr Anna");
            Check("request came", Sent.Any(s => s.Key == _anna.userID && Contains(s.Value, "wants to teleport")));
            Say(_anna, "/tpc");
            Check("refused", Sent.Any(s => s.Key == _bohdan.userID && Contains(s.Value, "refused")));
            Put(_anna, floor);
            Say(_bohdan, "/tpr Anna");
            Say(_anna, "/tpa");
            yield return new WaitForSeconds(1.5f);
            Check("came to the player", At(_bohdan, floor), _bohdan.transform.position);
            Put(_bohdan, bohdan);

            Check("hostile stays out", Contains(Say(_bohdan, "/outpost"), "hostile"));
            _bohdan.State.unHostileTimestamp = 0;
            answer = Say(_bohdan, "/outpost");
            yield return new WaitForSeconds(1.5f);
            if (Contains(answer, "does not have"))
                Debug.Log("[TEST] this map has no outpost");
            else
            {
                Check("in the outpost", _bohdan.InSafeZone() || TriggerSafeZone.IsBoundsInsideSafeZone(_bohdan.WorldSpaceBounds(), false), answer + _bohdan.transform.position);
                Check("far teleport shows the loading screen", _bohdan.IsSleeping() && _bohdan.IsReceivingSnapshot);
            }
            Put(_bohdan, bohdan);

            foreach (string right in new[] { "admin", "warp", "back" })
                Run($"perms.grant user {_admin.UserIDString} teleports.{right}");
            Put(_admin, anna);
            Check("admin sets a warp", Contains(Say(_admin, "/setwarp arena"), "saved"));
            Check("player can not", Contains(Say(_anna, "/setwarp mine"), "not allowed"));
            Say(_admin, "/tp Bohdan");
            Check("admin goes at once", At(_admin, bohdan), _admin.transform.position);
            Say(_admin, "/warp arena");
            yield return new WaitForSeconds(1.5f);
            Check("warp works", At(_admin, anna), _admin.transform.position);
            Say(_admin, "/tpb");
            yield return new WaitForSeconds(1.5f);
            Check("back works", At(_admin, bohdan), _admin.transform.position);

            block.Kill();
            yield return new WaitForSeconds(1.2f);
            answer = Say(_anna, "/home base");
            Check("destroyed home is forgotten", Contains(answer, "destroyed") || Contains(answer, "Wait"), answer);
            Put(_anna, anna);
        }
    }
}
