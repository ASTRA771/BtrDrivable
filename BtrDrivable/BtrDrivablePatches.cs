using System;
using System.Reflection;
using Comfort.Common;
using EFT;
using EFT.Ballistics;
using EFT.CameraControl;
using EFT.HealthSystem;
using EFT.InventoryLogic;
using EFT.UI;
using EFT.Vehicle;
using HarmonyLib;
using UnityEngine;

namespace BtrDrivable
{
    [HarmonyPatch(typeof(GameWorld), nameof(GameWorld.RegisterPlayer))]
    internal static class GameWorldRegisterPlayerPatch
    {
        [HarmonyPostfix]
        private static void Postfix(IPlayer iPlayer)
        {
            try
            {
                if (iPlayer == null || !iPlayer.IsYourPlayer) return;
                var world = Singleton<GameWorld>.Instance;
                if (world == null) return;
                var player = world.MainPlayer;
                if (player == null) player = iPlayer as Player;
                if (player == null) return;
                if (player.gameObject.GetComponent<BtrDrivableManager>() != null) return;
                player.gameObject.AddComponent<BtrDrivableManager>();
                if (BtrDrivablePlugin.Log != null)
                    BtrDrivablePlugin.Log.LogInfo("[Btr] manager attached to player " + player.ProfileId);
            }
            catch (Exception e)
            {
                if (BtrDrivablePlugin.Log != null) BtrDrivablePlugin.Log.LogError("[Btr] RegisterPlayer postfix: " + e);
            }
        }
    }

    internal static class BtrInteractionBridge
    {
        private static readonly FieldInfo PossibleInteractionsField =
            typeof(Player).GetField("PossibleInteractionsChanged", BindingFlags.Instance | BindingFlags.NonPublic);

        internal static void RaisePossibleInteractionsChanged(Player player)
        {
            if (player == null) return;
            try
            {
                var d = player.PossibleInteractionsChangedField;
                if (d != null) d.Invoke();
            }
            catch (Exception e) { BtrDrivablePlugin.LogOnce("raise-interactions", e); }
        }

        internal static void UpdateForPlayer(Player player)
        {
            if (player == null || !player.IsYourPlayer) return;
            var mgr = BtrDrivableManager.Active;
            var vehicle = mgr != null ? mgr.Vehicle : null;
            if (vehicle == null) return;

            if (player.BtrState != EPlayerBtrState.Outside)
            {
                return;
            }

            // Distance gate: skip the extra interaction raycast while the player is far from the vehicle.
            try
            {
                if ((player.Position - vehicle.transform.position).sqrMagnitude > 2500f)
                {
                    if (vehicle.OwnsSide(player.BtrInteractionSide))
                    {
                        player.BtrInteractionSide = null;
                        RaisePossibleInteractionsChanged(player);
                    }
                    return;
                }
            }
            catch { }

            BTRSide hitSide = null;
            try
            {
                GameObject interactive = GameWorld.FindInteractable(player.InteractionRay, out _);
                if (interactive != null)
                {
                    var s = interactive.GetComponentInParent<BTRSide>();
                    if (s != null && vehicle.OwnsSide(s) && s.DistanceCheck(player.Position))
                        hitSide = s;
                }
            }
            catch (Exception e) { BtrDrivablePlugin.LogOnce("btr-raycast", e); }

            if (hitSide != null)
            {
                if (player.BtrInteractionSide != hitSide)
                {
                    player.BtrInteractionSide = hitSide;
                    RaisePossibleInteractionsChanged(player);
                }
            }
            else if (vehicle.OwnsSide(player.BtrInteractionSide))
            {
                player.BtrInteractionSide = null;
                RaisePossibleInteractionsChanged(player);
            }
        }
    }

    [HarmonyPatch(typeof(Player), nameof(Player.ExternalInteraction))]
    internal static class PlayerExternalInteractionPatch
    {
        [HarmonyPostfix]
        private static void Postfix(Player __instance)
        {
            try { BtrInteractionBridge.UpdateForPlayer(__instance); }
            catch (Exception e) { BtrDrivablePlugin.LogOnce("ext-interaction", e); }
        }
    }

