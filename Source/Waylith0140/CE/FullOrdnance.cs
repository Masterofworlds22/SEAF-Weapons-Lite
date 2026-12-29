using System;
using System.Collections.Generic;
using System.Linq;
using CombatExtended;
using RimWorld;
using SEAFHD2.Core;
using UnityEngine;
using Verse;

namespace SEAFHD2.CE
{
    public sealed class FullOrdnanceProperties : DefModExtension
    {
        public float armingDistance;
        public int minimumAgeTicks;
        public int lifetimeTicks = 180;
        public float maximumPathCells = 75;
        public float maximumHorizontalRange = 75;
        public bool directImpact;
        public bool poweredFlight;
        public float proximityRadius;
        public bool hostileTriggerOnly;
        public int scanIntervalTicks = 3;
        public int scanLimit = 16;
        public ThingDef childProjectile;
        public int childCount;
        public float childSpeed = 8;
        public float childMinVerticalDegrees = -60;
        public float childMaxVerticalDegrees = -15;
    }

    /// <summary>Native swept collision and one native blast, with saved finite
    /// arming/flight/terminal budgets. No source-equipment lookup after launch.</summary>
    public class Projectile_BoundedOrdnanceCE : BulletCE
    {
        protected readonly OrdnanceFlightState flight = new OrdnanceFlightState();
        protected Vector3 launchPoint;
        protected bool inheritedArmed;
        private float capturedRange;
        public FullOrdnanceProperties Ordnance => def.GetModExtension<FullOrdnanceProperties>() ?? new FullOrdnanceProperties();
        public OrdnanceFlightState FlightState => flight;
        // CE treats zero direct damage as a stopped ballistic round. A payload-only
        // shell needs this kinematic floor to reach its fuse; Impact never sends
        // that floor to a victim. Native explosive comps own all payload damage.
        public override float DamageAmount
        {
            get => Ordnance.directImpact ? base.DamageAmount : .01f;
            set => base.DamageAmount = value;
        }
        public bool Armed => OrdnanceFlightState.Armed(flight.Age, Ordnance.minimumAgeTicks,
            (ExactPosition - launchPoint).MagnitudeHorizontal(), Ordnance.armingDistance, inheritedArmed);
        public override void Launch(Thing shotLauncher, Vector2 shotOrigin, Thing shotEquipment = null)
        {
            base.Launch(shotLauncher, shotOrigin, shotEquipment);
            launchPoint = ExactPosition;
            flight.Begin(unchecked(thingIDNumber * 73856093 ^ GenTicks.TicksGame * 19349663));
            capturedRange = Math.Max(.1f, Ordnance.maximumHorizontalRange);
            float weaponRange = FullOrdnanceLaunchContext.Range > 0 ? FullOrdnanceLaunchContext.Range
                : shotEquipment?.def.Verbs?.FirstOrDefault()?.range ?? capturedRange;
            capturedRange = Math.Min(capturedRange, weaponRange > 0 ? weaponRange : capturedRange);
        }
        public void InheritArmed() { inheritedArmed = true; }
        public override void Tick()
        {
            if (Destroyed || !Spawned) return;
            if (!flight.Tick(Ordnance.lifetimeTicks)) { ExpireInert(); return; }
            base.Tick();
            if (Destroyed || !Spawned || flight.Terminal) return;
            if (ShouldTrigger()) Impact(null);
        }
        protected virtual bool ShouldTrigger()
        {
            FullOrdnanceProperties p = Ordnance;
            if (!Armed || p.proximityRadius <= 0 || flight.Age % Math.Max(1, p.scanIntervalTicks) != 0) return false;
            // Bounded local grid query, never a global enemy search or target-lookup hit.
            IEnumerable<Thing> nearby = GenRadial.RadialDistinctThingsAround(Position, Map, p.proximityRadius, true)
                .Where(t => t != launcher && !t.Destroyed && t.Spawned && !t.Position.Fogged(Map))
                .Where(t => t is Pawn pawn && !pawn.Dead && !pawn.Downed || t is Building_Turret)
                .OrderBy(t => (t.TrueCenter() - ExactPosition).Yto0().sqrMagnitude).ThenBy(t => t.thingIDNumber)
                .Take(Math.Max(1, Math.Min(32, p.scanLimit)));
            foreach (Thing target in nearby)
            {
                if (p.hostileTriggerOnly && !SmartTargeting.Eligible(target, launcher as Pawn, Map)) continue;
                if (GenSight.LineOfSight(Position, target.Position, Map, true)) return true;
            }
            return false;
        }
        protected virtual void ExpireInert()
        {
            flight.Terminal = true;
            if (!Destroyed) Destroy(DestroyMode.Vanish);
        }
        protected override bool CheckForCollisionBetween()
        {
            Vector3 step = ExactPosition - LastPos;
            float fraction = (float)flight.SafeFraction(step.magnitude, Ordnance.maximumPathCells);
            if (!FlightPreviewDrawing.Finite(ExactPosition) || !FlightPreviewDrawing.Finite(step) || fraction <= 0)
            { ExpireInert(); return true; }
            // Clip against the immutable launch-centered horizontal range before
            // native collision, so neither a high arc nor a fast tick can escape.
            Vector3 relative = (LastPos - launchPoint).Yto0();
            Vector3 horizontal = step.Yto0();
            float endDistance = (relative + horizontal * fraction).sqrMagnitude;
            bool boundary = fraction < 1;
            if (endDistance >= capturedRange * capturedRange)
            {
                float a = horizontal.sqrMagnitude;
                float b = 2 * Vector3.Dot(relative, horizontal);
                float c = relative.sqrMagnitude - capturedRange * capturedRange;
                float discriminant = b * b - 4 * a * c;
                if (a > .0000001f && discriminant >= 0)
                    fraction = Math.Min(fraction, Mathf.Clamp01((-b + Mathf.Sqrt(discriminant)) / (2 * a)));
                else fraction = 0;
                boundary = true;
            }
            if (fraction <= 0) { ExpireInert(); return true; }
            if (fraction < 1) ExactPosition = LastPos + step * fraction;
            if (ticksToImpact < 0) ticksToImpact = 0;
            bool collided;
                collided = base.CheckForCollisionBetween();
            flight.AddPath((ExactPosition - LastPos).magnitude);
            if (collided || Destroyed) return true;
            if (boundary || flight.Path >= Ordnance.maximumPathCells - .00001)
            { ExpireInert(); return true; }
            return false;
        }
        internal bool NativeMissileRoofEnabled => !ignoreRoof;
        internal bool TryNativeMissileRoofCollision(IntVec3 cell) => base.TryCollideWithRoof(cell);

