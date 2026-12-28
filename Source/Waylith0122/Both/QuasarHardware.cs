using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace SEAFHD2.CE
{
    // Top-left coordinates measured on Lite's 256px LAS-99 sprite.
    public sealed class CompProperties_QuasarHardwarePresentation : CompProperties
    {
        public Vector2 muzzleUV = new Vector2(238.5f / 256f, 122f / 256f);
        public Vector2 collarUV = new Vector2(217f / 256f, 122f / 256f);
        public Vector2 ventOneUV = new Vector2(52f / 256f, 90f / 256f);
        public Vector2 ventTwoUV = new Vector2(80f / 256f, 90f / 256f);
        public Vector2 indicatorUV = new Vector2(88f / 256f, 111f / 256f);
        public CompProperties_QuasarHardwarePresentation() { compClass = typeof(CompQuasarHardwarePresentation); }
        public override IEnumerable<string> ConfigErrors(ThingDef parentDef)
        {
            foreach (string error in base.ConfigErrors(parentDef)) yield return error;
            if (parentDef.defName != QuasarPresentation.WeaponName) yield return "Quasar hardware profile belongs only to LAS-99.";
            foreach (Vector2 p in new[] { muzzleUV, collarUV, ventOneUV, ventTwoUV, indicatorUV })
                if (!(p.x > 0 && p.y > 0 && p.x < 1 && p.y < 1))
                    yield return "Quasar hardware coordinates must be inside the sprite.";
            if (muzzleUV.x <= collarUV.x) yield return "Quasar muzzle must be ahead of its collar.";
        }
    }

    // Read the existing charge transaction before its tokens clear. Only a
    // matching completed shot or actual cancellation may publish a flash.
    internal struct QuasarOwnerEvent
    {
        internal CompQuasarHardwarePresentation Visual;
        internal Pawn Pawn;
        internal Game Game;
        internal Map Map;
        internal long Token;
        internal int Cooldown;
        internal float Progress;

        internal static QuasarOwnerEvent Read(CompFullEnergyCharge charge, long token, bool emission)
        {
            if (token == 0 || !charge.IsQuasar || charge.State.ActiveToken != token ||
                charge.State.EmissionToken != (emission ? token : 0)) return default;
            var visual = charge.parent.TryGetComp<CompQuasarHardwarePresentation>();
            Pawn pawn = charge.Wielder;
            if (visual?.Exact != true || !QuasarPresentation.Live(pawn, Current.Game, pawn?.Map)) return default;
            return new QuasarOwnerEvent { Visual = visual, Pawn = pawn, Game = Current.Game, Map = pawn.Map,
                Token = token, Cooldown = charge.State.CooldownUntil, Progress = charge.ChargeProgress };
        }

        internal void AcceptedEmission() => Visual?.Observe(this, true);
        internal void Cancelled() => Visual?.Observe(this, false);
    }

    public sealed class CompQuasarHardwarePresentation : ThingComp
    {
        int emissionTick = -1000, cancelTick = -1000, observedCooldownUntil = -1;
        long emittedToken;
        Pawn eventPawn;
        Map eventMap;
        float cancelledProgress;
        public int HardwareDraws { get; private set; }
        public int AnchorMisses { get; private set; }
        public int NativeEmissionsObserved { get; private set; }
        public int NativeCancellationsObserved { get; private set; }
        public int GenericChargeDrawsSuppressed { get; private set; }
        public Vector3 LastMuzzle { get; private set; }
        public Matrix4x4 LastNativeMatrix { get; private set; }

        CompFullEnergyCharge Charge => parent.TryGetComp<CompFullEnergyCharge>();
        CompProperties_QuasarHardwarePresentation Props => (CompProperties_QuasarHardwarePresentation)props;
        internal bool Exact => parent.def.defName == QuasarPresentation.WeaponName && Charge?.IsQuasar == true;

        internal static bool SuppressGeneric(CompFullEnergyCharge charge)
        {
            var visual = charge.parent.TryGetComp<CompQuasarHardwarePresentation>();
            if (visual?.Exact != true) return false;
            ++visual.GenericChargeDrawsSuppressed;
            return true;
        }

        internal void Observe(QuasarOwnerEvent before, bool fired)
        {
            CompFullEnergyCharge charge = Charge;
            int now = GenTicks.TicksGame;
            if (charge.State.ActiveToken != 0 || charge.State.EmissionToken != 0 || charge.Wielder != before.Pawn ||
                !QuasarPresentation.Live(before.Pawn, before.Game, before.Map)) return;
            if (fired)
            {
                if (before.Token == emittedToken || !charge.State.Cooling(now) || charge.State.CooldownUntil <= before.Cooldown) return;
                emissionTick = now;
                emittedToken = before.Token;
                cancelTick = -1000;
                ++NativeEmissionsObserved;
            }
            else
            {
                if (charge.State.Cooling(now)) return;
                cancelTick = now;
                cancelledProgress = before.Progress;
                ++NativeCancellationsObserved;
            }
            eventPawn = before.Pawn;
            eventMap = before.Map;
        }

        // Both backends pass the actual final equipment matrix from their
        // existing heat-bar draw hook, including native flips and CE recoil.
        internal static void Render(Thing thing, Mesh mesh, Matrix4x4 matrix)
        {
            if (thing?.def?.defName != QuasarPresentation.WeaponName || !UnityData.IsInMainThread ||
                QuasarExcludeDynamicCacheBake.Depth != 0) return;
            try { thing.TryGetComp<CompQuasarHardwarePresentation>()?.DrawNative(mesh, matrix); }
            catch (Exception error) { QuasarPresentation.Fault(error); }
        }

        void DrawNative(Mesh mesh, Matrix4x4 matrix)
        {
            CompFullEnergyCharge charge = Charge;
            Pawn pawn = charge?.Wielder;
            if (!Exact || !QuasarPresentation.Live(pawn, Current.Game, pawn?.Map) ||
                pawn.Map != Find.CurrentMap || pawn.equipment?.Primary != parent) return;
            if (!Frame(mesh, out ThermalBarUv uv)) { ++AnchorMisses; return; }
            Vector3 muzzle = Anchor(uv, matrix, Props.muzzleUV);
            Vector3 collar = Anchor(uv, matrix, Props.collarUV);
            Vector3 rear = Anchor(uv, matrix, Props.ventOneUV);
            Vector3 rearTwo = Anchor(uv, matrix, Props.ventTwoUV);
            Vector3 indicator = Anchor(uv, matrix, Props.indicatorUV);
            Vector3 forward = (muzzle - collar).Yto0();
            Vector3 outward = (Anchor(uv, matrix, Props.ventOneUV - new Vector2(0, 10f / 256f)) - rear).Yto0();
            float scale = forward.magnitude / (Props.muzzleUV.x - Props.collarUV.x);
            if (!QuasarPresentation.Finite(muzzle) || !QuasarPresentation.Finite(outward) ||
                !QuasarPresentation.Finite(scale) || scale < .1f || scale > 10f || outward.sqrMagnitude < .000001f)
            { ++AnchorMisses; return; }
            int now = GenTicks.TicksGame;
            bool cooling = charge.State.Cooling(now);
            if (cooling) observedCooldownUntil = charge.State.CooldownUntil;
            // Use the existing deadline, even when several ticks ran between frames.
            int readyAge = observedCooldownUntil > 0 ? now - observedCooldownUntil : -1;
            bool charging = charge.State.ActiveToken != 0 && charge.State.EmissionToken == 0 && charge.ContextValid;
            bool ownEvent = eventPawn == pawn && eventMap == pawn.Map;
            float hot = cooling ? Mathf.Clamp01((charge.State.CooldownUntil - now) / (float)Math.Max(1, charge.Props.cooldownTicks)) : 0;
            QuasarDrawing.Hardware(muzzle, collar, rear, rearTwo, indicator, forward.normalized, outward.normalized, scale,
                charging ? charge.ChargeProgress : -1, hot, ownEvent ? now - emissionTick : -1,
                !charging && ownEvent ? now - cancelTick : -1, cancelledProgress, readyAge, now, parent.thingIDNumber);
            LastMuzzle = muzzle;
            LastNativeMatrix = matrix;
            ++HardwareDraws;
        }

        // ThermalBarUv reconstructs the sprite axes from the native UVs. Read
        // each mesh only once, since mesh.vertices and mesh.uv allocate copies.
        struct CachedFrame { internal bool Read, Valid; internal ThermalBarUv Uv; }
        static CachedFrame normal, flipped;
        internal static bool Frame(Mesh mesh, out ThermalBarUv uv)
        {
            uv = default;
            bool flip = ReferenceEquals(mesh, MeshPool.plane10Flip);
            if (!flip && !ReferenceEquals(mesh, MeshPool.plane10)) return false;
            ref CachedFrame cache = ref (flip ? ref flipped : ref normal);
            if (!cache.Read)
            {
                cache.Read = true;
                Vector3[] points = mesh.vertices;
                Vector2[] coordinates = mesh.uv;
                if (points.Length != 4 || coordinates.Length != 4) return false;
                var pairs = new float[16];
                for (int i = 0; i < 4; i++)
                {
                    if (Math.Abs(points[i].y) > .00001f) return false;
                    pairs[i * 4] = coordinates[i].x; pairs[i * 4 + 1] = coordinates[i].y;
                    pairs[i * 4 + 2] = points[i].x; pairs[i * 4 + 3] = points[i].z;
                }
                cache.Valid = ThermalBarUv.TryCreate(pairs, out cache.Uv);
            }
            uv = cache.Uv;
            return cache.Valid;
        }

        internal static Vector3 Anchor(ThermalBarUv frame, Matrix4x4 native, Vector2 topUv)
        {
            frame.Point(topUv.x, 1 - topUv.y, out float x, out float z);
            return native.MultiplyPoint3x4(new Vector3(x, 0, z)) + new Vector3(0, .006f, 0);
        }

        void ClearTransient()
        {
            emissionTick = cancelTick = -1000;
            observedCooldownUntil = -1;
            emittedToken = 0;
            eventPawn = null;
            eventMap = null;
            cancelledProgress = 0;
        }
        public override void Notify_Unequipped(Pawn pawn) { ClearTransient(); base.Notify_Unequipped(pawn); }
        public override void PostDestroy(DestroyMode mode, Map previousMap) { ClearTransient(); base.PostDestroy(mode, previousMap); }
        public override void PostExposeData() { base.PostExposeData(); if (Scribe.mode == LoadSaveMode.LoadingVars) ClearTransient(); }
    }

    // Never bake a transient flash into a pawn portrait or body atlas.
    [HarmonyPatch(typeof(PawnRenderer), "RenderCache")]
    internal static class QuasarExcludeDynamicCacheBake
    {
        [ThreadStatic] internal static int Depth;
        static void Prefix(out int __state) { __state = Depth; ++Depth; }
        static Exception Finalizer(Exception __exception, int __state) { Depth = __state; return __exception; }
    }
}