    [HarmonyPatch(typeof(InteractionContextHelper), nameof(InteractionContextHelper.GetAvailableActions),
        new[] { typeof(GamePlayerOwner), typeof(BTRSide) })]
    internal static class BtrSideActionsPatch
    {
        [HarmonyPostfix]
        private static void Postfix(GamePlayerOwner owner, BTRSide btr, ref AvailableInteractionState __result)
        {
            try
            {
                if (btr == null || owner == null) return;
                var player = owner.Player;
                if (player == null) return;

                var view = btr.GetComponentInParent<BTRView>();
                if (view == null) return;
                var vehicle = view.GetComponent<DrivableBtr>();
                if (vehicle == null) return;

                if (player.BtrState != EPlayerBtrState.Outside)
                {
                    __result = null;
                    return;
                }

                var state = new AvailableInteractionState();
                state.Actions.Add(new InteractionAction
                {
                    Name = "Btr/Interaction/GoIn",
                    Disabled = !vehicle.IsParked || vehicle.IsDestroyed,
                    Action = ((System.Action)(() => vehicle.BeginEnter(player)))
                });
                __result = state;
            }
            catch (Exception e) { BtrDrivablePlugin.LogOnce("btr-actions", e); }
        }
    }

    internal static class BtrSeatGuard
    {
        internal static bool IsSeated(Player p)
        {
            try
            {
                if (p == null || !p.IsYourPlayer) return false;
                var mgr = BtrDrivableManager.Active;
                var v = mgr != null ? mgr.Vehicle : null;
                return v != null && v.Mode == BtrMode.Occupied && ReferenceEquals(v.Occupant, p);
            }
            catch { return false; }
        }

        internal static bool IsProtectedPassenger(Player p)
        {
            try
            {
                if (p == null) return false;
                if (IsSeated(p)) return true;
                var mgr = BtrDrivableManager.Active;
                var v = mgr != null ? mgr.Vehicle : null;
                return v != null && v.IsBoardedCompanion(p);
            }
            catch { return false; }
        }

        internal static bool IsOwnBtrWeapon(Item item)
        {
            try
            {
                if (item == null) return false;
                var mgr = BtrDrivableManager.Active;
                var v = mgr != null ? mgr.Vehicle : null;
                return v != null && v.IsOwnBtrWeapon(item);
            }
            catch { return false; }
        }

        internal static bool IsOwnBtrWeaponHit(Player p, DamageInfo damageInfo)
        {
            if (p == null || !p.IsYourPlayer) return false;
            return IsOwnBtrWeapon(damageInfo.Weapon);
        }
    }

    [HarmonyPatch(typeof(Player), nameof(Player.ApplyShot))]
    internal static class BtrSeatApplyShotPatch
    {
        private static bool Prefix(Player __instance, DamageInfo damageInfo, ref PlayerHitInfo __result)
        {
            if (BtrSeatGuard.IsOwnBtrWeaponHit(__instance, damageInfo))
            {
                __result = null;
                return false;
            }
            if (!BtrSeatGuard.IsProtectedPassenger(__instance)) return true;
            try
            {
                if (BtrSeatGuard.IsSeated(__instance) && (damageInfo.DamageType == EDamageType.Landmine ||
                    damageInfo.DamageType == EDamageType.Explosion ||
                    damageInfo.DamageType == EDamageType.ThermobaricExplosion))
                {
                    var mgr = BtrDrivableManager.Active;
                    var vehicle = mgr != null ? mgr.Vehicle : null;
                    if (vehicle != null) vehicle.OnSeatedExplosionDamage(damageInfo.Damage);
                }
            }
            catch (Exception e) { BtrDrivablePlugin.LogOnce("seat-explosion-shot", e); }
            __result = null;
            return false;
        }
    }

    [HarmonyPatch(typeof(Player), nameof(Player.ApplyExplosionDamageToArmor))]
    internal static class BtrSeatApplyExplosionArmorPatch
    {
        private static bool Prefix(Player __instance)
        {
            return !BtrSeatGuard.IsProtectedPassenger(__instance);
        }
    }

    [HarmonyPatch(typeof(ExplosionSharedMethods), nameof(ExplosionSharedMethods.Explosion))]
    internal static class BtrHullExplosionPatch
    {
        [HarmonyPostfix]
        private static void Postfix(IExplosiveItem grenadeItem, Vector3 explosionPosition, int playerRaidIDWhoThrew)
        {
            try
            {
                if (grenadeItem == null) return;
                var mgr = BtrDrivableManager.Active;
                var vehicle = mgr != null ? mgr.Vehicle : null;
                if (vehicle != null) vehicle.OnWorldExplosion(explosionPosition, grenadeItem, playerRaidIDWhoThrew);
            }
            catch (Exception e) { BtrDrivablePlugin.LogOnce("hull-explosion", e); }
        }
    }

    [HarmonyPatch(typeof(Player), nameof(Player.ShotReactions))]
    internal static class BtrSeatShotReactionsPatch
    {
        private static bool Prefix(Player __instance)
        {
            return !BtrSeatGuard.IsProtectedPassenger(__instance);
        }
    }