        public override void Impact(Thing hitThing)
        {
            if (Destroyed) return;
            if (!flight.CommitImpact(Armed)) { ExpireInert(); return; }
            Map capturedMap = Map;
            Vector3 at = ExactPosition;
            Thing source = launcher;
            Thing sourceEquipment = equipment;
            // Payload-only rounds have no synthetic zero-damage victim hit.
            // Native comp explosion/fragment processing remains the sole owner.
            base.Impact(Ordnance.directImpact ? hitThing : null);
            SpawnChildren(capturedMap, at, source, sourceEquipment);
        }
        protected virtual void SpawnChildren(Map map, Vector3 at, Thing source, Thing sourceEquipment)
        {
            FullOrdnanceProperties p = Ordnance;
            if (map == null || p.childProjectile == null || p.childCount <= 0 || p.childCount > 64) return;
            var random = new System.Random(flight.Seed);
            // Consume deterministic random values for already-committed indices,
            // preserving a stable sequence if a future continuation resumes work.
            for (int i = 0; i < flight.ChildIndex; ++i) { random.NextDouble(); random.NextDouble(); }
            while (flight.ReserveChild(p.childCount, out int index))
            {
                float yaw = 360f * (index + (float)random.NextDouble()) / p.childCount;
                float vertical = Mathf.Lerp(p.childMinVerticalDegrees, p.childMaxVerticalDegrees, (float)random.NextDouble());
                if (!at.ToIntVec3().InBounds(map)) continue;
                var child = ThingMaker.MakeThing(p.childProjectile) as ProjectileCE;
                if (child == null) throw new InvalidOperationException("Child definition is not a native CE projectile: " + p.childProjectile);
                GenSpawn.Spawn(child, at.ToIntVec3(), map);
                child.canTargetSelf = true;
                child.intendedTarget = LocalTargetInfo.Invalid;
                child.Launch(source ?? this, new Vector2(at.x, at.z), vertical * Mathf.Deg2Rad, yaw,
                    Math.Max(.05f, at.y), p.childSpeed, sourceEquipment);
                if (child is Projectile_BoundedOrdnanceCE bounded) bounded.InheritArmed();
            }
        }
        public override void ExposeData()
        {
            base.ExposeData();
            // Avoid native's early-load default-destination calculation when its
            // gravity cache is not yet initialized (same fence as existing grenades).
            Vector2 destination = Destination;
            Scribe_Values.Look(ref destination, "fullOrdnanceDestination", new Vector2(launchPoint.x, launchPoint.z), true);
            if (Scribe.mode == LoadSaveMode.LoadingVars) Destination = destination;
            Scribe_Values.Look(ref launchPoint, "fullOrdnanceLaunchPoint");
            Scribe_Values.Look(ref capturedRange, "fullOrdnanceRange", 75f);
            Scribe_Values.Look(ref inheritedArmed, "fullOrdnanceInheritedArmed");
            Scribe_Values.Look(ref flight.Age, "fullOrdnanceAge");
            Scribe_Values.Look(ref flight.Path, "fullOrdnancePath");
            Scribe_Values.Look(ref flight.Launched, "fullOrdnanceLaunched");
            Scribe_Values.Look(ref flight.Terminal, "fullOrdnanceTerminal");
            Scribe_Values.Look(ref flight.PayloadCommitted, "fullOrdnancePayloadCommitted");
            Scribe_Values.Look(ref flight.ChildIndex, "fullOrdnanceChildIndex");
            Scribe_Values.Look(ref flight.Seed, "fullOrdnanceSeed");
        }
    }

