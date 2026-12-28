using System;
using System.Collections.Generic;
using System.Linq;
using CombatExtended;
using HarmonyLib;
using RimWorld;
using SEAFHD2.Core;
using UnityEngine;
using Verse;
using Verse.AI;

namespace SEAFHD2.CE
{
    public static class SupportSight
    {
        public static bool Clear(Pawn pawn, LocalTargetInfo target)
        {
            if (pawn == null || !pawn.Spawned || !target.IsValid || !target.Cell.InBounds(pawn.Map)) return false;
            if (pawn.Position.AnyGas(pawn.Map, GasType.BlindSmoke) || target.Cell.AnyGas(pawn.Map, GasType.BlindSmoke)) return false;
            // The target's own wall/building must not count as an intervening obstruction.
            CellRect end = target.HasThing ? target.Thing.OccupiedRect() : CellRect.SingleCell(target.Cell);
            return GenSight.LineOfSight(pawn.Position, target.Cell, pawn.Map, pawn.OccupiedRect(), end,
                cell => !cell.AnyGas(pawn.Map, GasType.BlindSmoke));
        }
    }
    public class SupportWeaponProperties : DefModExtension
    {
        public int lockTicks = 90;
        public float minLockBodySize = 1.4f;
        public bool disposable;
    }

    public class CompProperties_LaserGuidance : CompProperties
    {
        public CompProperties_LaserGuidance() { compClass = typeof(CompLaserGuidance); }
    }
    public class CompLaserGuidance : ThingComp
    {
        public bool Enabled = true;
        public LocalTargetInfo DesignationTarget = LocalTargetInfo.Invalid;
        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref Enabled, "seafLaserGuidance", true);
            Scribe_TargetInfo.Look(ref DesignationTarget, "seafLaserDesignation");
        }
        public bool TryGetTarget(Pawn pawn, out LocalTargetInfo target)
        {
            target = DesignationTarget;
            if (!Enabled || pawn == null || !pawn.Spawned || pawn.Downed || pawn.equipment?.Primary != parent ||
                !target.IsValid || target.ThingDestroyed || !target.Cell.InBounds(pawn.Map)) return false;
            return SupportSight.Clear(pawn, target);
        }
        public override IEnumerable<Gizmo> CompGetGizmosExtra()
        {
            foreach (Gizmo gizmo in base.CompGetGizmosExtra()) yield return gizmo;
            Pawn pawn = (parent.ParentHolder as Pawn_EquipmentTracker)?.pawn;
            if (pawn == null || !pawn.IsColonistPlayerControlled) yield break;
            yield return new Command_Toggle
            {
                defaultLabel = "Laser guidance",
                defaultDesc = "Guide missiles toward the designated target while holding this launcher with clear sight. Switching weapons or disabling guidance leaves missiles on their current course.",
                icon = TexCommand.Attack,
                isActive = () => Enabled,
                toggleAction = () => Enabled = !Enabled
            };
            yield return new Command_Action
            {
                defaultLabel = "Guide missiles",
                defaultDesc = "Move the launcher's laser designation. In-flight Commando missiles turn toward this point while the wielder maintains sight.",
                icon = TexCommand.Attack,
                action = () => Find.Targeter.BeginTargeting(new TargetingParameters
                { canTargetLocations = true, canTargetPawns = true, canTargetBuildings = true },
                    target => DesignationTarget = target)
            };
        }
    }

    public class CompProperties_DisposableLauncher : CompProperties
    {
        public CompProperties_DisposableLauncher() { compClass = typeof(CompDisposableLauncher); }
    }
    /// <summary>Initialization/disposal only. CE CompAmmoUser owns the entire tube counter.</summary>
    public class CompDisposableLauncher : ThingComp
    {
        public override void PostPostMake()
        {
            base.PostPostMake();
            CompAmmoUser ammo = parent.TryGetComp<CompAmmoUser>();
            if (ammo != null) ammo.CurMagCount = ammo.MagSize;
        }
        public bool HasFlyingMissiles(Map map) => map != null &&
            map.listerThings.ThingsInGroup(ThingRequestGroup.Projectile).OfType<Projectile_GuidedMissileCE>()
                .Any(projectile => projectile.equipment == parent && !projectile.Destroyed);
        public void DisposeIfSpent(Pawn pawn)
        {
            if (parent.Destroyed || parent.TryGetComp<CompAmmoUser>()?.CurMagCount != 0 ||
                HasFlyingMissiles(pawn?.Map ?? parent.MapHeld)) return;
            bool wasEquipped = pawn?.equipment?.Primary == parent;
            parent.Destroy(DestroyMode.Vanish);
            CompInventory inventory = pawn?.TryGetComp<CompInventory>();
            inventory?.UpdateInventory();
            if (wasEquipped) inventory?.SwitchToNextViableWeapon();
        }
        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);
            // A dropped spent launcher cannot guide anything and is discarded immediately.
            if (parent.TryGetComp<CompAmmoUser>()?.CurMagCount == 0) parent.Destroy(DestroyMode.Vanish);
        }
        public override string CompInspectStringExtra() =>
            "Expendable launcher: " + (parent.TryGetComp<CompAmmoUser>()?.CurMagCount ?? 0) + " tubes remaining; cannot reload.";
    }
    [HarmonyPatch(typeof(Pawn_InventoryTracker), nameof(Pawn_InventoryTracker.InventoryTrackerTick))]
    public static class SpentLauncherInventoryTick
    {
        public static void Postfix(Pawn_InventoryTracker __instance)
        {
            Pawn pawn = __instance.pawn;
            if (!pawn.IsHashIntervalTick(60)) return;
            foreach (ThingWithComps item in __instance.innerContainer.OfType<ThingWithComps>().ToList())
                item.TryGetComp<CompDisposableLauncher>()?.DisposeIfSpent(pawn);
        }
    }
    [HarmonyPatch(typeof(CompInventory), nameof(CompInventory.TryFindViableWeapon))]
    public static class SpentLauncherEligibility
    {
        public static bool Eligible(ThingWithComps gun) => gun?.TryGetComp<CompDisposableLauncher>() == null ||
            gun.TryGetComp<CompAmmoUser>()?.CurMagCount > 0;
        public static void Postfix(CompInventory __instance, ref bool __result, ref ThingWithComps __0, bool __1,
            Func<ThingWithComps, CompAmmoUser, bool> __2)
        {
            Pawn pawn = __instance.parent as Pawn;
            if (!__result || pawn == null || Eligible(__0)) return;
            __0 = null;
            // Match CE's candidate restrictions while skipping both thermal and sealed-tube
            // unavailability. Never pass a rejecting predicate into CE's unsafe null expression.
            foreach (ThingWithComps gun in __instance.rangedWeaponList)
            {
                if (gun == null || gun.Destroyed || pawn.equipment == null || pawn.equipment.Primary == gun ||
                    (!__1 && gun.def.IsAOEWeapon()) || gun.def.IsIlluminationDevice() || !EquipmentUtility.CanEquip(gun, pawn)) continue;
                CompAmmoUser ammo = gun.TryGetComp<CompAmmoUser>();
                if (!Eligible(gun) || !TridentInventoryHooks.ThermalEligible(pawn, gun) ||
                    !(__2?.Invoke(gun, ammo) ?? true) || !(ammo == null || ammo.HasAndUsesAmmoOrMagazine)) continue;
                __0 = gun;
                break;
            }
            if (__0 == null)
                __0 = __instance.meleeWeaponList.FirstOrDefault(gun => gun != null && !gun.Destroyed &&
                    EquipmentUtility.CanEquip(gun, pawn) && (__2?.Invoke(gun, null) ?? true));
            __result = __0 != null;
        }
    }

    public class Verb_DisposableLauncherCE : Verb_ShootCE
    {
        public override bool TryCastShot()
        {
            CompLaserGuidance guide = EquipmentSource?.TryGetComp<CompLaserGuidance>();
            if (guide != null) guide.DesignationTarget = currentTarget;
            return base.TryCastShot();
        }
        public void SupportTick()
        {
            EquipmentSource?.TryGetComp<CompDisposableLauncher>()?.DisposeIfSpent(CasterPawn);
        }
    }
    [HarmonyPatch(typeof(Verb), nameof(Verb.VerbTick))]
    public static class SupportVerbTick
    {
        public static void Postfix(Verb __instance)
        {
            if (__instance is Verb_DisposableLauncherCE disposable) disposable.SupportTick();
        }
    }
    [HarmonyPatch(typeof(CompAmmoUser), nameof(CompAmmoUser.TryStartReload))]
    public static class DisposableReloadFence
    {
        public static bool Prefix(CompAmmoUser __instance) =>
            __instance.parent.TryGetComp<CompDisposableLauncher>() == null;
    }
    [HarmonyPatch(typeof(CompAmmoUser), nameof(CompAmmoUser.TryUnload), new Type[] { typeof(bool) })]
    public static class DisposableUnloadFence
    {
        public static bool Prefix(CompAmmoUser __instance, ref bool __result)
        {
            if (__instance.parent.TryGetComp<CompDisposableLauncher>() == null) return true;
            __result = false;
            return false;
        }
    }
}
