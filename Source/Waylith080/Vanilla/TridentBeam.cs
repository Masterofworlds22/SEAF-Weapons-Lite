using RimWorld;
using UnityEngine;
using Verse;

namespace SEAFHD2.CE
{
    public sealed class TridentBeamCE : EnergyBeamCE
    {
        // One native cast owns the shot sound and heat reservation. The first
        // ray follows the verb's aim roll. The other five sample its spread.
        public override void Launch(Thing launcher, Vector3 origin, LocalTargetInfo usedTarget,
            LocalTargetInfo intendedTarget, ProjectileHitFlags hitFlags, bool preventFriendlyFire = false,
            Thing equipment = null, ThingDef targetCoverDef = null)
        {
            Map map = Map;
            IntVec3 spawn = Position;
            Vector3 aim = usedTarget.CenterVector3;
            Vector3 line = (aim - origin).Yto0();
            IntVec3 cell = usedTarget.Cell;
            for (int i = 0; i < 6; i++)
            {
                LocalTargetInfo target = usedTarget;
                if (i > 0)
                {
                    Vector3 spread = Quaternion.AngleAxis(Rand.Range(-3.5f, 3.5f), Vector3.up) * line;
                    IntVec3 offset = (origin + spread).ToIntVec3();
                    if (offset != cell || !usedTarget.IsValid || usedTarget.ThingDestroyed)
                        target = offset.InBounds(map) ? offset : cell;
                }
                var beam = i == 0 ? this : (TridentBeamCE)GenSpawn.Spawn(def, spawn, map);
                beam.Trace(launcher, origin, target, intendedTarget, hitFlags, preventFriendlyFire, equipment, targetCoverDef);
            }
        }
        private void Trace(Thing shooter, Vector3 start, LocalTargetInfo target, LocalTargetInfo intended,
            ProjectileHitFlags flags, bool friendly, Thing gun, ThingDef cover)
            => base.Launch(shooter, start, target, intended, flags, friendly, gun, cover);

        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            Map?.GetComponent<TridentFlashMap>()?.Add(origin, hitThing?.TrueCenter() ?? ExactPosition, equipment);
            base.Impact(hitThing, blockedByShield);
        }
    }
}
