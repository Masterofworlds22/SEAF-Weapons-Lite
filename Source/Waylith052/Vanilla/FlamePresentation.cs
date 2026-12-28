using System;
using System.Collections.Generic;
using System.Linq;


using UnityEngine;
using Verse;

namespace SEAFHD2.CE
{
    // Retained drawing helper from the CE presentation branch. This creates no
    // new artwork: the plume still uses its existing cached silhouette meshes.
    [StaticConstructorOnStartup]
    internal static class FlightPreviewDrawing
    {
        private static readonly Material material = new Material(ShaderDatabase.TransparentPostLight)
            { name = "SEAF HD2 preview flat flight effects", mainTexture = BaseContent.WhiteTex, color = Color.white };
        private static readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        public static bool Finite(Vector3 p) => !float.IsNaN(p.x) && !float.IsNaN(p.y) && !float.IsNaN(p.z)
            && !float.IsInfinity(p.x) && !float.IsInfinity(p.y) && !float.IsInfinity(p.z);
        public static void Draw(Mesh mesh, Vector3 position, Quaternion rotation, Vector3 size, Color color)
        {
            if (!Finite(position) || !Finite(size)) return;
            block.SetColor(ShaderPropertyIDs.Color, color);
            Graphics.DrawMesh(mesh, Matrix4x4.TRS(position, rotation, size), material, 0, null, 0, block);
        }
    }
    /// <summary>Opt-in staged presentation. Finite native fuel trajectories own
    /// every sample; this controller creates no flame damage, fire or collision.</summary>
    public sealed class CompProperties_FlamePlumePresentation : CompProperties
    {
        public int trailTicks = 10;
        public float nozzleWidth = .12f;
        public float nozzleLength = 2f;
        public float endWidth = 2f;
        public float widthRampDistance = 12f;
        public CompProperties_FlamePlumePresentation() { compClass = typeof(CompFlamePlumePresentation); }
    }

