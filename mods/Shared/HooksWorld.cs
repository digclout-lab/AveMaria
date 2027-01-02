using System.Collections.Generic;
using UnityEngine;

namespace RustServerManager.Mods
{
    /// <summary>Події світу: шкода, смерть, будівництво, турелі, пастки, ліфти.</summary>
    internal static partial class HookPatches
    {
        #region Шкода і смерть
        [Hook("OnEntityTakeDamage", typeof(BasePlayer), nameof(BasePlayer.Hurt), typeof(HitInfo))]
        private static bool HurtPlayerPrefix(BasePlayer __instance, HitInfo __0) =>
            __instance.IsDead() || __instance.IsTransferProtected() || Call("OnEntityTakeDamage", __instance, __0) == null;

        [Hook("OnEntityTakeDamage", typeof(BaseCombatEntity), nameof(BaseCombatEntity.Hurt), typeof(HitInfo))]
        private static bool HurtPrefix(BaseCombatEntity __instance, HitInfo __0) =>
            __instance is BasePlayer || __instance.IsDead() || __instance.IsTransferProtected() || Call("OnEntityTakeDamage", __instance, __0) == null;

        [Hook("OnEntityDeath", typeof(BaseCombatEntity), nameof(BaseCombatEntity.Die))]
        [Hook("OnPlayerDeath", typeof(BaseCombatEntity), nameof(BaseCombatEntity.Die))]
        private static bool DiePrefix(BaseCombatEntity __instance, HitInfo __0)
        {
            if (__instance.IsDead())
                return true;
            if (__instance is BasePlayer && Call("OnPlayerDeath", __instance, __0) != null)
                return false;
            Call("OnEntityDeath", __instance, __0);
            return true;
        }

        [Hook("OnEntityKill", typeof(BaseNetworkable), nameof(BaseNetworkable.Kill))]
        private static bool KillPrefix(BaseNetworkable __instance) => __instance.IsDestroyed || Call("OnEntityKill", __instance) == null;

        [Hook("OnPlayerAttack", typeof(BaseMelee), nameof(BaseMelee.DoAttackShared))]
        private static bool MeleeAttackPrefix(BaseMelee __instance, HitInfo __0)
        {
            BasePlayer player = __instance.GetOwnerPlayer();
            return !player || Call("OnPlayerAttack", player, __0) == null;
        }

        // Вогонь бʼє по всіх навколо: запамʼятовуємо, чий зараз хід, і впізнаємо його удар
        private static FireBall _burning, _spreading;

        [Hook("OnFireBallDamage", typeof(FireBall), nameof(FireBall.DoRadialDamage))]
        private static void BurnPrefix(FireBall __instance) => _burning = __instance;

        [Hook("OnFireBallDamage", typeof(FireBall), nameof(FireBall.DoRadialDamage))]
        private static void BurnPostfix() => _burning = null;

        [Hook("OnPlayerAttack", typeof(BaseCombatEntity), nameof(BaseCombatEntity.OnAttacked), typeof(HitInfo))]
        [Hook("OnFireBallDamage", typeof(BaseCombatEntity), nameof(BaseCombatEntity.OnAttacked), typeof(HitInfo))]
        private static bool AttackedPrefix(BaseCombatEntity __instance, HitInfo __0)
        {
            if (_burning)
                Call("OnFireBallDamage", _burning, __instance, __0);
            else if (__0.IsProjectile() && __0.InitiatorPlayer)
                return Call("OnPlayerAttack", __0.InitiatorPlayer, __0) == null;
            return true;
        }

        [Hook("OnFireBallSpread", typeof(FireBall), nameof(FireBall.TryToSpread))]
        private static void SpreadPrefix(FireBall __instance) => _spreading = __instance;

        [Hook("OnFireBallSpread", typeof(FireBall), nameof(FireBall.TryToSpread))]
        private static void SpreadPostfix() => _spreading = null;

        [Hook("OnFireBallSpread", typeof(BaseNetworkable), nameof(BaseNetworkable.Spawn))]
        private static void SpreadSpawnPostfix(BaseNetworkable __instance)
        {
            if (_spreading && __instance != _spreading && __instance is BaseEntity fire)
                Call("OnFireBallSpread", _spreading, fire);
        }
        #endregion

        #region Будівництво
        [Hook("CanBuild", typeof(Planner), nameof(Planner.DoBuild), typeof(Construction.Target), typeof(Construction))]
        private static bool CanBuildPrefix(Planner __instance, Construction.Target __0, Construction __1) => Call("CanBuild", __instance, __1, __0) == null;

        [Hook("OnEntityBuilt", typeof(Planner), nameof(Planner.DoBuild), typeof(Construction.Target), typeof(Construction))]
        private static void BuiltPostfix(Planner __instance, BaseEntity __result)
        {
            if (__result)
                Call("OnEntityBuilt", __instance, __result.gameObject);
        }

        [Hook("OnStructureUpgrade", typeof(BuildingBlock), "TryUpgradeToGrade")]
        private static bool UpgradePrefix(BuildingBlock __instance, ConstructionGrade __0, BasePlayer __1)
        {
            BuildingGrade grade = __0.gradeBase;
            // Коли гра й сама відмовить, плагін не питаємо
            return !__instance.CanChangeToGrade(grade.type, grade.skin, __1) || !__instance.CanAffordUpgrade(grade.type, grade.skin, __1)
                || Call("OnStructureUpgrade", __instance, __1, grade.type, grade.skin) == null;
        }

