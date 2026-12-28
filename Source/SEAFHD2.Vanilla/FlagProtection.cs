using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace SEAFHD2.CE
{
    public sealed class CompProperties_OneTrueFlagProtection : CompProperties
    {
        public CompProperties_OneTrueFlagProtection() { compClass = typeof(CompOneTrueFlagProtection); }
    }

    public sealed class CompOneTrueFlagProtection : ThingComp { }

    /// <summary>
    /// Lite-only Flag policy. Ordinary damage, durability loss and deletion are
    /// blocked on the exact weapon and planted holder. Native natural thick-roof
    /// collapse and the actual developer Destroy action own scoped exceptions.
    /// Generic Crush packets, DestroyMode values and DevMode alone grant nothing.
    /// </summary>
    public static class OneTrueFlagProtection
    {
        public const string ItemDefName = "SEAFHD2_Melee_CQC_1_Def";
        public const string PlantedDefName = "SEAFHD2_PlantedOneTrueFlag";

        [ThreadStatic] private static Permit current;
        private sealed class Permit : IDisposable
        {
            internal readonly Permit Previous;
            internal readonly Thing Exact;
            internal readonly Map Map;
            internal readonly IntVec3 Cell;
            internal readonly bool Developer;
            internal readonly HashSet<Thing> CapturedFlags;
            private bool disposed;
            internal Permit(Thing exact = null, Map map = null, IntVec3 cell = default, bool developer = false, HashSet<Thing> capturedFlags = null)
            {
                Previous = current; Exact = exact; Map = map; Cell = cell; Developer = developer; CapturedFlags = capturedFlags;
                current = this;
            }
            public void Dispose()
            {
                if (disposed) return;
                disposed = true;
                // A misordered/reentrant disposal cannot leave an authorization live.
                current = ReferenceEquals(current, this) ? Previous : null;
            }
        }

        public static bool IsFlag(Thing thing)
            => thing?.def?.defName == ItemDefName || thing?.def?.defName == PlantedDefName;

        internal static bool Authorized(Thing thing)
        {
            if (!IsFlag(thing)) return false;
            for (Permit p = current; p != null; p = p.Previous)
            {
                if (p.Developer || ReferenceEquals(p.Exact, thing) || p.CapturedFlags?.Contains(thing) == true) return true;
                if (p.Map != null && ReferenceEquals(thing.MapHeld, p.Map) && thing.PositionHeld == p.Cell)
                    return true;
            }
            return false;
        }

        internal static bool BlockDestruction(Thing thing)
            => IsFlag(thing) && !Authorized(thing)
                && !(thing is Building_FullPlantedFlag holder && holder.Original == null);

        internal static IDisposable BeginDeveloperDestroy() => new Permit(developer: true);

        internal static IDisposable BeginThickRoofCollapse(IntVec3 cell, Map map)
        {
            if (map == null || !cell.InBounds(map)) return null;
            RoofDef roof = map.roofGrid.RoofAt(cell);
            // Installed native RoofDefs and DropRoofInCellPhaseOne were inspected:
            // the natural thick rock roof emits Crush, fallback Kill and rock spawn.
            // Thin/constructed roofs retain ordinary protection.
            if (roof?.isNatural != true || !roof.isThickRoof) return null;
            var captured = new HashSet<Thing>();
            var holders = new HashSet<IThingHolder>();
            foreach (Thing thing in new List<Thing>(cell.GetThingList(map)))
            {
                if (IsFlag(thing)) captured.Add(thing);
                if (thing is IThingHolder holder) CaptureHeldFlags(holder, captured, holders);
            }
            return new Permit(map: map, cell: cell, capturedFlags: captured);
        }

        // Capture only Flag identities rooted in the actual collapsing cell.
        // A crushed container can detach its contents before calling Destroy.
        private static void CaptureHeldFlags(IThingHolder holder, HashSet<Thing> flags, HashSet<IThingHolder> visited)
        {
            if (holder == null || !visited.Add(holder)) return;
            ThingOwner things = holder.GetDirectlyHeldThings();
            if (things != null)
                foreach (Thing thing in things)
                {
                    if (IsFlag(thing)) flags.Add(thing);
                    if (thing is IThingHolder child) CaptureHeldFlags(child, flags, visited);
                }
            var children = new List<IThingHolder>();
            holder.GetChildHolders(children);
            foreach (IThingHolder child in children) CaptureHeldFlags(child, flags, visited);
        }

        internal static IDisposable BeginOriginalLoss(Building_FullPlantedFlag holder)
            => holder?.Original != null && Authorized(holder) ? new Permit(exact: holder.Original) : null;

        /// <summary>
        /// Super Destroyer's explicit physical-impact integration point. Only an
        /// exact spawned Flag item/holder at this map and impact cell is eligible.
        /// The caller owns pod collision/punishment; this API owns only Flag loss.
        /// Returns true only when that same target was actually destroyed.
        /// </summary>
        public static bool TryDestroyFromHellpodImpact(Thing flag, Map map, IntVec3 impactCell)
        {
            if (!IsFlag(flag) || flag.Destroyed || !flag.Spawned || map == null
                || !impactCell.InBounds(map) || !ReferenceEquals(flag.Map, map)
                || flag.Position != impactCell) return false;
            using (new Permit(exact: flag)) flag.Destroy(DestroyMode.KillFinalize);
            return flag.Destroyed;
        }
    }

    [HarmonyPatch(typeof(Thing), nameof(Thing.TakeDamage))]
    internal static class OneTrueFlagDamageFence
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(Thing __instance, ref DamageWorker.DamageResult __result)
        {
            if (!OneTrueFlagProtection.IsFlag(__instance) || OneTrueFlagProtection.Authorized(__instance)) return true;
            __result = new DamageWorker.DamageResult();
            return false;
        }
    }

    [HarmonyPatch]
    internal static class OneTrueFlagDurabilityFence
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.PropertySetter(typeof(Thing), nameof(Thing.HitPoints));
            yield return AccessTools.PropertySetter(typeof(Building), nameof(Building.HitPoints));
        }
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(Thing __instance, int __0)
            => !OneTrueFlagProtection.IsFlag(__instance) || __0 >= __instance.HitPoints
                || OneTrueFlagProtection.Authorized(__instance);
    }

    [HarmonyPatch]
    internal static class OneTrueFlagKillFence
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(Thing), nameof(Thing.Kill), new[] { typeof(DamageInfo?), typeof(Hediff) });
            yield return AccessTools.Method(typeof(ThingWithComps), nameof(Thing.Kill), new[] { typeof(DamageInfo?), typeof(Hediff) });
        }
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(Thing __instance) => !OneTrueFlagProtection.BlockDestruction(__instance);
    }

    [HarmonyPatch]
    internal static class OneTrueFlagDestroyFence
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(Thing), nameof(Thing.Destroy), new[] { typeof(DestroyMode) });
            yield return AccessTools.Method(typeof(ThingWithComps), nameof(Thing.Destroy), new[] { typeof(DestroyMode) });
            yield return AccessTools.Method(typeof(Building), nameof(Thing.Destroy), new[] { typeof(DestroyMode) });
        }
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(Thing __instance) => !OneTrueFlagProtection.BlockDestruction(__instance);
    }

    // Guard before the donor override clears its original-item container. An
    // authorized loss keeps that exact original authorized even after detachment.
    [HarmonyPatch(typeof(Building_FullPlantedFlag), nameof(Building_FullPlantedFlag.Destroy))]
    internal static class OneTrueFlagHolderDestroyFence
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(Building_FullPlantedFlag __instance, out IDisposable __state)
        {
            __state = null;
            if (OneTrueFlagProtection.BlockDestruction(__instance)) return false;
            __state = OneTrueFlagProtection.BeginOriginalLoss(__instance);
            return true;
        }
        private static Exception Finalizer(Exception __exception, IDisposable __state)
        { __state?.Dispose(); return __exception; }
    }

    [HarmonyPatch(typeof(DebugToolsGeneral), "Destroy")]
    internal static class OneTrueFlagDeveloperDestroyScope
    {
        private static void Prefix(out IDisposable __state) => __state = OneTrueFlagProtection.BeginDeveloperDestroy();
        private static Exception Finalizer(Exception __exception, IDisposable __state)
        { __state?.Dispose(); return __exception; }
    }

    [HarmonyPatch]
    internal static class OneTrueFlagThickRoofScope
    {
        private static MethodBase TargetMethod()
            => AccessTools.Method(typeof(RoofCollapserImmediate), "DropRoofInCellPhaseOne",
                new[] { typeof(IntVec3), typeof(Map), typeof(List<Thing>) })
                ?? throw new MissingMethodException("One True Flag protection requires the inspected native roof-collapse phase.");
        private static void Prefix(IntVec3 __0, Map __1, out IDisposable __state)
            => __state = OneTrueFlagProtection.BeginThickRoofCollapse(__0, __1);
        private static Exception Finalizer(Exception __exception, IDisposable __state)
        { __state?.Dispose(); return __exception; }
    }
}

