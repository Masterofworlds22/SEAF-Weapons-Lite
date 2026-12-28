#if !LITE_CE
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace SEAFHD2.CE
{
    internal static class NativeFire
    {
        private static readonly AccessTools.FieldRef<Verb_ThermalCE, LocalTargetInfo> Intent =
            AccessTools.FieldRefAccess<Verb_ThermalCE, LocalTargetInfo>("intent");

        public static bool Accepts(Verb v) => v?.GetType() == typeof(Verb_Shoot) ||
            (v is Verb_ThermalCE && v.EquipmentSource?.def.defName == "SEAFHD2_Weapon_LAS_16_Gun");
        public static bool Ready(Verb v, Pawn p) => true;
        public static float BaseCone(Verb v) => 0f;
        public static bool Line(Pawn p, Verb v, LocalTargetInfo target) =>
            v.TryFindShootLineFromTo(p.Position, target, out _);

        internal static bool ArmShot(Verb v, Pawn mark, ref int remaining)
        {
            if (v is Verb_ThermalCE sickle)
            {
                // Keep the thermal owner, shot bound, cooldown and reservation untouched.
                if (Intent(sickle) != v.CurrentTarget) return false;
                Intent(sickle) = mark;
            }
            else remaining = 2;  // A single subsequent native tick, no giant saved burst or XP multiplier.
            return true;
        }
    }

    // Vanilla resolves accuracy and cover before Launch. Rotate that solution rather
    // than the pawn's aim roll, and change the used target when a round goes wide.
    // A destination-only adjustment can still make ImpactSomething hit a remote pawn.
    [HarmonyPatch(typeof(Projectile), nameof(Projectile.Launch), new[] {typeof(Thing), typeof(Vector3),
        typeof(LocalTargetInfo), typeof(LocalTargetInfo), typeof(ProjectileHitFlags), typeof(bool), typeof(Thing), typeof(ThingDef)})]
    internal static class ContinuousVanillaLaunch
    {
        [HarmonyPriority(Priority.First)]
        static void Postfix(Thing __0, Vector3 __1, LocalTargetInfo __3, Thing __6,
            ref Vector3 ___destination, ref LocalTargetInfo ___usedTarget, ref ProjectileHitFlags ___desiredHitFlags)
        {
            if (!(__0 is Pawn p) || !(p.jobs?.curDriver is JobDriver_ContinuousFire order)
                || !order.InShot || __6 == null || __6 != p.equipment.Primary
                || __3 != order.job.targetA || !___usedTarget.IsValid) return;
            // Rotate the native solution, including its 0.3-cell random offset.
            // Keeping the radius also preserves flight time and subcell motion.
            Vector3 delta = (___destination - __1).Yto0();
            float deviation = Mathf.DeltaAngle(order.Goal, order.Yaw) + Rand.InsideUnitCircle.x * order.Spread;
            Vector3 point = __1 + delta.magnitude * FireSector.Direction(delta.AngleFlat() + deviation);
            IntVec3 cell = point.ToIntVec3();
            if (!cell.InBounds(p.Map))
            {
                cell = cell.ClampInsideMap(p.Map);
                point = cell.ToVector3Shifted();
            }
            ___destination = new Vector3(point.x, ___destination.y, point.z);
            if (cell == ___usedTarget.Cell) return;
            ___usedTarget = cell;
            ___desiredHitFlags |= ProjectileHitFlags.NonTargetWorld;
        }
    }
}
#endif
