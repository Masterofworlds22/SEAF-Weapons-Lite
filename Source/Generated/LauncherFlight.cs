using UnityEngine;
using Verse;
#if LITE_CE
using NativeShell = CombatExtended.ProjectileCE_Explosive;
#else
using NativeShell = SEAFHD2.CE.Projectile_BallisticExplosive;
#endif

namespace SEAFHD2.CE
{
    // GL-21 ammunition has a shallower rise than a hand throw. Keep the
    // existing projectile, airburst and arc-shell workers as the simulation.
    public sealed class Projectile_LauncherShell : NativeShell
    {
        private LauncherFlight flight;
#if LITE_CE
        public override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            flight.Render(this);
#else
        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            flight.Render(this, equipment, origin, destination, ExactPosition, intendedTarget, landed, FlightTicks);
#endif
            Comps_PostDraw();
        }
    }

#if LITE_CE
    public sealed class Projectile_LauncherHEAT : CombatExtended.BulletCE
    {
        private LauncherFlight flight;
        public override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            flight.Render(this);
            Comps_PostDraw();
        }
    }

    public sealed class Projectile_LauncherBurst : CombatExtended.ProjectileCE_Bursting
    {
        private LauncherFlight flight;
        public override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            flight.Render(this);
            Comps_PostDraw();
        }
    }

    public sealed partial class Projectile_SharedArcShellCE
    {
        private LauncherFlight shellVisual;
        public override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            shellVisual.Render(this);
            Comps_PostDraw();
        }
    }
#endif

    internal struct LauncherFlight
    {
        private OrdnanceBore departure;
        private float range;

#if LITE_CE
        internal void Render(CombatExtended.ProjectileCE shot)
        {
            Render(shot, shot.equipment, new Vector3(shot.origin.x, 0, shot.origin.y),
                   new Vector3(shot.Destination.x, 0, shot.Destination.y), shot.ExactPosition,
                   shot.intendedTarget, shot.landed, shot.FlightTicks);
        }
#endif

        internal void Render(Thing shot, Thing gun, Vector3 origin, Vector3 destination, Vector3 ground,
                             LocalTargetInfo target, bool landed, int ticks)
        {
            if (range <= 0)
            {
                range = Projectile_HandGrenade.Range(new Vector2(origin.x, origin.z),
                    new Vector2(destination.x, destination.z), target);
                departure = new OrdnanceBore(ticks <= 2 ? gun : null, origin, (destination-origin).Yto0().normalized, shot.Map, target);
                departure.Resolve(shot.Map, Ordnance.HalfShell);
            }
            float t = landed ? 1 : Mathf.Clamp01((ground - origin).Yto0().magnitude / range);
            float rise = Mathf.Min(.72f, range * .07f);
            Vector3 position = landed ? ground : departure.Point(ground);
            Vector3 foot=position;
            position.y = shot.def.Altitude;
            position.z += 4f * t * (1 - t) * rise;
            Vector3 heading = (destination - origin).Yto0().normalized;
            heading.z += 4f * (1 - 2f * t) * rise / range;
            heading = departure.Direction(ground, heading);
            if (PilotFx.Visible(shot.Map,position) && MuzzlePose.Drawing(shot.Map))
                PilotArt.LauncherRound(shot,position,heading.normalized,foot,position.z-foot.z);
        }
    }
}
