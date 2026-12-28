using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace SEAFHD2.CE
{
    // The default profile is the original Scorcher. The Punisher Plasma
    // supplies the larger bolt and shorter trail from its r2 presentation.
    public sealed class PlasmaFlightStyle : DefModExtension
    {
        public float bodyLength = .36f, bodyWidth = .22f, bodyHaloAlpha = .16f;
        public Color bodyColor = new Color(.12f, .48f, 1, .95f);
        public float trailLength = 1.1f, trailWidth = .075f;
        public int trailTicks = 6;
        public Color trailColor = new Color(.12f, .48f, 1, .42f);
        public int impactTicks = 14;
        public Color impactColor = new Color(.22f, .65f, 1, .75f);
        public float impactCloudFraction = 1, impactCoreFraction = .25f;
        public float impactCloudAlpha = .20f, impactRingAlpha = 1;
    }

    // Both backends keep their native projectile, collision and direct hit. Only
    // the separate radial payload and the short-lived visual history are shared.
    public sealed partial class Projectile_PlasmaCE
    {
        private static readonly PlasmaFlightStyle Scorcher = new PlasmaFlightStyle();
        private PlasmaFlightStyle Style => def.GetModExtension<PlasmaFlightStyle>() ?? Scorcher;
        private bool impactCommitted;
        private int radialApplications;
        private PlasmaPresentationMapComponent.Trail trail;
        public int RadialApplications => radialApplications;
        public bool RadialCommitted => radialApplications != 0;

        private PlasmaPresentationMapComponent.Trail Track()
        {
            if (trail == null)
                trail = Map.GetComponent<PlasmaPresentationMapComponent>().NewTrail(Style, restoredVisual ? null : equipment, VisualPoint(), intendedTarget);
            return trail;
        }

        private void SampleFlight(bool beforeMove)
        {
            if (!Spawned || impactCommitted || landed) return;
            Track().Sample(VisualPoint(), GenTicks.TicksGame - (beforeMove ? 1 : 0));
        }

        private void DrawFlight(Vector3 motion)
        {
            if (!Spawned || impactCommitted || landed) return;
            var shot = Track();
            shot.Head = VisualPoint();
            shot.Motion = motion.Yto0();
            shot.Frame = Time.frameCount;
            if (shot.Points.Count == 0) shot.Sample(shot.Head, GenTicks.TicksGame);
        }

        private void CommitImpact(Thing hitThing, bool shielded)
        {
            if (impactCommitted) return;
            impactCommitted = true;
            Map map = Map;
            Vector3 center = ExactPosition, display = center.WithY(DrawPos.y);
            Thing source = launcher;
            trail?.Sample(display, GenTicks.TicksGame);
            if (trail != null) trail.Finished = true;
            PlasmaRadialExtension p = def.GetModExtension<PlasmaRadialExtension>();
            // A radial-only impact must still pass its original contact to the
            // radial worker. Suppress only the native bullet's direct injury.
            NativeImpact(p?.applyDirect == false ? null : hitThing, shielded);
            if (shielded || map == null || p?.damageDef == null || p.outerRadius <= 0 || p.damage <= 0
                || !FlightPreviewDrawing.Finite(center) || !center.ToIntVec3().InBounds(map)) return;
            // The projectile has zero native explosion radius. A single call
            // handles the direct victim and any neighbors, deduplicated by Thing.
            ApplyRadial(map, center, source, p, hitThing);
            ++radialApplications;
            map.GetComponent<PlasmaPresentationMapComponent>().RecordImpact(display, p.outerRadius, Style, Lobbed);
        }

        partial void ExposeNativeFlight();
        public override void ExposeData()
        {
            base.ExposeData();
            ExposeNativeFlight();
            Scribe_Values.Look(ref impactCommitted, "SEAFHD2_plasmaImpactCommitted");
            Scribe_Values.Look(ref radialApplications, "SEAFHD2_plasmaRadialApplications");
            if (Scribe.mode == LoadSaveMode.LoadingVars) { trail = null; restoredVisual = true; }
        }
    }

    public sealed partial class PlasmaPresentationMapComponent : MapComponent
    {
        private readonly List<Trail> trails = new List<Trail>();
        private readonly List<Flash> impacts = new List<Flash>();
        public int BodyDrawCount { get; private set; }
        public int TrailDrawCount { get; private set; }
        public int ImpactDrawCount { get; private set; }
        public int TotalRecordedImpacts { get; private set; }
        public PlasmaPresentationMapComponent(Map map) : base(map) { }

        internal sealed class Trail
        {
            internal readonly PlasmaFlightStyle Style;
            internal SickleDeparture Departure;
            internal Vector3 Head, Motion;
            internal int Frame = -1;
            internal bool Finished;
            internal readonly List<(Vector3 Position, int Tick)> Points;
            internal Trail(PlasmaFlightStyle style)
            {
                Style = style;
                Points = new List<(Vector3, int)>(style.trailTicks + 1);
            }
            internal void Sample(Vector3 position, int tick)
            {
                if (!FlightPreviewDrawing.Finite(position)) return;
                int last = Points.Count - 1;
                if (last >= 0 && Points[last].Tick == tick) Points[last] = (position, tick);
                else
                {
                    if (Points.Count > Style.trailTicks) Points.RemoveAt(0);
                    Points.Add((position, tick));
                }
            }
        }

        private struct Flash
        {
            internal PlasmaFlightStyle Style;
            internal Vector3 Position;
            internal float Radius;
            internal int Tick, Lifetime;
        }

        internal Trail NewTrail(PlasmaFlightStyle style, Thing weapon, Vector3 origin, LocalTargetInfo target)
        {
            if (trails.Count >= 64) trails.RemoveAt(0);
            var trail = new Trail(style) { Departure = new SickleDeparture(weapon, origin, target) };
            trails.Add(trail);
            return trail;
        }

        internal void RecordImpact(Vector3 position, float radius, PlasmaFlightStyle style, bool lobbed)
        {
            if (!FlightPreviewDrawing.Finite(position)) return;
            if (impacts.Count >= 32) impacts.RemoveAt(0);
            impacts.Add(new Flash { Style = style, Lifetime = lobbed ? Mathf.Min(style.impactTicks,10) : style.impactTicks, Position = position, Radius = radius, Tick = GenTicks.TicksGame });
            ++TotalRecordedImpacts;
        }

        public override void MapComponentTick()
        {
            int tick = GenTicks.TicksGame;
            for (int i = trails.Count - 1; i >= 0; --i)
            {
                var points = trails[i].Points;
                if (points.Count == 0 || tick - points[points.Count - 1].Tick >= trails[i].Style.trailTicks) trails.RemoveAt(i);
            }
            for (int i = impacts.Count - 1; i >= 0; --i)
                if (tick - impacts[i].Tick >= impacts[i].Lifetime) impacts.RemoveAt(i);
        }

        private void Clear() { trails.Clear(); impacts.Clear(); }
        public override void MapRemoved() { Clear(); base.MapRemoved(); }
        public override void ExposeData() { if (Scribe.mode == LoadSaveMode.LoadingVars) Clear(); }
    }
}