    public sealed class Projectile_ProximityFlakCE : Projectile_BoundedOrdnanceCE
    {
        // Only true between the successful scan and the ensuing synchronous
        // detonation. A normal collision goes through base.Tick before the scan.
        internal bool ProximityBurst { get; private set; }
        protected override bool ShouldTrigger() => ProximityBurst = base.ShouldTrigger();
    }

    /// <summary>Stateless finite metadata for powered zero-gravity ordnance.</summary>
    public sealed class FullOrdnanceTrajectoryWorker : BallisticsTrajectoryWorker
    {
        public override float ShotAngle(ProjectilePropertiesCE props, Vector3 source, Vector3 target, float? speed = null)
            => Math.Abs(props.GravityPerWidth) < .000001f
                ? Mathf.Atan2(target.y - source.y, (target - source).MagnitudeHorizontal())
                : base.ShotAngle(props, source, target, speed);
        public override float GetFlightTime(float angle, float speed, float gravity, float height)
            => Math.Abs(gravity) < .000001f ? 3f : base.GetFlightTime(angle, speed, gravity, height);
        public override float DistanceTraveled(float height, float speed, float angle, float gravity)
            => Math.Abs(gravity) < .000001f ? Math.Max(0, speed * Mathf.Cos(angle) * 3) : base.DistanceTraveled(height, speed, angle, gravity);
        public override bool CanReachPos(ProjectilePropertiesCE props, float speed, Vector3 source, Vector3 target, out int ticksToReach)
        {
            if (Math.Abs(props.GravityPerWidth) >= .000001f) return base.CanReachPos(props, speed, source, target, out ticksToReach);
            float seconds = speed > 0 ? (target - source).magnitude / speed : float.PositiveInfinity;
            ticksToReach = float.IsInfinity(seconds) ? int.MaxValue : Mathf.CeilToInt(seconds * 60);
            return seconds <= 3;
        }
        protected override void Accelerate(ProjectileCE projectile) => AffectedByGravity(projectile);
    }
}
