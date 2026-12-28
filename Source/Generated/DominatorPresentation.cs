using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace SEAFHD2.CE
{
    // The same jet profile is attached to native Bullet and BulletCE instances.
    // Neither the renderer nor the component owns movement, damage or impacts.
    public sealed class CompProperties_ProjectileFlightPresentation : CompProperties
    {
        public string profile;
        public float bodyLength, bodyWidth, exhaustLength, exhaustWidth, trailLength, trailWidth;
        public int trailTicks;
        public float impactSize;
        public Color bodyColor, exhaustColor, trailColor;

        public CompProperties_ProjectileFlightPresentation() => compClass = typeof(CompProjectileFlightPresentation);
    }

    public sealed class CompProjectileFlightPresentation : ThingComp
    {
        public CompProperties_ProjectileFlightPresentation Props => (CompProperties_ProjectileFlightPresentation)props;

        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);
            // DrawPos is initialized by the native launch, after SpawnSetup.
            if (Props.profile == "jet") parent.Map.GetComponent<DominatorJetMapComponent>().Register(parent, Props, respawningAfterLoad);
        }
    }

    public sealed partial class DominatorJetMapComponent : MapComponent
    {
        private sealed class Flight
        {
            internal ThingWithComps Owner;
            internal CompProperties_ProjectileFlightPresentation Visual;
            internal bool Initialized;
            internal OrdnanceBore Departure;
            internal Vector3 Bearing;
            internal bool Restored;
            internal readonly List<(Vector3 Position, int Tick)> Points = new List<(Vector3, int)>(10);
        }

        private readonly List<Flight> flights = new List<Flight>();
        public int BodyDrawCount { get; private set; }
        public int TrailDrawCount { get; private set; }
        public int TotalSamples { get; private set; }
        public int ActiveFlightCount
        {
            get
            {
                int count = 0;
                foreach (Flight flight in flights) if (IsLive(flight)) ++count;
                return count;
            }
        }

        public DominatorJetMapComponent(Map map) : base(map) { }
        private bool IsLive(Flight flight) => flight.Owner?.Spawned == true && flight.Owner.Map == map;

        internal void Register(ThingWithComps owner, CompProperties_ProjectileFlightPresentation visual, bool restored)
        {
            if (flights.Count >= 128) flights.RemoveAt(0);
            flights.Add(new Flight { Owner = owner, Visual = visual, Restored = restored });
        }

        public override void MapComponentTick()
        {
            int tick = GenTicks.TicksGame;
            for (int i = flights.Count - 1; i >= 0; --i)
            {
                Flight flight = flights[i];
                var points = flight.Points;
                int lifetime = Life(flight.Visual);
                while (points.Count > 0 && tick - points[0].Tick > lifetime) points.RemoveAt(0);
                if (!IsLive(flight))
                {
                    flight.Owner = null;
                    if (points.Count == 0) flights.RemoveAt(i);
                    continue;
                }
                Vector3 position = flight.Owner.DrawPos;
                if (!FlightPreviewDrawing.Finite(position)) continue;
                if (!flight.Initialized) Begin(flight,position);
                if (points.Count > 0 && points[points.Count - 1].Tick == tick) continue;
                points.Add((position, tick));
                ++TotalSamples;
            }
        }

        // Position history is visual only. Native projectiles re-register on load.
        public override void MapRemoved() { flights.Clear(); base.MapRemoved(); }
        public override void ExposeData() { if (Scribe.mode == LoadSaveMode.LoadingVars) flights.Clear(); }
    }
}
