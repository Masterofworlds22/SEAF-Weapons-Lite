using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace SEAFHD2.CE
{
    /// <summary>One immutable native collision ray, with contact bound immediately before
    /// native damage. This owns presentation only; it never searches for a new target.</summary>
    public sealed partial class ArcTraceSegment
    {
        public readonly Vector3 Start, End;
        public readonly int Tick, Serial, Hop;
        public readonly Thing Equipment;
        public Thing Contact { get; internal set; }
        public bool ContactResolved { get; internal set; }
        public int DrawCount { get; internal set; }
        internal ArcTraceSegment(Vector3 start, Vector3 end, int tick, int serial, int hop, Thing equipment)
        { Start = start; End = end; Tick = tick; Serial = serial; Hop = hop; Equipment = equipment; }
    }

    /// <summary>Short, fork-free lightning flashes anchored to CE's actual resolved ray.
    /// Geometry lives on the map draw plane rather than being rotated through ballistic
    /// elevation. Decorative jitter is deterministic and cannot consume gameplay RNG.</summary>
    public sealed class ArcTraceMapComponent : MapComponent
    {
        public const int LifetimeTicks = 8;
        private readonly List<ArcTraceSegment> segments = new List<ArcTraceSegment>();
        private int serial;
        public static event Action<ArcTraceSegment> TraceObserved;
        public ArcTraceMapComponent(Map map) : base(map) { }
        public ArcTraceSegment[] Snapshot => segments.ToArray();
        public int NativeTraceCount => serial;
        public int DrawCount { get; private set; }
        public ArcTraceSegment LastTrace { get; private set; }
        public ArcTraceSegment Register(Vector3 a, Vector3 b, int hop, Thing equipment)
        {
            if (!Finite(a) || !Finite(b)) return null;
            var ray = new ArcTraceSegment(a, b, Find.TickManager.TicksGame, ++serial, hop, equipment);
            // At most a handful of arcs can occur in eight ticks in ordinary play. Bound
            // debug/mass-fire accumulation without ever changing projectile behavior.
            if (segments.Count >= 512) segments.RemoveAt(0);
            segments.Add(ray);
            LastTrace = ray;
            TraceObserved?.Invoke(ray);
            return ray;
        }
        private static bool Finite(Vector3 p) => !float.IsNaN(p.x) && !float.IsNaN(p.y) && !float.IsNaN(p.z)
            && !float.IsInfinity(p.x) && !float.IsInfinity(p.y) && !float.IsInfinity(p.z);
        public override void MapComponentTick()
        {
            int tick = Find.TickManager.TicksGame;
            segments.RemoveAll(s => tick < s.Tick || tick - s.Tick >= LifetimeTicks);
        }
        public void Clear() { segments.Clear(); LastTrace = null; }
        public override void ExposeData() { if (Scribe.mode == LoadSaveMode.LoadingVars) Clear(); }
        public override void MapRemoved() { Clear(); base.MapRemoved(); }
        public override void MapComponentUpdate()
        {
            if (segments.Count == 0 || !MuzzlePose.Drawing(map)) return;
            Thing lastRoot = null;
            foreach (ArcTraceSegment ray in segments)
            {
                int age = Find.TickManager.TicksGame - ray.Tick;
                if (age < 0 || age >= LifetimeTicks) continue;
                int shade = age <= 2 ? 7 : Mathf.Clamp(LifetimeTicks - age, 1, 7);
                // Flicker changes only the inside bends. Endpoints never wander off the
                // traced muzzle/contact, and pause freezes the same deterministic shape.
                // Native collision can resolve at the exact origin. Keep its real contact
                // flash without inventing a minimum ray length or a decorative ribbon.
                if (ray.DrawElectric(map, age, shade, ref lastRoot))
                {
                    ++ray.DrawCount;
                    ++DrawCount;
                    continue;
                }
                Vector3 start = ray.Start;
                if ((ray.End - start).Yto0().sqrMagnitude >= .0001f
                    && (ray.Hop != 0 || ray.Equipment?.def?.defName == Ordnance.GL || MuzzlePose.StartRay(ray.Equipment, map, ref start, ray.End)))
                {
                    Vector3[] points = ArcTraceGeometry.Points(start, ray.End, ray.Serial, age / 2);
                    for (int i = 1; i < points.Length; ++i)
                    {
                        EffectPreviewBeamGeometry.Ribbon(points[i - 1], points[i], .115f, ArcTraceGeometry.Halo[shade], .006f);
                        EffectPreviewBeamGeometry.Ribbon(points[i - 1], points[i], .046f, ArcTraceGeometry.Inner[shade], .007f);
                        EffectPreviewBeamGeometry.Ribbon(points[i - 1], points[i], .020f, ArcTraceGeometry.Core[shade], .008f);
                    }
                }
                if (ray.ContactResolved && ray.Contact != null)
                {
                    EffectPreviewBeamGeometry.Disk(ray.End, .18f, ArcTraceGeometry.Halo[shade], .009f);
                    EffectPreviewBeamGeometry.Disk(ray.End, .065f, ArcTraceGeometry.Core[shade], .010f);
                }
                ++ray.DrawCount;
                ++DrawCount;
            }
            PilotArt.Flush();
        }
    }

    [StaticConstructorOnStartup]
    public static class ArcTraceGeometry
    {
        internal static readonly Material[] Core = Materials(new Color(.90f, .97f, 1f, .96f), "core");
        internal static readonly Material[] Inner = Materials(new Color(.42f, .72f, 1f, .70f), "inner");
        internal static readonly Material[] Halo = Materials(new Color(.24f, .48f, 1f, .16f), "halo");
        private static Material[] Materials(Color tint, string label)
        {
            var output = new Material[8];
            for (int i = 0; i < output.Length; ++i)
            {
                Color color = tint; color.a *= i / 7f;
                output[i] = new Material(ShaderDatabase.TransparentPostLight)
                { name = "SEAF HD2 arc " + label + " " + i, mainTexture = BaseContent.WhiteTex, color = color };
            }
            return output;
        }
        public static Vector3[] Points(Vector3 a, Vector3 b, int serial, int frame)
        {
            a.y = b.y = 0;
            Vector3 delta = b - a;
            float length = delta.magnitude;
            int count = Mathf.Clamp(Mathf.CeilToInt(length / .70f), 2, 64);
            var points = new Vector3[count + 1];
            Vector3 across = length > .0001f ? new Vector3(-delta.z, 0, delta.x) / length : Vector3.zero;
            points[0] = a; points[count] = b;
            float amplitude = Mathf.Min(.16f, length * .045f);
            for (int i = 1; i < count; ++i)
            {
                uint value = unchecked((uint)(serial * 73856093 ^ frame * 19349663 ^ i * 83492791));
                value ^= value >> 13; value *= 1274126177u; value ^= value >> 16;
                float noise = (value & 65535) / 32767.5f - 1;
                points[i] = Vector3.Lerp(a, b, i / (float)count) + across * (noise * amplitude);
            }
            return points;
        }
    }
}
