using System;
using System.Collections.Generic;
using CombatExtended;
using RimWorld;
using SEAFHD2.Core;
using UnityEngine;
using Verse;

namespace SEAFHD2.CE
{

    public class MissileGuidanceProperties : DefModExtension
    {
        public bool laserGuided;
        public float topAttackHeight;
        public float turnRateDegreesPerTick = 8;
        public int lifetimeTicks = 420;
    }

    /// <summary>CE still owns collisions, direct armor resolution, fragments and one blast.</summary>
    public partial class Projectile_GuidedMissileCE : BulletCE
    {
        private bool impactCommitted;
        private int age;
        public MissileGuidanceProperties Guidance => def.GetModExtension<MissileGuidanceProperties>() ?? new MissileGuidanceProperties();
        public bool TryGuidanceTarget(out Vector3 destination)
        {
            destination = Vector3.zero;
            LocalTargetInfo target = intendedTarget;
            if (Guidance.laserGuided)
            {
                CompLaserGuidance guide = equipment?.TryGetComp<CompLaserGuidance>();
                if (guide == null || !guide.TryGetTarget(launcher as Pawn, out target)) return false;
            }
            if (!target.IsValid || target.ThingDestroyed ||
                (target.HasThing && (!target.Thing.Spawned || target.Thing.Map != Map))) return false;
            destination = target.HasThing ? target.Thing.DrawPos : target.Cell.ToVector3Shifted();
            float remaining = (destination - ExactPosition).MagnitudeHorizontal();
            // Rise outside terminal range, then descend on the target. Terrain remains collidable.
            float terminalDistance = Math.Max(8, Guidance.topAttackHeight * 3);
            destination.y = Guidance.topAttackHeight > 0 && remaining > terminalDistance
                ? Guidance.topAttackHeight : Math.Max(.25f, intendedTargetHeight);
            return true;
        }
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref impactCommitted, "seafMissileImpactCommitted");
            Scribe_Values.Look(ref age, "seafMissileAge");
        }
        public override void Tick()
        {
            if (Destroyed || impactCommitted) return;
            if (++age > Guidance.lifetimeTicks)
            {
                // Expiry detonates in place through the same sole impact owner.
                Impact(null);
                return;
            }
            base.Tick();
            SampleExhaust();
        }
        public override void Impact(Thing hitThing)
        {
            if (impactCommitted || Destroyed) return;
            impactCommitted = true;
            base.Impact(hitThing);
        }
    }

    /// <summary>Stateless shared worker; no per-missile data is stored on the cached worker.</summary>
    public class GuidedMissileTrajectoryWorker : BallisticsTrajectoryWorker
    {
        // CE's ballistic angle/range/time equations divide by gravity. These missiles
        // have powered, zero-gravity flight, so their launch metadata needs an explicit
        // straight-line contract. Actual steering, swept collisions and expiry still
        // happen on each native CE tick; this projection is not the missile's path.
        private const float ZeroGravityProjectionSeconds = 7f;
        public override bool GuidedProjectile => true;
        public override float ShotAngle(ProjectilePropertiesCE props, Vector3 source, Vector3 target, float? speed = null)
        {
            if (Math.Abs(props.GravityPerWidth) > .000001f) return base.ShotAngle(props, source, target, speed);
            return Mathf.Atan2(target.y - source.y, (target - source).MagnitudeHorizontal());
        }
        public override float GetFlightTime(float angle, float speed, float gravity, float height)
        {
            return Math.Abs(gravity) <= .000001f ? ZeroGravityProjectionSeconds : base.GetFlightTime(angle, speed, gravity, height);
        }
        public override float DistanceTraveled(float height, float speed, float angle, float gravity)
        {
            return Math.Abs(gravity) <= .000001f
                ? Math.Max(0, speed * Mathf.Cos(angle) * ZeroGravityProjectionSeconds)
                : base.DistanceTraveled(height, speed, angle, gravity);
        }
        public override bool CanReachPos(ProjectilePropertiesCE props, float speed, Vector3 source, Vector3 target, out int ticksToReach)
        {
            if (Math.Abs(props.GravityPerWidth) > .000001f) return base.CanReachPos(props, speed, source, target, out ticksToReach);
            if (speed <= 0) { ticksToReach = 0; return false; }
            float seconds = (target - source).magnitude / speed;
            ticksToReach = Mathf.CeilToInt(seconds * GenTicks.TicksPerRealSecond);
            return seconds <= ZeroGravityProjectionSeconds;
        }
        protected override void Accelerate(ProjectileCE projectile)
        {
            if (projectile is Projectile_GuidedMissileCE missile && missile.TryGuidanceTarget(out Vector3 target))
            {
                Vector3 desired = target - projectile.ExactPosition;
                float speed = Math.Max(.05f, projectile.velocity.magnitude);
                projectile.velocity = Vector3.RotateTowards(projectile.velocity, desired.normalized * speed,
                    Mathf.Deg2Rad * Math.Max(0, missile.Guidance.turnRateDegreesPerTick), 0);
            }
            // CE gravity and drag still apply. Authored guided rounds set gravity=0 and sensible drag.
            base.Accelerate(projectile);
        }
        public override IEnumerable<Vector3> PredictPositions(ProjectileCE projectile, int tickCount)
        {
            // CIWS prediction is a bounded straight extrapolation; steering is evaluated in real ticks.
            return base.PredictPositions(projectile, tickCount);
        }
    }
}