    public sealed class CompFlamePlumePresentation : ThingComp
    {
        private FlamePlumeRecord record;
        private FlamePlumeMapComponent manager;
        private Projectile_FlameVanilla projectile;
        private bool hasWidthOrigin;
        private Vector3 widthOrigin;
        public bool HasWidthOrigin => hasWidthOrigin;
        public Vector3 WidthOrigin => widthOrigin;
        public CompProperties_FlamePlumePresentation Props => (CompProperties_FlamePlumePresentation)props;
        public int SampleCount { get; private set; }
        public bool ImpactObserved { get; private set; }
        public override void PostSpawnSetup(bool respawningAfterLoad)
        { base.PostSpawnSetup(respawningAfterLoad); projectile = parent as Projectile_FlameVanilla; }
        public void Launched()
        {
            projectile = parent as Projectile_FlameVanilla;
            if (projectile?.Map == null || record != null) return;
            manager = projectile.Map.GetComponent<FlamePlumeMapComponent>();
            // Capture the exact first visual position for fresh shots; restored packets retain that width anchor.
            if (!hasWidthOrigin) { widthOrigin = projectile.DrawPos; hasWidthOrigin = true; }
            record = manager.Register(projectile, Props, widthOrigin);
            Sample();
        }
        public void Sample()
        {
            if (projectile == null || !projectile.Spawned || ImpactObserved) return;
            if (record == null) Launched();
            if (record == null) return;
            record.Sample(projectile.DrawPos, Find.TickManager.TicksGame);
            ++SampleCount;
        }
        public void Impact()
        {
            if (ImpactObserved) return;
            if (projectile == null) projectile = parent as Projectile_FlameVanilla;
            if (record == null && projectile?.Spawned == true) Launched();
            if (record != null && projectile?.Spawned == true)
                record.Sample(projectile.DrawPos, Find.TickManager.TicksGame);
            ImpactObserved = true;
            if (record != null) { record.Active = false; record.Hit = true; }
            manager?.NotifyImpact();
        }
        private void Detached() { if (record != null) record.Active = false; }
        public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish) { Detached(); base.PostDeSpawn(map, mode); }
        public override void PostDestroy(DestroyMode mode, Map previousMap) { Detached(); base.PostDestroy(mode, previousMap); }
        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref hasWidthOrigin, "SEAFHD2_plumeHasWidthOrigin");
            Scribe_Values.Look(ref widthOrigin, "SEAFHD2_plumeWidthOrigin");
            if (Scribe.mode == LoadSaveMode.LoadingVars)
            { record = null; manager = null; projectile = null; ImpactObserved = false; SampleCount = 0; }
            // Older saves already retain the gameplay launch anchor. Read it without reinitializing the path.
            if (Scribe.mode == LoadSaveMode.PostLoadInit && !hasWidthOrigin
                && parent is Projectile_FlameVanilla packet)
            { widthOrigin = packet.NativeOrigin; hasWidthOrigin = true; }
        }
    }

    public sealed class FlamePlumePoint
    {
        public Vector3 Position;
        public int Tick;
    }
    public sealed class FlamePlumeRecord
    {
        public Projectile_FlameVanilla Projectile;
        public CompProperties_FlamePlumePresentation Props;
        public Vector3 Origin;
        public int LaunchedTick;
        public bool Active = true;
        public bool Hit;
        public readonly List<FlamePlumePoint> Points = new List<FlamePlumePoint>(16);
        public int ProjectileId => Projectile.thingIDNumber;
        public Thing Weapon => Projectile.Weapon;
        public void Sample(Vector3 position, int tick)
        {
            if (!FlightPreviewDrawing.Finite(position)) return;
            if (Points.Count > 0 && Points[Points.Count - 1].Tick == tick)
                Points[Points.Count - 1].Position = position;
            else Points.Add(new FlamePlumePoint { Position = position, Tick = tick });
            while (Points.Count > 16) Points.RemoveAt(0);
        }
    }

    public sealed class FlamePlumeMapComponent : MapComponent
    {
        private readonly List<FlamePlumeRecord> records = new List<FlamePlumeRecord>(32);
        public int DrawCount { get; private set; }
        public int ImpactCount { get; private set; }
        public int RegistrationCount { get; private set; }
        public int RenderedLobeCount { get; private set; }
        public float MaximumRenderedWidth { get; private set; }
        public int LiveCount => records.Count(r => r.Active && r.Projectile.Spawned && !r.Projectile.Destroyed);
        public int VisibleSegmentCount => records.Sum(r => Math.Max(0, r.Points.Count - 1));
        public IReadOnlyList<FlamePlumeRecord> Records => records;
        public FlamePlumeMapComponent(Map map) : base(map) { }
        public FlamePlumeRecord Register(Projectile_FlameVanilla projectile, CompProperties_FlamePlumePresentation props)
            => Register(projectile, props, projectile.DrawPos);
        public FlamePlumeRecord Register(Projectile_FlameVanilla projectile, CompProperties_FlamePlumePresentation props, Vector3 widthOrigin)
        {
            var record = new FlamePlumeRecord { Projectile = projectile, Props = props,
                Origin = widthOrigin, LaunchedTick = Find.TickManager.TicksGame };
            if (records.Count >= 96) records.RemoveAt(0);
            records.Add(record); ++RegistrationCount; return record;
        }
        public void NotifyImpact() { ++ImpactCount; }
        public override void MapComponentTick()
        {
            int tick = Find.TickManager.TicksGame;
            foreach (var record in records)
            {
                if (!record.Projectile.Spawned || record.Projectile.Destroyed) record.Active = false;
                int life = Math.Max(4, Math.Min(14, record.Props.trailTicks));
                record.Points.RemoveAll(p => tick - p.Tick > life);
            }
            records.RemoveAll(r => !r.Active && r.Points.Count == 0);
        }
        public override void MapComponentUpdate()
        {
            if (records.Count == 0 || !MuzzlePose.Drawing(map)) return;
            int tick = Find.TickManager.TicksGame;
            foreach (var record in records)
            {
                MuzzlePose.TryGet(record.Weapon, map, out var pose);
                // A lobe spans several real samples, overlapping its neighbours.
                // Its forward/back tips stay inside that observed interval: the
                // plume never becomes an instantaneous cone ahead of the fuel.
                for (int i = 1; i < record.Points.Count; i += 2)
                {
                    int first = Math.Max(0, i - 1);
                    int last = Math.Min(record.Points.Count - 1, i + 2);
                    var a = record.Points[first]; var b = record.Points[last];
                    Vector3 from = pose?.PlumePoint(record.Origin, a.Position) ?? a.Position;
                    Vector3 to = pose?.PlumePoint(record.Origin, b.Position) ?? b.Position;
                    Vector3 delta = (to - from).Yto0();
                    float length = delta.magnitude;
                    if (length < .0001f || length > 2) continue;
                    float life = Math.Max(4, Math.Min(14, record.Props.trailTicks));
                    float fade = Mathf.Clamp01(1 - (tick - a.Tick) / life);
                    if (fade <= 0) continue;
                    Vector3 center = (from + to) * .5f;
                    float distance = ((a.Position + b.Position) * .5f - record.Origin).Yto0().magnitude;
                    float width = WidthAtDistance(distance, record.Props);
                    // All turbulence is a deterministic visual function. It
                    // consumes no gameplay Rand and does not move the projectile.
                    float phase = record.ProjectileId * .73f + a.Tick * 1.17f;
                    float flutter = .91f + .09f * Mathf.Sin(tick * .62f + phase);
                    width *= flutter * Mathf.Lerp(.76f, 1f, fade);
                    Vector3 side = new Vector3(-delta.z, 0, delta.x).normalized;
                    float drift = width * .10f * Mathf.Sin(tick * .38f + phase);
                    Quaternion rotation = Quaternion.LookRotation(delta);
                    int variant = (record.ProjectileId + a.Tick) & 3;
                    Mesh lobe = FlamePlumeGeometry.Lobes[variant];
                    Vector3 lobeCenter = center + side * drift;
                    // A translucent red edge surrounds bright orange and short,
                    // offset yellow pockets. Keep the hot areas broken up rather
                    // than drawing a straight pale center ribbon.
                    FlightPreviewDrawing.Draw(lobe, lobeCenter, rotation,
                        new Vector3(width, 1, length), new Color(1f, .16f, .012f, .30f * fade));
                    FlightPreviewDrawing.Draw(FlamePlumeGeometry.Lobes[(variant + 1) & 3],
                        lobeCenter.WithY(center.y + .001f) + side * width * .06f,
                        rotation, new Vector3(width * .77f, 1, length * .94f),
                        new Color(1f, .47f, .02f, .87f * fade));
                    float tongueSide = ((a.Tick + record.ProjectileId) & 1) == 0 ? 1 : -1;
                    FlightPreviewDrawing.Draw(FlamePlumeGeometry.Tongues[variant],
                        lobeCenter.WithY(center.y + .002f) + side * width * .20f * tongueSide,
                        rotation, new Vector3(width * .53f, 1, length * .72f),
                        new Color(1f, .82f, .10f, .90f * fade));
                    if (((a.Tick + record.ProjectileId) & 3) == 0)
                    {
                        FlightPreviewDrawing.Draw(FlamePlumeGeometry.Tongues[(variant + 2) & 3],
                            lobeCenter.WithY(center.y + .003f) - side * width * .18f * tongueSide,
                            rotation, new Vector3(width * .27f, 1, length * .60f),
                            new Color(1f, .94f, .32f, .88f * fade));
                    }
                    ++RenderedLobeCount;
                    MaximumRenderedWidth = Mathf.Max(MaximumRenderedWidth, width);
                    ++DrawCount;
                }
            }
        }
        public static float WidthAtDistance(float distance, CompProperties_FlamePlumePresentation props)
        {
            float nozzleEnd = Mathf.Max(0, props.nozzleLength);
            float end = Mathf.Max(nozzleEnd + .1f, props.widthRampDistance);
            return Mathf.Lerp(Mathf.Max(.02f, props.nozzleWidth), Mathf.Max(.02f, props.endWidth),
                Mathf.Clamp01((distance - nozzleEnd) / (end - nozzleEnd)));
        }
        public void Clear() { records.Clear(); }
        public override void ExposeData() { if (Scribe.mode == LoadSaveMode.LoadingVars) Clear(); }
        public override void MapRemoved() { Clear(); base.MapRemoved(); }
    }

    /// <summary>Cached solid, asymmetric flame silhouettes. Their longitudinal
    /// coordinates stay in [-.5,.5], allowing every draw to fit a sampled path.
    /// These are irregular pointed lobes, rather than circles or beam strips.</summary>
    [StaticConstructorOnStartup]
    internal static class FlamePlumeGeometry
    {
        public static readonly Mesh[] Lobes = Enumerable.Range(0, 4).Select(i => MakeLobe(i, false)).ToArray();
        public static readonly Mesh[] Tongues = Enumerable.Range(0, 4).Select(i => MakeLobe(i, true)).ToArray();
        private static Mesh MakeLobe(int variant, bool tongue)
        {
            const int edgePoints = 11;
            var outline = new List<Vector3>(edgePoints * 2 - 2);
            for (int edge = 0; edge < 2; ++edge)
            {
                for (int j = 0; j < edgePoints; ++j)
                {
                    int step = edge == 0 ? j : edgePoints - 1 - j;
                    if (edge == 1 && (step == 0 || step == edgePoints - 1)) continue;
                    float t = step / (float)(edgePoints - 1);
                    float envelope = Mathf.Pow(Mathf.Max(0, Mathf.Sin(t * Mathf.PI)), tongue ? .82f : .44f);
                    float ragged = .70f + .30f * Mathf.Sin(step * 2.31f + variant * 1.72f + edge * 2.13f);
                    float lean = Mathf.Sin(t * Mathf.PI) * .13f * Mathf.Sin(variant * 1.9f + t * 4.3f);
                    float x = (edge == 0 ? -1 : 1) * .5f * envelope * ragged + lean;
                    outline.Add(new Vector3(x, 0, t - .5f));
                }
            }
            // Concave ragged notches need actual polygon triangulation. A
            // center fan can invert sectors and leave small missing wedges.
            Vector3[] vertices = outline.ToArray();
            var remaining = Enumerable.Range(0, vertices.Length).ToList();
            var triangles = new List<int>((vertices.Length - 2) * 3);
            while (remaining.Count > 3)
            {
                bool clipped = false;
                for (int i = 0; i < remaining.Count; ++i)
                {
                    int a = remaining[(i + remaining.Count - 1) % remaining.Count];
                    int b = remaining[i];
                    int c = remaining[(i + 1) % remaining.Count];
                    if (CrossUp(vertices[a], vertices[b], vertices[c]) <= .000001f) continue;
                    bool contains = remaining.Any(p => p != a && p != b && p != c
                        && CrossUp(vertices[a], vertices[b], vertices[p]) >= -.000001f
                        && CrossUp(vertices[b], vertices[c], vertices[p]) >= -.000001f
                        && CrossUp(vertices[c], vertices[a], vertices[p]) >= -.000001f);
                    if (contains) continue;
                    triangles.Add(a); triangles.Add(b); triangles.Add(c);
                    remaining.RemoveAt(i); clipped = true; break;
                }
                if (!clipped) throw new InvalidOperationException("Invalid cached flame silhouette");
            }
            triangles.AddRange(remaining);
            var mesh = new Mesh { name = "SEAF HD2 turbulent flame " + (tongue ? "tongue " : "lobe ") + variant,
                vertices = vertices, triangles = triangles.ToArray() };
            mesh.uv = vertices.Select(v => new Vector2(v.x + .5f, v.z + .5f)).ToArray();
            mesh.RecalculateNormals(); mesh.RecalculateBounds(); return mesh;
        }
        private static float CrossUp(Vector3 a, Vector3 b, Vector3 c)
            => (b.z - a.z) * (c.x - a.x) - (b.x - a.x) * (c.z - a.z);
    }
}

