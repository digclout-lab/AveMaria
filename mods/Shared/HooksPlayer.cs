using ProtoBuf;
using System;
using UnityEngine;

namespace RustServerManager.Mods
{
    /// <summary>Події гравця: сон, відродження, спостереження, предмети, команди, замки, магазини.</summary>
    internal static partial class HookPatches
    {
        /// <summary>Читає дані повідомлення наперед і повертає позицію, щоб гра прочитала їх сама.</summary>
        private static T Peek<T>(BaseEntity.RPCMessage msg, Func<Network.NetRead, T> read)
        {
            long position = msg.read.Position;
            try
            {
                return read(msg.read);
            }
            catch (Exception)
            {
                return default; // пошкоджене повідомлення відкине сама гра
            }
            finally
            {
                msg.read.Position = position;
            }
        }

        #region Сон, відродження, спостереження
        [Hook("OnPlayerSleepEnded", typeof(BasePlayer), nameof(BasePlayer.EndSleeping))]
        private static void EndSleepingPrefix(BasePlayer __instance, out bool __state) => __state = __instance.IsSleeping();

        [Hook("OnPlayerSleepEnded", typeof(BasePlayer), nameof(BasePlayer.EndSleeping))]
        private static void EndSleepingPostfix(BasePlayer __instance, bool __state)
        {
            if (__state && !__instance.IsSleeping())
                Call("OnPlayerSleepEnded", __instance);
        }

        [Hook("OnPlayerSleep", typeof(BasePlayer), nameof(BasePlayer.StartSleeping))]
        private static bool StartSleepingPrefix(BasePlayer __instance) => __instance.IsSleeping() || Call("OnPlayerSleep", __instance) == null;

        [Hook("OnPlayerRespawned", typeof(BasePlayer), nameof(BasePlayer.RespawnAt))]
        private static void RespawnAtPostfix(BasePlayer __instance) => Call("OnPlayerRespawned", __instance);

        [Hook("OnPlayerRespawn", typeof(ServerMgr), nameof(ServerMgr.FindSpawnPoint))]
        private static void FindSpawnPointPostfix(BasePlayer __0, ref BasePlayer.SpawnPoint __result)
        {
            if (__0 && __result != null && Call("OnPlayerRespawn", __0, __result) is BasePlayer.SpawnPoint other)
                __result = other;
        }

        [Hook("OnPlayerSpectate", typeof(BasePlayer), nameof(BasePlayer.StartSpectating))]
        private static bool StartSpectatingPrefix(BasePlayer __instance) =>
            __instance.IsSpectating() || Call("OnPlayerSpectate", __instance, __instance.spectateFilter) == null;

        [Hook("OnPlayerSpectateEnd", typeof(BasePlayer), nameof(BasePlayer.StopSpectating))]
        private static bool StopSpectatingPrefix(BasePlayer __instance) =>
            !__instance.IsSpectating() || Call("OnPlayerSpectateEnd", __instance, __instance.spectateFilter) == null;

        [Hook("OnPlayerColliderEnable", typeof(BasePlayer), nameof(BasePlayer.EnablePlayerCollider))]
        private static bool EnableColliderPrefix(BasePlayer __instance) => Call("OnPlayerColliderEnable", __instance, __instance.playerCollider) == null;

        [Hook("OnPlayerViolation", typeof(AntiHack), nameof(AntiHack.AddViolation))]
        private static bool ViolationPrefix(BasePlayer __0, AntiHackType __1, float __2) => Call("OnPlayerViolation", __0, __1, __2) == null;

        // Сам звук не передаємо: копіювати його на кожне слово дорого, а плагінам потрібен лише гравець
        [Hook("OnPlayerVoice", typeof(BasePlayer), nameof(BasePlayer.OnReceivedVoice))]
        private static bool VoicePrefix(BasePlayer __instance) => Call("OnPlayerVoice", __instance, default(ArraySegment<byte>)) == null;

        [Hook("OnPlayerLand", typeof(BasePlayer), nameof(BasePlayer.ApplyFallDamageFromVelocity))]
        private static bool LandPrefix(BasePlayer __instance, float __0) => Call("OnPlayerLand", __instance, __0) == null;
        #endregion

        #region Мапа і команда
        [Hook("OnMapMarkerAdd", typeof(BasePlayer), nameof(BasePlayer.Server_AddMarker))]
        private static bool AddMarkerPrefix(BasePlayer __instance, BaseEntity.RPCMessage __0)
        {
            MapNote note = Peek(__0, read => read.Proto<MapNote>(null));
            return note == null || Call("OnMapMarkerAdd", __instance, note) == null;
        }

