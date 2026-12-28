#if LITE_CE
using System.Reflection;
using CombatExtended;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace SEAFHD2.CE
{
    internal static class NativeFire
    {
        private static readonly AccessTools.FieldRef<Verb_ThermalCE, LocalTargetInfo> Intent =
            AccessTools.FieldRefAccess<Verb_ThermalCE, LocalTargetInfo>("orderIntent");
        private static readonly AccessTools.FieldRef<Verb_ThermalCE, LocalTargetInfo> Session =
            AccessTools.FieldRefAccess<Verb_ThermalCE, LocalTargetInfo>("sessionTarget");

        public static bool Accepts(Verb v) => (v?.GetType() == typeof(Verb_ShootCE) &&
            v.EquipmentSource?.TryGetComp<CompAmmoUser>()?.HasMagazine == true) ||
            (v is Verb_ThermalCE && v.EquipmentSource?.def.defName == "SEAFHD2_Weapon_LAS_16_Gun");

        public static bool Ready(Verb v, Pawn p)
        {
            if (v is Verb_ThermalCE) return true;
            CompAmmoUser mag = v.EquipmentSource.TryGetComp<CompAmmoUser>();
            if (mag.CurMagCount > 0 && mag.CanBeFiredNow) return true;
            if (mag.CurMagCount == 0) mag.TryStartReload();
            return false;
        }

        internal static bool ArmShot(Verb v, Pawn mark, ref int remaining)
        {
            if (v is Verb_ThermalCE sickle)
            {
                if (Intent(sickle) != v.CurrentTarget || Session(sickle) != v.CurrentTarget) return false;
                // One authorized rebind. The Sickle's existing thermal controller
                // retains sole authority over reservation, commitment and burnout.
                Intent(sickle) = mark;
                Session(sickle) = mark;
                return true;
            }
            var mag = v.EquipmentSource.TryGetComp<CompAmmoUser>();
            if (mag == null || mag.CurMagCount < 1 || !mag.CanBeFiredNow) return false;
            remaining = mag.CurMagCount;
            return true;
        }

        public static float BaseCone(Verb v) =>
            v.EquipmentSource.GetStatValue(CE_StatDefOf.ShotSpread) *
                (((Verb_ShootCE)v).Projectile?.projectile is ProjectilePropertiesCE pp ? pp.spreadMult : 1f);

        public static bool Line(Pawn p, Verb v, LocalTargetInfo target) =>
            ((Verb_ShootCE)v).TryFindCEShootLineFromTo(p.Position, target, out _);
    }

    // Keep CE's fire-mode list, ordinary single/burst selection and aim mode intact.
    // Explicitly cycling the native fire selector puts this weapon back in native mode.
    [HarmonyPatch(typeof(CompFireModes), nameof(CompFireModes.ToggleFireMode))]
    internal static class ContinuousNativeSelector
    {
        static void Prefix(CompFireModes __instance) =>
            __instance.parent.TryGetComp<CompContinuousFire>()?.Select(false);
    }

    [HarmonyPatch(typeof(Verb_LaunchProjectileCE), "Retarget")]
    internal static class ContinuousRetarget
    {
        static bool Prefix(Verb_LaunchProjectileCE __instance, ref bool __result, ref LocalTargetInfo ___lastTarget,
            ref IntVec3 ___lastTargetPos, ref bool ___doRetarget, ref bool ___shootingAtDowned)
        {
            var d = JobDriver_ContinuousFire.Owner(__instance);
            if (d?.InShot != true) return true;
            ___lastTarget = __instance.CurrentTarget;
            ___lastTargetPos = ___lastTarget.Cell;
            ___doRetarget = ___shootingAtDowned = false;
            // A true return would abort the Sickle's pre-reservation safety check.
            // The separate lock getter releases the cached shot angle instead.
            __result = false;
            return false;
        }
    }

    [HarmonyPatch(typeof(Verb_LaunchProjectileCE), "get_LockRotationAndAngle")]
    internal static class ContinuousLock
    {
        static void Postfix(Verb_LaunchProjectileCE __instance, ref bool __result)
        {
            if (__result && JobDriver_ContinuousFire.Owner(__instance) is { InShot: true, Unlock: true }) __result = false;
        }
    }

    [HarmonyPatch(typeof(Verb_LaunchProjectileCE), "KeepBurstOnNoShootLine")]
    internal static class ContinuousObstruction
    {
        static bool Prefix(Verb_LaunchProjectileCE __instance, ref bool __result)
        {
            if (JobDriver_ContinuousFire.Owner(__instance)?.InShot != true) return true;
            __result = false;
            return false;
        }
    }

    [HarmonyPatch(typeof(Verb_ShootCE), "get_AimAngle")]
    internal static class ContinuousCasingPose
    {
        static void Postfix(Verb_ShootCE __instance, ref float __result)
        {
            if (JobDriver_ContinuousFire.Owner(__instance) is { InShot: true } d) __result = d.Yaw;
        }
    }

    [HarmonyPatch]
    internal static class ContinuousShift
    {
        static MethodBase TargetMethod() => AccessTools.Method(typeof(Verb_LaunchProjectileCE), "ShiftTarget",
            new[] {typeof(ShiftVecReport), typeof(Vector3), typeof(float).MakeByRefType(), typeof(bool), typeof(bool)});

        static void Prefix(Verb_LaunchProjectileCE __instance, ShiftVecReport report, ref Vector3 v,
            bool calculateMechanicalOnly, int ___numShotsFired, ref float ___estimatedTargDist, out float? __state)
        {
            __state = null;
            var d = JobDriver_ContinuousFire.Owner(__instance);
            if (d?.InShot != true) return;
            if (!calculateMechanicalOnly)
            {
                if (d.Turning)
                {
                    Vector3 source = __instance.caster.TrueCenter();
                    Vector3 aim = source + FireSector.Direction(d.Yaw) * (v - source).Yto0().magnitude;
                    v = new Vector3(aim.x, v.y, aim.z);
                }
                // CE normally estimates distance once on shot zero. Renew it on a
                // range change without resetting the native recoil accumulator.
                if (d.NewRange && ___numShotsFired > 0)
                {
                    ___estimatedTargDist = report.GetRandDist();
                    d.NewRange = false;
                }
            }
            __state = report.spreadDegrees;
            report.spreadDegrees += d.Spread;
        }

        // One report can be reused by all pellets in a shell, even on a failed cast.
        static void Finalizer(ShiftVecReport report, float? __state)
        {
            if (__state.HasValue) report.spreadDegrees = __state.Value;
        }
    }
}
#endif
