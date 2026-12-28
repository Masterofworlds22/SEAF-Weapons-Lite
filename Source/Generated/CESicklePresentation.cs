using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace SEAFHD2.CE
{
    // The donor's laser profile is independent of the Dominator's jet exhaust.
    public sealed class SickleBoltVisuals : DefModExtension
    {
        public string profile, impactStyle;
        public float bodyLength, bodyWidth, bodyHaloAlpha, trailLength, trailWidth;
        public float impactSize, impactGlowSize, impactGlowAlpha;
        public int trailTicks, impactTicks;
        public bool radialImpact;
        public Color bodyColor, trailColor, impactColor;
    }

    public sealed partial class Projectile_SickleBolt
    {
        private bool hasStart, contacted;
        private Vector3 stepStart;
        private SickleBoltMapComponent.Streak streak;
        private SickleBoltVisuals Visual => def.GetModExtension<SickleBoltVisuals>();

        private SickleBoltMapComponent.Streak Track()
        {
            if (streak == null)
                streak = Map.GetComponent<SickleBoltMapComponent>().NewStreak(Visual, equipment, DrawPos, intendedTarget);
            return streak;
        }

        private void BeginStep()
        {
            hasStart = Spawned && !contacted && !landed;
            if (hasStart) { stepStart = DrawPos; Track(); }
        }

        private void EndStep()
        {
            if (!hasStart || contacted || !Spawned) return;
            hasStart = false;
            Map.GetComponent<SickleBoltMapComponent>().Sample(streak, stepStart, DrawPos);
        }

        private void RecordContact()
        {
            if (contacted || !Spawned) return;
            contacted = true;
            var effects = Map.GetComponent<SickleBoltMapComponent>();
            Vector3 contact = DrawPos;
            if (hasStart) effects.Sample(streak, stepStart, contact);
            if (streak != null) streak.Finished = true;
            effects.Flash(Visual, contact, thingIDNumber);
        }

        private void DrawBolt(Vector3 motion)
        {
            if (!Spawned || contacted || landed) return;
            var shot = Track();
            shot.Head = DrawPos;
            shot.Motion = motion.Yto0();
            shot.Frame = Time.frameCount;
        }
    }

    // Only short-lived geometry is kept here. The native Bullet or BulletCE
    // handles all movement and contact. A flash never applies an area effect.
    public sealed class SickleBoltMapComponent : MapComponent
    {
        internal sealed class Streak
        {
            internal SickleBoltVisuals Visual;
            internal Vector3 Start, End, Head, Motion;
            internal int Tick, Frame = -1;
            internal bool Sampled, Finished;
            internal SickleDeparture Departure;
        }

        private struct Contact
        {
            internal SickleBoltVisuals Visual;
            internal Vector3 At;
            internal int Tick, Seed;
        }

        private readonly List<Streak> trails = new List<Streak>();
        private readonly List<Contact> impacts = new List<Contact>();
        public int TotalSamples { get; private set; }
        public int TotalRecordedImpacts { get; private set; }
        public int BodyDrawCount { get; private set; }
        public int TrailDrawCount { get; private set; }
        public int ImpactDrawCount { get; private set; }

        public SickleBoltMapComponent(Map map) : base(map) { }

        internal Streak NewStreak(SickleBoltVisuals visual, Thing weapon, Vector3 origin, LocalTargetInfo target)
        {
            if (trails.Count >= 128) trails.RemoveAt(0);
            var shot = new Streak { Visual = visual, Tick = GenTicks.TicksGame, Departure = new SickleDeparture(weapon, origin, target) };
            trails.Add(shot);
            return shot;
        }

        internal void Sample(Streak streak, Vector3 from, Vector3 to)
        {
            if (!FlightPreviewDrawing.Finite(from) || !FlightPreviewDrawing.Finite(to)
                || (to - from).Yto0().sqrMagnitude < .000001f) return;
            streak.End = to;
            streak.Start = from;
            streak.Sampled = true;
            streak.Tick = GenTicks.TicksGame;
            ++TotalSamples;
        }

        internal void Flash(SickleBoltVisuals visual, Vector3 at, int seed)
        {
            if (visual == null || !FlightPreviewDrawing.Finite(at)) return;
            if (impacts.Count >= 128) impacts.RemoveAt(0);
            impacts.Add(new Contact { Visual = visual, At = at, Tick = GenTicks.TicksGame, Seed = seed });
            ++TotalRecordedImpacts;
        }

        public override void MapComponentTick()
        {
            int tick = GenTicks.TicksGame;
            for (int i = trails.Count - 1; i >= 0; --i)
                if (tick - trails[i].Tick >= trails[i].Visual.trailTicks) trails.RemoveAt(i);
            for (int i = impacts.Count - 1; i >= 0; --i)
                if (tick - impacts[i].Tick >= impacts[i].Visual.impactTicks) impacts.RemoveAt(i);
        }

        internal void DrawBody(SickleBoltVisuals visual, Vector3 at, Vector3 motion, float length)
        {
            if (visual == null || !FlightPreviewDrawing.Finite(at) || !FlightPreviewDrawing.Finite(motion)
                || motion.sqrMagnitude < .000001f) return;
            Quaternion rotation = Quaternion.LookRotation(motion);
            Color halo = visual.bodyColor;
            halo.a = visual.bodyHaloAlpha;
            Vector3 size = new Vector3(Mathf.Min(visual.bodyWidth,length*.5f), 1, length);
            FlightPreviewDrawing.Draw(PlasmaShapes.Disc, at, rotation,
                new Vector3(size.x * 2.6f, 1, size.z * 1.14f), halo);
            FlightPreviewDrawing.Draw(PlasmaShapes.Disc, at.WithY(at.y + .002f), rotation, size, visual.bodyColor);
            FlightPreviewDrawing.Draw(PlasmaShapes.Disc, at.WithY(at.y + .004f), rotation,
                new Vector3(size.x * .38f, 1, size.z * .82f), new Color(1, 1, .76f, .95f));
            ++BodyDrawCount;
        }

        public override void MapComponentUpdate()
        {
            if ((trails.Count == 0 && impacts.Count == 0) || !MuzzlePose.Drawing(map)) return;
            int tick = GenTicks.TicksGame;
            foreach (Streak trail in trails)
            {
                var v = trail.Visual;
                int elapsed = tick - trail.Tick;
                if (elapsed < 0 || elapsed >= v.trailTicks) continue;
                trail.Departure.Resolve(map, v.bodyLength);
                trail.Departure.Flash(tick, v.bodyColor, .19f);
                if (!trail.Finished && trail.Frame == Time.frameCount && trail.Departure.Length > .02f)
                    DrawBody(v, trail.Departure.Point(trail.Head), trail.Departure.Direction(trail.Head, trail.Motion), trail.Departure.Length);
                if (!trail.Sampled) continue;
                Vector3 a = trail.Departure.Point(trail.Start, true);
                Vector3 b = trail.Departure.End(trail.End, trail.Finished);
                if (!trail.Departure.Forwards(a, b)) continue;
                Vector3 motion = (b - a).Yto0();
                if (motion.sqrMagnitude < .000001f) continue;
                float length = Mathf.Min(motion.magnitude, v.trailLength);
                Color tint = v.trailColor;
                tint.a *= 1f - elapsed / (float)v.trailTicks;
                FlightPreviewDrawing.Draw(PlasmaShapes.Quad, b - motion.normalized * (.5f * length), Quaternion.LookRotation(motion),
                    new Vector3(v.trailWidth, 1, length), tint);
                ++TrailDrawCount;
            }
            foreach (Contact hit in impacts)
            {
                var v = hit.Visual;
                int elapsed = tick - hit.Tick;
                if (elapsed < 0 || elapsed >= v.impactTicks) continue;
                float age = elapsed / (float)v.impactTicks;
                Color glow = v.impactColor, spark = v.impactColor;
                glow.a = v.impactGlowAlpha * (1f - age);
                spark.a *= 1f - age;
                FlightPreviewDrawing.Draw(PlasmaShapes.Disc, hit.At, Quaternion.identity,
                    new Vector3(v.impactGlowSize, 1, v.impactGlowSize), glow);
                Vector3 center = hit.At.WithY(hit.At.y + .002f);
                float core = v.impactSize * (1f - age);
                FlightPreviewDrawing.Draw(PlasmaShapes.Disc, center, Quaternion.identity, new Vector3(core, 1, core), spark);
                // Stable angles keep rendering independent of the simulation RNG.
                for (int i = 0; i < 4; ++i)
                {
                    Quaternion rotation = Quaternion.AngleAxis(hit.Seed % 360 + i * 91f, Vector3.up);
                    Vector3 offset = rotation * Vector3.forward * (v.impactSize * (.35f + age));
                    FlightPreviewDrawing.Draw(PlasmaShapes.Quad, center + offset, rotation,
                        new Vector3(v.impactSize * .13f, 1, core * .8f), spark);
                }
                ++ImpactDrawCount;
            }
        }

        private void Clear() { trails.Clear(); impacts.Clear(); }
        public override void MapRemoved() { Clear(); base.MapRemoved(); }
        public override void ExposeData() { if (Scribe.mode == LoadSaveMode.LoadingVars) Clear(); }
    }
}
