using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace SEAFHD2.CE
{
    public sealed class CompProperties_LaserGuidance : CompProperties
    { public CompProperties_LaserGuidance() { compClass = typeof(CompLaserGuidance); } }

    public sealed class CompLaserGuidance : ThingComp
    {
        public bool Enabled = true;
        public LocalTargetInfo DesignationTarget = LocalTargetInfo.Invalid;
        public bool TryGetTarget(Pawn pawn, out LocalTargetInfo target)
        {
            target = DesignationTarget;
            if (!Enabled || pawn == null || !pawn.Spawned || pawn.Dead || pawn.Downed
                || pawn.equipment?.Primary != parent || !target.IsValid || target.ThingDestroyed
                || !target.Cell.InBounds(pawn.Map) || target.HasThing && target.Thing.Map != pawn.Map) return false;
            if (pawn.Position.AnyGas(pawn.Map, GasType.BlindSmoke) || target.Cell.AnyGas(pawn.Map, GasType.BlindSmoke)) return false;
            CellRect end = target.HasThing ? target.Thing.OccupiedRect() : CellRect.SingleCell(target.Cell);
            return GenSight.LineOfSight(pawn.Position, target.Cell, pawn.Map, pawn.OccupiedRect(), end,
                cell => !cell.AnyGas(pawn.Map, GasType.BlindSmoke));
        }
        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref Enabled, "seafLaserGuidance", true);
            Scribe_TargetInfo.Look(ref DesignationTarget, "seafLaserDesignation");
        }
        public override IEnumerable<Gizmo> CompGetGizmosExtra()
        {
            Pawn pawn = (parent.ParentHolder as Pawn_EquipmentTracker)?.pawn;
            if (pawn?.IsColonistPlayerControlled != true || pawn.equipment?.Primary != parent) yield break;
            yield return new Command_Toggle
            {
                defaultLabel = "Laser guidance",
                defaultDesc = "Steer launched missiles toward the designation while the launcher is held with clear sight. Disabled guidance leaves them on their current course.",
                icon = TexCommand.Attack, isActive = () => Enabled, toggleAction = () => Enabled = !Enabled
            };
            yield return new Command_Action
            {
                defaultLabel = "Guide missiles", icon = TexCommand.Attack,
                defaultDesc = "Change the laser designation for in-flight missiles. Requires clear sight from this launcher’s wielder.",
                action = () => Find.Targeter.BeginTargeting(new TargetingParameters
                { canTargetLocations = true, canTargetPawns = true, canTargetBuildings = true }, target => DesignationTarget = target)
            };
        }
    }

    public sealed class MissileGuidanceProperties : DefModExtension
    {
        public bool laserGuided = true;
        public float turnRateDegreesPerTick = 8f;
        public int lifetimeTicks = 420;
    }

    /// <summary>Native Projectile.TickInterval still owns swept interception,
    /// shields, out-of-bounds expiry and the single native explosive impact.
    /// ExactPosition supplies a steered segment without moving native origin:
    /// native interception-distance checks must continue to use the launch point.</summary>
    public sealed partial class Projectile_GuidedMissileVanilla : Projectile_SealedExplosive
    {
        private Vector3 segmentStart, heading;
        private int segmentStartTicks, age;
        private bool initialized, committed;
        private static readonly MissileGuidanceProperties DefaultGuidance = new MissileGuidanceProperties();
        public MissileGuidanceProperties Guidance => def.GetModExtension<MissileGuidanceProperties>() ?? DefaultGuidance;
        public override int UpdateRateTicks => 1;
        public int FlightAge => age;
        public Vector3 FlightHeading => heading;
        public bool LastTickSteered { get; private set; }
        public override Vector3 ExactPosition => !initialized ? base.ExactPosition
            : segmentStart + heading * ((segmentStartTicks - ticksToImpact) * def.projectile.SpeedTilesPerTick);
        public override Quaternion ExactRotation => initialized && heading.sqrMagnitude > .00001f
            ? Quaternion.LookRotation(heading) : base.ExactRotation;
        public override void Launch(Thing launcher, Vector3 origin, LocalTargetInfo usedTarget,
            LocalTargetInfo intendedTarget, ProjectileHitFlags hitFlags, bool preventFriendlyFire = false,
            Thing equipment = null, ThingDef targetCoverDef = null)
        {
            base.Launch(launcher, origin, usedTarget, intendedTarget, hitFlags, preventFriendlyFire, equipment, targetCoverDef);
            if (Destroyed) return;
            segmentStart = origin.Yto0() + Vector3.up * def.Altitude;
            heading = (destination - origin).Yto0().normalized;
            if (heading.sqrMagnitude < .001f) heading = Vector3.forward;
            segmentStartTicks = ticksToImpact;
            initialized = true;
        }
        public bool TryGuidanceTarget(out LocalTargetInfo target)
        {
            target = intendedTarget;
            if (Guidance.laserGuided)
            {
                CompLaserGuidance guide = SealedWeapon?.TryGetComp<CompLaserGuidance>();
                if (guide == null || !guide.TryGetTarget(launcher as Pawn, out target)) return false;
            }
            return target.IsValid && !target.ThingDestroyed && target.Cell.InBounds(Map)
                && (!target.HasThing || target.Thing.Spawned && target.Thing.Map == Map);
        }
        protected override void TickInterval(int delta)
        {
            if (Destroyed || committed) return;
            age += delta;
            if (age > Math.Max(1, Guidance.lifetimeTicks)) { Impact(null); return; }
            Vector3 current = ExactPosition;
            LastTickSteered = TryGuidanceTarget(out LocalTargetInfo target);
            if (LastTickSteered)
            {
                Vector3 desired = (target.Cell.ToVector3Shifted() - current).Yto0();
                if (desired.sqrMagnitude > .0001f)
                {
                    heading = Vector3.RotateTowards(heading, desired.normalized,
                        Mathf.Clamp(Guidance.turnRateDegreesPerTick, 0, 45) * Mathf.Deg2Rad * delta, 0).normalized;
                    ticksToImpact = Math.Max(1, Mathf.CeilToInt(desired.magnitude / Math.Max(.001f, def.projectile.SpeedTilesPerTick)));
                    intendedTarget = target;
                    usedTarget = target;
                }
            }
            segmentStart = current;
            segmentStartTicks = Math.Max(1, ticksToImpact);
            destination = current + heading * (segmentStartTicks * def.projectile.SpeedTilesPerTick);
            // Original origin is deliberately unchanged. The base method sees
            // one actual traveled segment and retains native wall interception.
            base.TickInterval(delta);
            SampleExhaust();
        }
        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            if (committed || Destroyed) return;
            committed = true;
            base.Impact(hitThing, blockedByShield);
        }
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref segmentStart, "seafMissileSegmentStart");
            Scribe_Values.Look(ref heading, "seafMissileHeading");
            Scribe_Values.Look(ref segmentStartTicks, "seafMissileSegmentTicks");
            Scribe_Values.Look(ref age, "seafMissileAge");
            Scribe_Values.Look(ref initialized, "seafMissileInitialized");
            Scribe_Values.Look(ref committed, "seafMissileImpactCommitted");
        }
    }
}
