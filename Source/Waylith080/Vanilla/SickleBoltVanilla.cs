using RimWorld;
using UnityEngine;
using Verse;

namespace SEAFHD2.CE
{
    public sealed partial class Projectile_SickleBolt : Bullet
    {
        public override int UpdateRateTicks => 1;

        public override void Launch(Thing launcher, Vector3 origin, LocalTargetInfo usedTarget, LocalTargetInfo intendedTarget,
            ProjectileHitFlags hitFlags, bool preventFriendlyFire = false, Thing equipment = null, ThingDef targetCoverDef = null)
        {
            base.Launch(launcher, origin, usedTarget, intendedTarget, hitFlags, preventFriendlyFire, equipment, targetCoverDef);
            // The thermal verb books heat only for a successful native launch.
            EnergyEmissionObservation.Launched(equipment);
        }

        protected override void TickInterval(int delta)
        {
            BeginStep();
            base.TickInterval(delta);
            EndStep();
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false) => DrawBolt(destination - origin);

        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            RecordContact();
            base.Impact(hitThing, blockedByShield);
        }
    }
}
