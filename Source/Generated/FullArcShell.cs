using System;
using System.Collections.Generic;
using System.Linq;
using CombatExtended;
using UnityEngine;
using Verse;

namespace SEAFHD2.CE
{
    /// <summary>One paid grenade event: roots first, then breadth-first physical
    /// chains. Search proposes endpoints; only CE collision chooses a contact.</summary>
    public sealed partial class Projectile_SharedArcShellCE : Projectile_BoundedOrdnanceCE
    {
        private long controlSerial;
        public override void Launch(Thing source, Vector2 origin, Thing weapon = null)
        {
            base.Launch(source, origin, weapon);
            controlSerial = FullControl.NextSerial();
            FullControl.RegisterEventProjectile(controlSerial, this);
        }
        public override void Impact(Thing hitThing)
        {
            if (Destroyed) return;
            if (!flight.CommitImpact(Armed)) { ExpireInert(); return; }
            FullControl.OpenEvent(controlSerial);
            try
            {
                Map map = Map;
                Vector3 center = ExactPosition;
                center.y = Math.Max(.30f, center.y);
                global::SEAFHD2.CE.Ordnance.Arc(this,map,center);
                Thing source = launcher ?? this;
                var contacts = new HashSet<int>();
                var reserved = new HashSet<int>();
                List<Pawn> roots = Candidates(map, center, center, 4, contacts, reserved).Take(3).ToList();
                foreach (Pawn root in roots) reserved.Add(root.thingIDNumber);
                var branches = new List<Vector3>();
                foreach (Pawn root in roots)
                {
                    if (contacts.Count >= 6) break;
                    if (contacts.Contains(root.thingIDNumber)) continue;
                    Projectile_SharedArcTraceCE trace = Trace(map, center, root, 0, source, contacts);
                    if (trace.ActualPawn != null && !trace.ShieldStopped) branches.Add(trace.ContactPosition);
                }
                for (int hop = 1; hop <= 2 && contacts.Count < 6 && branches.Count > 0; ++hop)
                {
                    var next = new List<Vector3>();
                    foreach (Vector3 branch in branches)
                    {
                        if (contacts.Count >= 6) break;
                        Pawn target = Candidates(map, branch, center, 3, contacts, reserved).FirstOrDefault();
                        if (target == null) continue;
                        reserved.Add(target.thingIDNumber);
                        Projectile_SharedArcTraceCE trace = Trace(map, branch, target, hop, source, contacts);
                        if (trace.ActualPawn != null && !trace.ShieldStopped) next.Add(trace.ContactPosition);
                    }
                    branches = next;
                }
                // The casing has no direct injury, HE, EMP, fragments or fire.
                // Its finite blue-white discharge is drawn by the actual rays.
                if (!Destroyed) Destroy(DestroyMode.Vanish);
            }
            finally
            {
                FullControl.CompleteEvent(controlSerial);
                FullControl.EndEventProjectile(controlSerial, thingIDNumber);
            }
        }
        private Projectile_SharedArcTraceCE Trace(Map map, Vector3 start, Pawn target, int hop,
            Thing source, HashSet<int> contacts)
        {
            var trace = (Projectile_SharedArcTraceCE)ThingMaker.MakeThing(
                DefDatabase<ThingDef>.GetNamed("SEAFHD2_Projectile_SharedArcTrace"));
            GenSpawn.Spawn(trace, start.ToIntVec3(), map);
            trace.Resolve(source, equipment, target, start, hop, controlSerial, contacts);
            return trace;
        }
        private static IEnumerable<Pawn> Candidates(Map map, Vector3 start, Vector3 center, float radius,
            HashSet<int> contacts, HashSet<int> reserved)
            => GenRadial.RadialDistinctThingsAround(start.ToIntVec3(), map, radius + 1, true).OfType<Pawn>()
                .Where(p => !p.Dead && !p.Downed && p.Spawned && !contacts.Contains(p.thingIDNumber)
                    && !reserved.Contains(p.thingIDNumber)
                    && (p.DrawPos - start).Yto0().sqrMagnitude <= radius * radius
                    && (p.DrawPos - center).Yto0().sqrMagnitude <= 49
                    && GenSight.LineOfSight(start.ToIntVec3(), p.Position, map, true))
                .OrderBy(p => (p.DrawPos - start).Yto0().sqrMagnitude).ThenBy(p => p.thingIDNumber);
        protected override void ExpireInert()
        {
            FullControl.EndEventProjectile(controlSerial, thingIDNumber);
            base.ExpireInert();
        }
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref controlSerial, "fullArcEventSerial");
        }
    }

    /// <summary>Immediate, finite native CE sweep. Unlike RayCast this runs native
    /// interceptor callbacks, cover/roof bounds and moving-pawn collision. The
    /// immutable flash is registered only after the actual contact is resolved.</summary>
    public sealed class Projectile_SharedArcTraceCE : BulletCE
    {
        private HashSet<int> previousContacts;
        private float packetDamage;
        private long serial;
        private bool resolved;
        public Pawn ActualPawn { get; private set; }
        public Thing ActualContact { get; private set; }
        public bool ShieldStopped { get; private set; }
        public Vector3 ContactPosition { get; private set; }
        public override float DamageAmount { get => packetDamage; set => packetDamage = value; }
        public override float PenetrationAmount => 24;
        public void Resolve(Thing source, Thing weapon, Pawn intended, Vector3 start, int hop,
            long eventSerial, HashSet<int> contacts)
        {
            if (resolved || Destroyed) return;
            resolved = true;
            previousContacts = contacts;
            serial = eventSerial;
            packetDamage = 24 * Mathf.Pow(.75f, hop);
            intendedTarget = intended;
            minCollisionDistance = 0;
            canTargetSelf = true;
            Vector3 end = intended.DrawPos;
            CollisionVertical bounds = new CollisionVertical(intended);
            end.y = (bounds.Min + bounds.Max) * .5f;
            Vector3 delta = end - start;
            // End within the intended body, not an infinite continuation through it.
            float yaw = new Vector2(delta.x, delta.z).ToAngle();
            Launch(source, new Vector2(start.x, start.z), Mathf.Atan2(delta.y, delta.MagnitudeHorizontal()),
                yaw, start.y, 720, weapon);
            Map capturedMap = Map;
            LastPos = start;
            ExactPosition = end;
            ticksToImpact = 0;
            ++FlightTicks; // invalidate the cached native shot line
            bool collision = CheckForCollisionBetween();
            ContactPosition = ExactPosition;
            ArcTraceSegment flash = capturedMap.GetComponent<ArcTraceMapComponent>()?.Register(start, ContactPosition, hop, weapon);
            if (flash != null) { flash.Contact = ActualContact; flash.ContactResolved = collision; }
            if (!Destroyed) Destroy(DestroyMode.Vanish);
        }
        protected override bool CanCollideWith(Thing thing, out float distance)
        {
            if (thing is Pawn && previousContacts?.Contains(thing.thingIDNumber) == true)
            { distance = 0; return false; }
            if (!base.CanCollideWith(thing, out distance)) return false;
            // CE can return a negative entry distance when a trace starts at a
            // contacted wall face. Never relocate that contact behind this ray.
            if (distance >= 0) return true;
            Bounds bounds = CE_Utility.GetBoundsFor(thing);
            return FullArcForwardContact.Resolve(distance, LastPos, ExactPosition,
                bounds.min, bounds.max, out distance);
        }
        public override void Impact(Thing hitThing)
        {
            if (Destroyed) return;
            ActualContact = hitThing;
            if (hitThing is Pawn pawn)
            {
                if (previousContacts.Count >= 6 || !previousContacts.Add(pawn.thingIDNumber))
                { Destroy(DestroyMode.Vanish); return; }
                ActualPawn = pawn;
                using (PrimaryInjuryObservation observation = FullControl.BeginPrimaryObservation(
                    pawn, DamageDef, def, serial, launcher, 1, 1, thingIDNumber))
                {
                    base.Impact(pawn);
                    ShieldStopped = observation.ShieldAbsorbed;
                }
            }
            // Buildings/terrain block the arc but have no designed injury packet.
            else Destroy(DestroyMode.Vanish);
        }
        public override void Tick() { if (!Destroyed) Destroy(DestroyMode.Vanish); }
        public override void DrawAt(Vector3 drawLoc, bool flip = false) { }
    }
    // CPU_ARC_FORWARD_CONTACT_BEGIN
    internal static class FullArcForwardContact
    {
        // One ten-thousandth of a cell tolerates native float surface rounding.
        // This is an intersection test tolerance, never an origin displacement.
        internal const float SurfaceTolerance = .0001f;
        private static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
        private static bool Finite(Vector3 v) => Finite(v.x) && Finite(v.y) && Finite(v.z);
        internal static bool Resolve(float nativeDistance, Vector3 start, Vector3 end,
            Vector3 minimum, Vector3 maximum, out float distance)
        {
            distance = nativeDistance;
            if (!Finite(nativeDistance)) return false;
            if (nativeDistance >= 0) return true;
            if (!Finite(start) || !Finite(end) || !Finite(minimum) || !Finite(maximum)
                || minimum.x > maximum.x || minimum.y > maximum.y || minimum.z > maximum.z) return false;
            float e = SurfaceTolerance;
            bool insideOrSurface = start.x >= minimum.x - e && start.x <= maximum.x + e
                && start.y >= minimum.y - e && start.y <= maximum.y + e
                && start.z >= minimum.z - e && start.z <= maximum.z + e;
            // A negative intersection for a wholly behind-origin object cannot
            // become a forward collision merely because the endpoint is nearby.
            if (!insideOrSurface) return false;
            bool outward = (Math.Abs(start.x - minimum.x) <= e && end.x < start.x)
                || (Math.Abs(start.x - maximum.x) <= e && end.x > start.x)
                || (Math.Abs(start.y - minimum.y) <= e && end.y < start.y)
                || (Math.Abs(start.y - maximum.y) <= e && end.y > start.y)
                || (Math.Abs(start.z - minimum.z) <= e && end.z < start.z)
                || (Math.Abs(start.z - maximum.z) <= e && end.z > start.z);
            if (outward) return false;
            // A genuinely interior, inward-facing or tangent origin still meets
            // a solid at its current location; do not tunnel through its far side.
            distance = 0;
            return true;
        }
    }
}
