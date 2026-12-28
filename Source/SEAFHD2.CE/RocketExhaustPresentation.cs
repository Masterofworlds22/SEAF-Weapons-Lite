using System;
using System.Collections.Generic;
using System.Linq;
using CombatExtended;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace SEAFHD2.CE
{
    /// <summary>Pure presentation for the three powered rockets that do not
    /// inherit CE's recoilless flecks. Native projectile bodies remain visible.</summary>
    public sealed class CompProperties_RocketExhaust : CompProperties
    {
        public float nozzleOffset = .20f;
        public float exhaustLength = .82f;
        public float exhaustWidth = .25f;
        public float smokeLength = 4f;
        public float smokeWidth = .30f;
        public int smokeTicks = 18;
        public Color exhaustColor = new Color(1f, .49f, .07f, .80f);
        public Color smokeColor = new Color(.48f, .46f, .42f, .23f);
        public CompProperties_RocketExhaust() { compClass = typeof(CompRocketExhaust); }
    }

    public sealed class CompRocketExhaust : ThingComp
    {
        private ProjectileCE projectile;
        private RocketExhaustFlight history;
        private bool stopped;
        public CompProperties_RocketExhaust Props => (CompProperties_RocketExhaust)props;
        public int ExhaustDrawCount { get; private set; }
        public Vector3 LastDrawPosition { get; private set; }
        public Vector3 LastNozzlePosition { get; private set; }
        public Vector3 LastDrawDirection { get; private set; }
        public override void PostSpawnSetup(bool respawningAfterLoad)
        { base.PostSpawnSetup(respawningAfterLoad); projectile = parent as ProjectileCE; }
        public override void CompTick() => CaptureNativePosition();
        public void CaptureNativePosition()
        {
            if (stopped || projectile == null || !projectile.Spawned || projectile.Destroyed || projectile.landed) return;
            if (history == null) history = projectile.Map.GetComponent<RocketExhaustMapComponent>().Register(projectile, Props);
            history.Sample(projectile.DrawPos, Find.TickManager.TicksGame);
        }
        public override void PostDraw()
        {
            if (stopped || projectile == null || !projectile.Spawned || projectile.Destroyed || projectile.landed) return;
            Vector3 movement = (projectile.ExactPosition - projectile.LastPos).Yto0();
            if (movement.sqrMagnitude < .000001f) movement = projectile.velocity.Yto0();
            if (movement.sqrMagnitude < .000001f || !FlightPreviewDrawing.Finite(movement)) return;
            Vector3 direction = movement.normalized;
            Vector3 position = projectile.DrawPos;
            if (!FlightPreviewDrawing.Finite(position)) return;
            Vector3 nozzle = position - direction * Mathf.Clamp(Props.nozzleOffset, 0, 1);
            // Stable arithmetic flicker never consumes gameplay RNG. The flame
            // is local to the actual moving nozzle, never a muzzle-target beam.
            float flicker = .88f + .12f * Mathf.Sin((Find.TickManager.TicksGame + projectile.thingIDNumber * 7) * 1.71f);
            Quaternion rotation = Quaternion.LookRotation(direction);
            FlightPreviewDrawing.Draw(FlightPreviewDrawing.Exhaust, nozzle, rotation,
                new Vector3(Mathf.Clamp(Props.exhaustWidth, .01f, .6f), 1, Mathf.Clamp(Props.exhaustLength, .01f, 2f) * flicker), Props.exhaustColor);
            FlightPreviewDrawing.Draw(FlightPreviewDrawing.Exhaust, nozzle.WithY(nozzle.y + .002f), rotation,
                new Vector3(Props.exhaustWidth * .38f, 1, Props.exhaustLength * .57f * flicker), new Color(1, .91f, .47f, .88f));
            LastDrawPosition = position; LastNozzlePosition = nozzle; LastDrawDirection = direction; ++ExhaustDrawCount;
        }
        private void Stop() { stopped = true; if (history != null) history.Active = false; }
        public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish) { Stop(); base.PostDeSpawn(map, mode); }
        public override void PostDestroy(DestroyMode mode, Map previousMap) { Stop(); base.PostDestroy(mode, previousMap); }
        public override void PostExposeData()
        {
            base.PostExposeData();
            // Flight and guidance save data stay with native projectile owners;
            // smoke history is transient and rebuilds from the loaded position.
            if (Scribe.mode == LoadSaveMode.LoadingVars) { history = null; stopped = false; }
        }
    }

    [HarmonyPatch(typeof(ProjectileCE), nameof(ProjectileCE.Tick))]
    public static class RocketExhaustNativePosition
    {
        public static void Postfix(ProjectileCE __instance) => __instance.TryGetComp<CompRocketExhaust>()?.CaptureNativePosition();
    }

    public sealed class RocketExhaustPoint
    {
        public Vector3 Position;
        public int Tick;
    }
    public sealed class RocketExhaustFlight
    {
        public ProjectileCE Projectile;
        public CompProperties_RocketExhaust Props;
        public readonly List<RocketExhaustPoint> Points = new List<RocketExhaustPoint>();
        public bool Active = true;
        public void Sample(Vector3 position, int tick)
        {
            if (!Active || !FlightPreviewDrawing.Finite(position)) return;
            if (Points.Count > 0 && (Points[Points.Count - 1].Position - position).Yto0().sqrMagnitude < .12f) return;
            Points.Add(new RocketExhaustPoint { Position = position, Tick = tick });
            if (Points.Count > 12) Points.RemoveAt(0);
        }
    }
    /// <summary>Bounded world-space residue sampled from real CE positions.
    /// It neither steers rockets nor owns impacts, damage, fire or sound.</summary>
    public sealed class RocketExhaustMapComponent : MapComponent
    {
        private readonly List<RocketExhaustFlight> flights = new List<RocketExhaustFlight>();
        public int SmokeDrawCount { get; private set; }
        public IReadOnlyList<RocketExhaustFlight> FlightDiagnostics => flights;
        public RocketExhaustMapComponent(Map map) : base(map) { }
        public RocketExhaustFlight Register(ProjectileCE projectile, CompProperties_RocketExhaust props)
        {
            if (flights.Count >= 64) flights.RemoveAt(0);
            var flight = new RocketExhaustFlight { Projectile = projectile, Props = props };
            flights.Add(flight); return flight;
        }
        public void Clear() => flights.Clear();
        public override void MapComponentTick()
        {
            int tick = Find.TickManager.TicksGame;
            foreach (RocketExhaustFlight flight in flights)
            {
                if (!flight.Projectile.Spawned || flight.Projectile.Destroyed || flight.Projectile.landed) flight.Active = false;
                flight.Points.RemoveAll(p => tick - p.Tick > Mathf.Clamp(flight.Props.smokeTicks, 1, 30));
            }
            flights.RemoveAll(f => !f.Active && f.Points.Count == 0);
        }
        public override void MapComponentDraw()
        {
            if (Find.CurrentMap != map) return;
            int tick = Find.TickManager.TicksGame;
            foreach (RocketExhaustFlight flight in flights)
            {
                float length = Mathf.Clamp(flight.Props.smokeLength, 0, 6);
                Vector3 newest = flight.Points.Count > 0 ? flight.Points[flight.Points.Count - 1].Position : Vector3.zero;
                foreach (RocketExhaustPoint point in flight.Points)
                {
                    float age = (tick - point.Tick) / (float)Mathf.Clamp(flight.Props.smokeTicks, 1, 30);
                    if (age < 0 || age >= 1 || (point.Position - newest).Yto0().sqrMagnitude > length * length) continue;
                    float diameter = Mathf.Clamp(flight.Props.smokeWidth, .01f, .8f) * (1 + age * 1.7f);
                    Color color = flight.Props.smokeColor; color.a *= (1 - age) * .70f;
                    float angle = (point.Tick * 23 + flight.Projectile.thingIDNumber * 17) % 360;
                    FlightPreviewDrawing.Draw(FlightPreviewDrawing.Disc, point.Position, Quaternion.AngleAxis(angle, Vector3.up),
                        new Vector3(diameter, 1, diameter * .85f), color);
                    ++SmokeDrawCount;
                }
            }
        }
    }
}