        [Hook("OnStructureRepair", typeof(BaseCombatEntity), nameof(BaseCombatEntity.DoRepair))]
        private static bool RepairPrefix(BaseCombatEntity __instance, BasePlayer __0) => Call("OnStructureRepair", __instance, __0) == null;

        [Hook("OnHammerHit", typeof(Hammer), nameof(Hammer.DoAttackShared))]
        private static bool HammerPrefix(Hammer __instance, HitInfo __0) => Call("OnHammerHit", __instance.GetOwnerPlayer(), __0) == null;

        [Hook("CanPickupEntity", typeof(BaseCombatEntity), "RPC_PickupStart")]
        private static bool PickupPrefix(BaseCombatEntity __instance, BaseEntity.RPCMessage __0) =>
            !__0.player.CanInteract() || !(Call("CanPickupEntity", __0.player, __instance) is bool allowed) || allowed;

        [Hook("OnCupboardAuthorize", typeof(BuildingPrivlidge), "AddAuthorize")]
        private static bool AuthorizePrefix(BuildingPrivlidge __instance, BaseEntity.RPCMessage __0) => Call("OnCupboardAuthorize", __instance, __0.player) == null;

        [Hook("OnCupboardProtectionCalculated", typeof(BuildingPrivlidge), "CalculateProtectedMinutes")]
        private static void ProtectionPostfix(BuildingPrivlidge __instance, float __result) => Call("OnCupboardProtectionCalculated", __instance, __result);

        [Hook("OnEntityGroundMissing", typeof(DestroyOnGroundMissing), "OnGroundMissing")]
        private static bool GroundMissingPrefix(DestroyOnGroundMissing __instance)
        {
            BaseEntity entity = __instance.gameObject.ToBaseEntity();
            return !entity || Call("OnEntityGroundMissing", entity) == null;
        }
        #endregion

        #region Турелі, пастки, ракети
        [Hook("OnTurretTarget", typeof(AutoTurret), nameof(AutoTurret.SetTarget))]
        private static bool TurretTargetPrefix(AutoTurret __instance, BaseCombatEntity __0) => !__0 || Call("OnTurretTarget", __instance, __0) == null;

        [Hook("OnNearbyTurretsScan", typeof(AutoTurret), "AddNearbyTurrets")]
        private static bool NearbyTurretsPrefix(AutoTurret __instance) => Call("OnNearbyTurretsScan", __instance) == null;

        [Hook("OnInterferenceUpdate", typeof(AutoTurret), "RecalculateInterference")]
        private static bool InterferencePrefix(AutoTurret __instance, ref bool __result) => Call("OnInterferenceUpdate", __instance) == null || Answer(false, ref __result);

        [Hook("OnSamSiteTargetScan", typeof(SamSite), "AddTargetSet")]
        private static bool SamTargetsPrefix(SamSite __instance, List<SamSite.ISamSiteTarget> __0) => Call("OnSamSiteTargetScan", __instance, __0) == null;

        [Hook("OnTrapTrigger", typeof(BearTrap), nameof(BearTrap.ObjectEntered))]
        [Hook("OnTrapTrigger", typeof(Landmine), nameof(Landmine.ObjectEntered))]
        private static bool TrapPrefix(BaseTrap __instance, GameObject __0) => Call("OnTrapTrigger", __instance, __0) == null;

        [Hook("OnEntityEnter", typeof(TriggerBase), "OnEntityEnter")]
        private static bool TriggerEnterPrefix(TriggerBase __instance, BaseEntity __0) => !__0 || Call("OnEntityEnter", __instance, __0) == null;

        [Hook("CanMlrsTargetLocation", typeof(MLRS), nameof(MLRS.RPC_SetTargetHitPos))]
        private static bool MlrsTargetPrefix(MLRS __instance, BaseEntity.RPCMessage __0) => Call("CanMlrsTargetLocation", __instance, __0.player) == null;

        [Hook("OnMlrsFire", typeof(MLRS), "Fire")]
        private static bool MlrsFirePrefix(MLRS __instance, BasePlayer __0) => Call("OnMlrsFire", __instance, __0) == null;
        #endregion

        #region Ліфти й кнопки
        [Hook("OnElevatorButtonPress", typeof(ElevatorLift), nameof(ElevatorLift.Server_RaiseLowerFloor))]
        private static bool LiftButtonPrefix(ElevatorLift __instance, BaseEntity.RPCMessage __0)
        {
            var press = Peek(__0, read => (Floor: read.Int32(), Relative: read.Bool()));
            return Call("OnElevatorButtonPress", __instance, __0.player, press.Floor > 0 ? Elevator.Direction.Up : Elevator.Direction.Down, !press.Relative) == null;
        }

        // Виклик ліфта кнопкою на поверсі теж проходить тут, тому окрема подія OnElevatorCall не потрібна
        [Hook("OnElevatorMove", typeof(Elevator), "RequestMoveLiftTo")]
        private static bool LiftMovePrefix(Elevator __instance, int __0, ref bool __result) => Call("OnElevatorMove", __instance, __0) == null || Answer(false, ref __result);

        [Hook("OnButtonPress", typeof(PressButton), nameof(PressButton.RPC_Press))]
        private static bool ButtonPrefix(PressButton __instance, BaseEntity.RPCMessage __0) => Call("OnButtonPress", __instance, __0.player) == null;
        #endregion
    }
}
