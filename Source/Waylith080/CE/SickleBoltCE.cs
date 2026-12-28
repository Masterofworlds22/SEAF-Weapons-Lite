using CombatExtended;
using UnityEngine;
using Verse;

namespace SEAFHD2.CE
{
    public sealed partial class Projectile_SickleBolt : BulletCE
    {
        public override void Tick()
        {
            BeginStep();
            base.Tick();
            EndStep();
        }

        public override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            Vector3 motion = (ExactPosition - LastPos).Yto0();
            DrawBolt(motion.sqrMagnitude < .000001f ? velocity : motion);
        }

        public override void Impact(Thing hitThing)
        {
            RecordContact();
            base.Impact(hitThing);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            // CE 17 can evaluate the endpoint before restoring its gravity on
            // load. Preserve this native value as for the Scorcher projectile.
            if (TrajectoryWorker?.GetType() == typeof(LerpedTrajectoryWorker)
                && (Scribe.mode == LoadSaveMode.Saving || Scribe.mode == LoadSaveMode.LoadingVars))
                Scribe_Values.Look(ref Destination, "SEAFHD2_sickleNativeDestination", Destination, true);
        }
    }
}
