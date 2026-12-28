using System;
using System.Collections.Generic;
using CombatExtended;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace SEAFHD2.CE
{
    // CE 17's ProjectileCE.ExposeData still evaluates the default destination
    // during LoadingVars, before restoring GravityPerWidth in PostLoadInit.
    // Keep r2's ballistic and flame save keys. Lite owns these projectile defs
    // outright, so there is no need to patch launches or mark shared CE ammo.
    [HarmonyPatch(typeof(ProjectileCE), nameof(ProjectileCE.ExposeData))]
    internal static class BallisticNativeDestinationPersistence
    {
        private static readonly HashSet<string> Bullets = new HashSet<string>(StringComparer.Ordinal)
        {
            "SEAFHD2_Projectile_12_5x100_FMJ", "SEAFHD2_Projectile_12_5x100_AP",
            "SEAFHD2_Projectile_12_5x100_HP", "SEAFHD2_Projectile_12_5x100_FMJI",
            "SEAFHD2_Projectile_12_5x100_API",
            "SEAFHD2_Projectile_20mm_autocannon_AP", "SEAFHD2_Projectile_20mm_autocannon_AP_I",
            "SEAFHD2_Projectile_20mm_autocannon_AP_HE", "SEAFHD2_Projectile_20mm_autocannon_Sabot",
            "SEAFHD2_Projectile_9x20_FMJ", "SEAFHD2_Projectile_9x20_AP", "SEAFHD2_Projectile_9x20_HP", "SEAFHD2_Projectile_9x20_FMJI", "SEAFHD2_Projectile_9x20_API", "SEAFHD2_Projectile_9x70_FMJ", "SEAFHD2_Projectile_9x70_AP", "SEAFHD2_Projectile_9x70_HP", "SEAFHD2_Projectile_9x70_FMJI", "SEAFHD2_Projectile_9x70_API", "SEAFHD2_Projectile_12x25_FMJ", "SEAFHD2_Projectile_12x25_AP", "SEAFHD2_Projectile_12x25_HP", "SEAFHD2_Projectile_12x25_FMJI", "SEAFHD2_Projectile_12x25_API", "SEAFHD2_Projectile_13x40_FMJ", "SEAFHD2_Projectile_13x40_AP", "SEAFHD2_Projectile_13x40_HP", "SEAFHD2_Projectile_13x40_FMJI", "SEAFHD2_Projectile_13x40_API", "SEAFHD2_Projectile_9x30_caseless_FMJ", "SEAFHD2_Projectile_9x30_caseless_AP", "SEAFHD2_Projectile_9x30_caseless_HP", "SEAFHD2_Projectile_9x30_caseless_FMJI", "SEAFHD2_Projectile_9x30_caseless_API", "SEAFHD2_Projectile_15x100_jet_FMJ", "SEAFHD2_Projectile_15x100_jet_AP", "SEAFHD2_Projectile_15x100_jet_HP", "SEAFHD2_Projectile_15x100_jet_FMJI", "SEAFHD2_Projectile_15x100_jet_API", "SEAFHD2_Projectile_15x100_jet_APHE", "SEAFHD2_Projectile_15x100_jet_HE", "SEAFHD2_Projectile_Converted_AR_23C_Shot", "SEAFHD2_Projectile_Converted_SG_225IE_Shot", "SEAFHD2_Projectile_12Gauge_Flechette",
            "SEAFHD2_Projectile_55x50_FMJ", "SEAFHD2_Projectile_55x50_AP",
            "SEAFHD2_Projectile_55x50_HP", "SEAFHD2_Projectile_55x50_FMJI",
            "SEAFHD2_Projectile_55x50_API", "SEAFHD2_Projectile_55x50_Subsonic",
            "SEAFHD2_Projectile_8x60_FMJ", "SEAFHD2_Projectile_8x60_AP",
            "SEAFHD2_Projectile_8x60_HP", "SEAFHD2_Projectile_8x60_FMJI",
            "SEAFHD2_Projectile_8x60_API", "SEAFHD2_Projectile_8x60_HVFMJ",
            "SEAFHD2_Projectile_8x60_Subsonic",
            // In r2 these use the separate registered-gun observer. Only
            // Lite's own concrete, ordinary BulletCE definitions qualify.
            "SEAFHD2_Projectile_40mm_HEAT", "SEAFHD2_Projectile_85mm_recoilless_CAN",
            "SEAFHD2_Projectile_85mm_recoilless_HEAT", "SEAFHD2_Projectile_85mm_recoilless_HEDP",
            "SEAFHD2_Projectile_EAT_17_HEAT"
        };

        private static bool Finite(Vector2 value) => float.IsFinite(value.x) && float.IsFinite(value.y);

        private static void Postfix(ProjectileCE __instance)
        {
            if (Scribe.mode != LoadSaveMode.Saving && Scribe.mode != LoadSaveMode.LoadingVars
                && Scribe.mode != LoadSaveMode.PostLoadInit) return;
            ProjectileCE p = __instance;
            string key;
            if (p.GetType() == typeof(BulletCE) && Bullets.Contains(p.def?.defName))
                key = "SEAFHD2_ballisticNativeDestination";
            else if (p.def?.defName == "SEAFHD2_Projectile_FLAM_40_Fuel"
                && p.GetType() == typeof(ProjectileCE_Explosive) && p.TryGetComp<CompFlamePathIgnition>() != null)
                key = "SEAFHD2_pathNativeDestination";
            else return;

            if (p.def.projectile is not ProjectilePropertiesCE props || props.isInstant
                || p.TrajectoryWorker?.GetType() != typeof(LerpedTrajectoryWorker)) return;
            if (Scribe.mode != LoadSaveMode.PostLoadInit)
            {
                // Preserve CE's value on older saves that have no additional key.
                Scribe_Values.Look(ref p.Destination, key, p.Destination, true);
                return;
            }

            // Repair a missing/nonfinite legacy endpoint only after CE restores
            // gravity. Never replace a finite destination or a custom trajectory.
            if (Finite(p.Destination) || !Finite(p.origin) || !float.IsFinite(p.GravityPerWidth)
                || p.GravityPerWidth <= 0 || !float.IsFinite(p.shotHeight) || p.shotHeight < 0
                || !float.IsFinite(p.shotSpeed) || p.shotSpeed <= 0
                || !float.IsFinite(p.shotAngle) || !float.IsFinite(p.shotRotation)) return;
            float distance = p.TrajectoryWorker.DistanceTraveled(p.shotHeight, p.shotSpeed, p.shotAngle, p.GravityPerWidth);
            if (!float.IsFinite(distance) || distance <= 0) return;
            Vector2 restored = p.origin + Vector2.up.RotatedBy(p.shotRotation) * distance;
            if (Finite(restored)) p.Destination = restored;
        }
    }
}