        [Hook("OnMapMarkerAdded", typeof(BasePlayer), nameof(BasePlayer.Server_AddMarker))]
        private static void AddMarkerPostfix(BasePlayer __instance, BaseEntity.RPCMessage __0)
        {
            var notes = __instance.State?.pointsOfInterest;
            if (notes != null && notes.Count > 0)
                Call("OnMapMarkerAdded", __instance, notes[notes.Count - 1]);
        }

        [Hook("OnTeamCreated", typeof(RelationshipManager), nameof(RelationshipManager.TryCreateTeam), typeof(BasePlayer))]
        private static void CreateTeamPrefix(BasePlayer __0, out ulong __state) => __state = __0 ? __0.currentTeam : 0;

        [Hook("OnTeamCreated", typeof(RelationshipManager), nameof(RelationshipManager.TryCreateTeam), typeof(BasePlayer))]
        private static void CreateTeamPostfix(BasePlayer __0, ulong __state)
        {
            if (__0 && __0.currentTeam != 0 && __0.currentTeam != __state)
                Call("OnTeamCreated", __0, __0.Team);
        }

        [Hook("OnTeamAcceptInvite", typeof(RelationshipManager.PlayerTeam), nameof(RelationshipManager.PlayerTeam.AcceptInvite))]
        private static bool AcceptInvitePrefix(RelationshipManager.PlayerTeam __instance, BasePlayer __0) => Call("OnTeamAcceptInvite", __instance, __0) == null;
        #endregion

        #region Предмети
        [Hook("OnActiveItemChanged", typeof(BasePlayer), nameof(BasePlayer.UpdateActiveItem))]
        private static void ActiveItemPrefix(BasePlayer __instance, out Item __state) => __state = __instance.GetActiveItem();

        [Hook("OnActiveItemChanged", typeof(BasePlayer), nameof(BasePlayer.UpdateActiveItem))]
        private static void ActiveItemPostfix(BasePlayer __instance, Item __state)
        {
            Item now = __instance.GetActiveItem();
            if (now != __state)
                Call("OnActiveItemChanged", __instance, __state, now);
        }

        [Hook("CanMoveItem", typeof(PlayerInventory), nameof(PlayerInventory.MoveItem))]
        private static bool MoveItemPrefix(PlayerInventory __instance, BaseEntity.RPCMessage __0)
        {
            var move = Peek(__0, read => (Item: read.ItemID(), Target: read.ItemContainerID(), Slot: (int)read.Int8(), Amount: (int)read.UInt32()));
            Item item = __instance.FindItemByUID(move.Item);
            return item == null || Call("CanMoveItem", item, __instance, move.Target, move.Slot, move.Amount) == null;
        }

        [Hook("OnItemAction", typeof(PlayerInventory), "ItemCmd")]
        private static bool ItemCmdPrefix(PlayerInventory __instance, BaseEntity.RPCMessage __0)
        {
            var command = Peek(__0, read => (Item: read.ItemID(), Name: read.String()));
            Item item = __instance.FindItemByUID(command.Item);
            return item == null || Call("OnItemAction", item, command.Name, __0.player) == null;
        }

        [Hook("OnLoseCondition", typeof(Item), nameof(Item.LoseCondition))]
        private static bool LoseConditionPrefix(Item __instance, ref float __0)
        {
            object[] args = { __instance, __0 };
            object answer = Host.Plugin?.CallOwn("OnLoseCondition", args);
            __0 = (float)args[1]; // плагін міг змінити втрату міцності
            return answer == null;
        }

        [Hook("OnBackpackDrop", typeof(PlayerInventory), nameof(PlayerInventory.TryDropBackpack))]
        private static bool DropBackpackPrefix(PlayerInventory __instance)
        {
            Item backpack = __instance.GetAnyBackpack();
            return backpack == null || Call("OnBackpackDrop", backpack, __instance) == null;
        }

        [Hook("OnPlayerDropActiveItem", typeof(BasePlayer), nameof(BasePlayer.ShouldDropActiveItem))]
        private static void DropActiveItemPostfix(BasePlayer __instance, ref bool __result)
        {
            Item item = __result ? __instance.GetActiveItem() : null;
            if (item != null && Call("OnPlayerDropActiveItem", __instance, item) != null)
                __result = false;
        }

        [Hook("CanCraft", typeof(ItemCrafter), nameof(ItemCrafter.CanCraft), typeof(ItemBlueprint), typeof(int), typeof(bool))]
        private static bool CanCraftPrefix(ItemCrafter __instance, ItemBlueprint __0, int __1, bool __2, ref bool __result) =>
            !(Call("CanCraft", __instance, __0, __1, __2) is bool allowed) || Answer(allowed, ref __result);

