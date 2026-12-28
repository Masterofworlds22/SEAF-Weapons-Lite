using CombatExtended;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace SEAFHD2.CE
{
    public sealed partial class Projectile_PlasmaCE : BulletCE
    {
        internal bool ShieldAbsorbed;

        public override void Tick()
        {
            SampleFlight(true);
            base.Tick();
            SampleFlight(false);
        }

        public override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            Vector3 motion = (ExactPosition - LastPos).Yto0();
            DrawFlight(motion.sqrMagnitude < .000001f ? velocity : motion);
        }

        public override void InterceptProjectile(object interceptor, Vector3 impactPosition, bool destroyCompletely = false)
        {
            ShieldAbsorbed = true;
            base.InterceptProjectile(interceptor, impactPosition, destroyCompletely);
        }

        public override void Impact(Thing hitThing) => CommitImpact(hitThing, ShieldAbsorbed);
        private void NativeImpact(Thing hitThing, bool shielded) => base.Impact(hitThing);
        private void ApplyRadial(Map map, Vector3 center, Thing source, PlasmaRadialExtension p, Thing hitThing)
        {
            FullEnergyRadial.Apply(map, center, source, def, new FullEnergyPacket
            {
                radialDamage = p.damage, innerRadius = p.innerRadius, outerRadius = p.outerRadius,
                innerAP = p.innerAP, outerAP = p.outerAP
            }, hitThing);
        }

        partial void ExposeNativeFlight()
        {
            Scribe_Values.Look(ref ShieldAbsorbed, "SEAFHD2_plasmaShieldAbsorbed");
            // CE 17 calculates its default endpoint before restoring gravity.
            // Keep the exact native lerped endpoint even when equal to its default.
            if (TrajectoryWorker?.GetType() == typeof(LerpedTrajectoryWorker)
                && (Scribe.mode == LoadSaveMode.Saving || Scribe.mode == LoadSaveMode.LoadingVars))
                Scribe_Values.Look(ref Destination, "SEAFHD2_plasmaNativeDestination", Destination, true);
        }
    }

    // CE can route a native shield interception through Impact(null), which
    // is otherwise also how a normal ground hit arrives.
    [HarmonyPatch(typeof(ProjectileCE), "CheckIntercept")]
    internal static class ScorcherPlasmaShieldObservation
    {
        private static void Postfix(ProjectileCE __instance, bool __result)
        {
            if (__result && __instance is Projectile_PlasmaCE plasma) plasma.ShieldAbsorbed = true;
        }
    }

    internal static class PlasmaShapes
    {
        internal static Mesh Quad => FlightPreviewDrawing.Quad;
        internal static Mesh Ring => FlightPreviewDrawing.Ring;
        internal static Mesh Disc => FlightPreviewDrawing.Disc;
    }
}