    [HarmonyPatch(typeof(Player), nameof(Player.ApplyDamageInfo))]
    internal static class BtrSeatApplyDamageInfoPatch
    {
        private static bool Prefix(Player __instance, DamageInfo damageInfo)
        {
            if (BtrSeatGuard.IsOwnBtrWeaponHit(__instance, damageInfo)) return false;
            return !BtrSeatGuard.IsProtectedPassenger(__instance);
        }
    }

    [HarmonyPatch(typeof(Player), nameof(Player.ReceiveDamage))]
    internal static class BtrSeatReceiveDamagePatch
    {
        private static bool Prefix(Player __instance)
        {
            return !BtrSeatGuard.IsProtectedPassenger(__instance);
        }
    }

    [HarmonyPatch(typeof(ActiveHealthController), nameof(ActiveHealthController.DoContusion))]
    internal static class BtrSeatDoContusionPatch
    {
        private static bool Prefix(ActiveHealthController __instance)
        {
            try { return __instance == null || !BtrSeatGuard.IsProtectedPassenger(__instance.Player); }
            catch { return true; }
        }
    }

    [HarmonyPatch(typeof(BallisticCollider), nameof(BallisticCollider.ApplyHit))]
    internal static class BtrHullBallisticPatch
    {
        [HarmonyPostfix]
        private static void Postfix(BallisticCollider __instance, DamageInfo damageInfo)
        {
            try
            {
                if (__instance == null || damageInfo.Damage <= 0f) return;
                var vehicle = __instance.GetComponentInParent<DrivableBtr>();
                if (vehicle == null) return;
                if (vehicle.IsOwnBtrWeapon(damageInfo.Weapon)) return;
                vehicle.ApplyBallisticDamage(damageInfo.Damage, damageInfo.PenetrationPower);
            }
            catch (Exception e) { BtrDrivablePlugin.LogOnce("hull-ballistic", e); }
        }
    }

    [HarmonyPatch(typeof(PlayerCameraController), nameof(PlayerCameraController.LateUpdate))]
    internal static class BtrCameraLateUpdatePatch
    {
        [HarmonyPostfix]
        private static void Postfix(PlayerCameraController __instance)
        {
            try { DrivableBtr.ApplyChaseCameraLateUpdate(__instance); }
            catch (Exception e) { BtrDrivablePlugin.LogOnce("camera-late-patch", e); }
        }
    }

    [HarmonyPatch(typeof(RenderStackLateUpdate), nameof(RenderStackLateUpdate.ManualLateUpdate))]
    internal static class BtrRenderStackLateUpdatePatch
    {
        [HarmonyPrefix]
        private static void Prefix()
        {
            try { DrivableBtr.ApplyChaseCameraHook("renderstack"); }
            catch (Exception e) { BtrDrivablePlugin.LogOnce("camera-renderstack-patch", e); }
        }
    }
    [HarmonyPatch(typeof(PlayerCameraController), nameof(PlayerCameraController.Update))]
    internal static class BtrCameraUpdatePatch
    {
        [HarmonyPostfix]
        private static void Postfix(PlayerCameraController __instance)
        {
            try { DrivableBtr.ApplyChaseCameraLateUpdate(__instance); }
            catch (Exception e) { BtrDrivablePlugin.LogOnce("camera-update-patch", e); }
        }
    }
    [HarmonyPatch(typeof(InventoryScreen), "Show", new[] { typeof(InventoryScreen.InventoryScreenController) })]
    internal static class BtrInventoryGarageTabPatch
    {
        [HarmonyPostfix]
        private static void Postfix(InventoryScreen __instance, object[] __args)
        {
            try
            {
                object controller = __args != null && __args.Length > 0 ? __args[0] : null;
                BtrGarage.EnsureInventoryTab(__instance, controller);
            }
            catch (Exception e) { BtrDrivablePlugin.LogOnce("garage-tab-patch", e); }
        }
    }

    [HarmonyPatch(typeof(InventoryScreen), nameof(InventoryScreen.Close))]
    internal static class BtrInventoryGarageClosePatch
    {
        [HarmonyPostfix]
        private static void Postfix()
        {
            try { BtrGarage.HideInventoryTab(); BtrGarage.CloseIfOpen(); }
            catch (Exception e) { BtrDrivablePlugin.LogOnce("garage-close-patch", e); }
        }
    }
    [HarmonyPatch(typeof(InventoryController), nameof(InventoryController.IsAtBindablePlace))]
    internal static class BtrCartridgeBindBlockPatch
    {
        [HarmonyPostfix]
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(Item item, ref bool __result)
        {
            if (!__result || item == null) return;
            try
            {
                var cfg = BtrDrivablePlugin.Cfg;
                if (cfg == null) return;
                if (string.Equals(item.TemplateId.ToString(), cfg.CartridgeTemplateId.Value, StringComparison.OrdinalIgnoreCase))
                    __result = false;
            }
            catch { }
        }
    }
}