        /// <summary>Відповідь плагіна замість рішення гри.</summary>
        private static bool Answer(bool allowed, ref bool result)
        {
            result = allowed;
            return false;
        }
        #endregion

        #region Скрині, замки, магазини
        [Hook("CanLootEntity", typeof(StorageContainer), nameof(StorageContainer.PlayerOpenLoot))]
        [Hook("CanLootEntity", typeof(ContainerIOEntity), nameof(ContainerIOEntity.PlayerOpenLoot))]
        private static bool OpenLootPrefix(BaseEntity __instance, BasePlayer __0, ref bool __result) =>
            Call("CanLootEntity", __0, __instance) == null || Answer(false, ref __result);

        [Hook("CanLootEntity", typeof(LootableCorpse), "RPC_LootCorpse")]
        [Hook("CanLootEntity", typeof(DroppedItemContainer), "RPC_OpenLoot")]
        [Hook("CanLootEntity", typeof(ResourceContainer), "StartLootingContainer")]
        [Hook("CanLootEntity", typeof(WorldItem), "RPC_OpenLoot")]
        private static bool LootMessagePrefix(BaseEntity __instance, BaseEntity.RPCMessage __0) =>
            !__0.player || !__0.player.CanInteract() || Call("CanLootEntity", __0.player, __instance) == null;

        [Hook("OnLootEntity", typeof(PlayerLoot), nameof(PlayerLoot.StartLootingEntity))]
        private static void StartLootingPostfix(PlayerLoot __instance, BaseEntity __0, bool __result)
        {
            if (__result)
                Call("OnLootEntity", __instance.baseEntity, __0);
        }

        [Hook("OnLootEntityEnd", typeof(PlayerLoot), nameof(PlayerLoot.Clear))]
        private static void ClearLootPrefix(PlayerLoot __instance)
        {
            if (__instance.IsLooting() && __instance.entitySource)
                Call("OnLootEntityEnd", __instance.baseEntity, __instance.entitySource);
        }

        [Hook("CanUseLockedEntity", typeof(KeyLock), nameof(KeyLock.OnTryToOpen))]
        [Hook("CanUseLockedEntity", typeof(CodeLock), nameof(CodeLock.OnTryToOpen))]
        private static bool TryToOpenPrefix(BaseLock __instance, BasePlayer __0, ref bool __result) =>
            !(Call("CanUseLockedEntity", __0, __instance) is bool allowed) || Answer(allowed, ref __result);

        [Hook("CanUseMailbox", typeof(Mailbox), nameof(Mailbox.CanOpenLootPanel))]
        private static bool MailboxPrefix(Mailbox __instance, BasePlayer __0, ref bool __result) =>
            !(Call("CanUseMailbox", __0, __instance) is bool allowed) || Answer(allowed, ref __result);

        [Hook("CanUseVending", typeof(VendingMachine), nameof(VendingMachine.OpenShop))]
        private static bool OpenShopPrefix(VendingMachine __instance, BasePlayer __0) => !(Call("CanUseVending", __0, __instance) is bool allowed) || allowed;

        [Hook("CanAssignBed", typeof(SleepingBag), nameof(SleepingBag.AssignToFriend))]
        private static bool AssignBedPrefix(SleepingBag __instance, BaseEntity.RPCMessage __0) =>
            Call("CanAssignBed", __0.player, __instance, Peek(__0, read => read.UInt64())) == null;

        [Hook("CanMannequinSwap", typeof(Mannequin), "Server_RequestSwap")]
        private static bool MannequinPrefix(Mannequin __instance, BaseEntity.RPCMessage __0) => Call("CanMannequinSwap", __instance, __0.player) == null;
        #endregion

        #region Розмови і команди консолі
        [Hook("OnNpcConversationStart", typeof(NPCTalking), nameof(NPCTalking.Server_BeginTalking), typeof(BasePlayer))]
        private static bool BeginTalkingPrefix(NPCTalking __instance, BasePlayer __0) => Call("OnNpcConversationStart", __instance, __0, null) == null;

        [Hook("OnNpcConversationEnded", typeof(NPCTalking), nameof(NPCTalking.OnConversationEnded))]
        private static void ConversationEndedPostfix(NPCTalking __instance, BasePlayer __0) => Call("OnNpcConversationEnded", __instance, __0);

        [Hook("OnServerCommand", typeof(ConsoleSystem), "Internal")]
        private static bool ConsoleCommandPrefix(ConsoleSystem.Arg __0, ref bool __result) =>
            __0?.cmd == null || Call("OnServerCommand", __0) == null || Answer(false, ref __result);
        #endregion
    }
}
