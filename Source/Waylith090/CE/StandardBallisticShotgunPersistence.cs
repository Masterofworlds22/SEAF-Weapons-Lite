using System.Runtime.CompilerServices;
using CombatExtended;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace SEAFHD2.CE
{
    // Stock CE shells are shared. A matching Lite shotgun launch or the exact
    // persisted owner must identify this shot before Lite can restore it.
    [HarmonyPatch(typeof(ProjectileCE), nameof(ProjectileCE.ExposeData))]
    internal static class StandardBallisticShotgunPersistence
    {
        private static bool Owns(ThingDef gun, ProjectileCE shot) => gun?.defName switch
        {
            "SEAFHD2_Weapon_SG_8_Gun" or "SEAFHD2_Weapon_SG_8S_Gun"
                => shot.def.defName.StartsWith("Bullet_10Gauge_", System.StringComparison.Ordinal),
            "SEAFHD2_Weapon_SG_225_Gun" or "SEAFHD2_Weapon_SG_225SP_Gun"
                => shot.def.defName.StartsWith("Bullet_12Gauge_", System.StringComparison.Ordinal),
            "SEAFHD2_Weapon_M90A_Gun"
                => shot.def.defName.StartsWith("Bullet_8Gauge_", System.StringComparison.Ordinal),
            _ => false
        };
        private sealed class Flight
        {
            internal string Projectile;
            internal Vector2 Endpoint;
        }
        private static readonly ConditionalWeakTable<ProjectileCE, Flight> shots = new();

        private static bool Eligible(ProjectileCE p) => p.GetType() == typeof(BulletCE)
            && p.def?.defName is "Bullet_10Gauge_Buck" or "Bullet_10Gauge_Slug"
                or "Bullet_10Gauge_Beanbag" or "Bullet_10Gauge_ElectroSlug"
                or "Bullet_12Gauge_Buck" or "Bullet_12Gauge_Slug"
                or "Bullet_12Gauge_Beanbag" or "Bullet_12Gauge_ElectroSlug"
                or "Bullet_8Gauge_Buck" or "Bullet_8Gauge_Slug"
                or "Bullet_8Gauge_ElectroSlug" or "Bullet_8Gauge_Flechette"
            && p.def.projectile is ProjectilePropertiesCE props && !props.isInstant;

        private static bool Finite(Vector2 v) => float.IsFinite(v.x) && float.IsFinite(v.y);

        internal static void Launched(ProjectileCE p, Thing equipment)
        {
            if (!Eligible(p)) return;
            shots.Remove(p);
            if (Owns(equipment?.def, p) && p.equipment == equipment && p.equipmentDef == equipment.def)
                shots.Add(p, new Flight { Projectile = p.def.defName });
        }

        private static void Postfix(ProjectileCE __instance)
        {
            ProjectileCE p = __instance;
            if (!Eligible(p)) return;
            if (Scribe.mode == LoadSaveMode.LoadingVars)
            {
                // Wait for cross-references before applying any saved values.
                shots.Remove(p);
                // Preserve the original SG-8 key so existing Lite saves still load.
                string projectile = null;
                Scribe_Values.Look(ref projectile, "SEAFHD2_sg8Projectile", null);
                if (projectile != p.def.defName) return;
                var loaded = new Flight { Projectile = projectile, Endpoint = new Vector2(float.NaN, float.NaN) };
                Scribe_Values.Look(ref loaded.Endpoint, "SEAFHD2_stockShotgunNativeDestination", loaded.Endpoint);
                shots.Add(p, loaded);
                return;
            }
            if (Scribe.mode != LoadSaveMode.Saving && Scribe.mode != LoadSaveMode.PostLoadInit) return;
            if (p.equipment != null && !Owns(p.equipment.def, p)
                || p.equipmentDef != null && !Owns(p.equipmentDef, p)) return;
            bool marked = shots.TryGetValue(p, out Flight shot) && shot.Projectile == p.def.defName;
            if (!marked && !Owns(p.equipment?.def, p) && !Owns(p.equipmentDef, p)) return;
            if (p.TrajectoryWorker?.GetType() != typeof(LerpedTrajectoryWorker)) return;
            if (Scribe.mode == LoadSaveMode.Saving)
            {
                if (!Finite(p.Destination)) return;
                string projectile = p.def.defName;
                Scribe_Values.Look(ref projectile, "SEAFHD2_sg8Projectile", null, true);
                Scribe_Values.Look(ref p.Destination, "SEAFHD2_stockShotgunNativeDestination", p.Destination, true);
                return;
            }
            if (marked && Finite(shot.Endpoint))
            {
                p.Destination = shot.Endpoint;
                return;
            }
            // Legacy saves only qualify with independently resolved Lite shotgun ownership.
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

    // CE 17's longer overload delegates to this common launch method.
    [HarmonyPatch(typeof(ProjectileCE), nameof(ProjectileCE.Launch),
        new[] { typeof(Thing), typeof(Vector2), typeof(Thing) })]
    internal static class StandardBallisticShotgunLaunch
    {
        private static void Postfix(ProjectileCE __instance, Thing __2)
            => StandardBallisticShotgunPersistence.Launched(__instance, __2);
    }
}
