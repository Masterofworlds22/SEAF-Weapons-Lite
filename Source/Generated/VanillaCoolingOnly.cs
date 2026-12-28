using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using SEAFHD2.Core;
using UnityEngine;
using Verse;
using Verse.AI;

namespace SEAFHD2.CE
{
    /// <summary>Vanilla-only policy around the unchanged shared thermal owner.
    /// This assembly is loaded exclusively by the Vanilla load folder.</summary>
    public static class VanillaCoolingOnly
    {
        public const string PackageId = "seaf.helldivers2.lite";
        public const string WeaponDefName = "SEAFHD2_Weapon_LAS_98_Gun";
        public const string LegacySinkJob = "SEAFHD2_ReplaceHeatSink";
        public const string LegacyFuelJob = "SEAFHD2_ReloadFlameFuel";
        public static int RetiredCurrentJobsCancelled { get; private set; }
        public static int RetiredQueuedJobsCancelled { get; private set; }

        private static bool Owned(Def def) => def?.modContentPack != null
            && string.Equals(def.modContentPack.PackageIdPlayerFacing, PackageId, StringComparison.OrdinalIgnoreCase);
        public static bool Applies(CompThermalWeapon thermal) => (thermal?.parent?.def?.defName is WeaponDefName or "SEAFHD2_Weapon_LAS_5_Gun" or "SEAFHD2_Weapon_LAS_7_Gun" or "SEAFHD2_Weapon_LAS_16_Gun" or "SEAFHD2_Weapon_LAS_13_Gun") && Owned(thermal.parent.def);
        public static bool RetiredJob(Job job) => Owned(job?.def)
            && (job.def.defName == LegacySinkJob || job.def.defName == LegacyFuelJob);

        internal static void MigrateLoadedState(CompThermalWeapon thermal)
        {
            if (!Applies(thermal)) return;
            ThermalState state = thermal.State;
            bool legacyBurnedOrMissing = state.Burned || !state.InstalledSink;
            float capacity = Math.Max(0, thermal.Props.capacity);
            state.Heat = float.IsNaN(state.Heat) || float.IsInfinity(state.Heat) ? capacity : Mathf.Clamp(state.Heat, 0, capacity);
            state.InstalledSink = true;
            state.Burned = false;
            state.ActiveReplacement = 0;
            state.ReplacementReadyTick = 0;
            // Preserve accumulated heat rather than granting a free cold weapon.
            // The shared state now cools normally and unlocks at the configured
            // resume threshold. No legacy supply item is created or consumed.
            if (legacyBurnedOrMissing) state.CoolingLocked = true;
        }

        internal static IEnumerable<Gizmo> StatusOnly(CompThermalWeapon thermal)
        { yield return new Gizmo_ThermalStatus(thermal); }

        internal static void CancelRetiredJobs(Pawn_JobTracker tracker, Pawn pawn)
        {
            if (pawn == null || Scribe.mode != LoadSaveMode.Inactive || Current.ProgramState != ProgramState.Playing) return;
            int before = tracker.jobQueue?.Count ?? 0;
            tracker.jobQueue?.RemoveAll(pawn, RetiredJob);
            RetiredQueuedJobsCancelled += before - (tracker.jobQueue?.Count ?? 0);
            if (!RetiredJob(tracker.curJob)) return;
            ++RetiredCurrentJobsCancelled;
            // Run before the native driver tick, after loading has unwound.
            // Native cleanup releases reservations and retains carried supplies.
            tracker.EndCurrentJob(JobCondition.Incompletable, startNewJob: false);
        }
    }

    [HarmonyPatch(typeof(CompThermalWeapon), nameof(CompThermalWeapon.AllowSpending))]
    internal static class VanillaCoolingOnlySpendingGuard
    {
        private static bool Prefix(CompThermalWeapon __instance, ref bool __result)
        { if (!VanillaCoolingOnly.Applies(__instance)) return true; __result = false; return false; }
    }

    [HarmonyPatch(typeof(CompThermalWeapon), nameof(CompThermalWeapon.TryStartReplacement))]
    internal static class VanillaCoolingOnlyReplacementStartGuard
    {
        private static bool Prefix(CompThermalWeapon __instance, ref bool __result)
        { if (!VanillaCoolingOnly.Applies(__instance)) return true; __result = false; return false; }
    }

    [HarmonyPatch(typeof(CompThermalWeapon), nameof(CompThermalWeapon.CompleteReplacement))]
    internal static class VanillaCoolingOnlyReplacementPaymentGuard
    {
        private static bool Prefix(CompThermalWeapon __instance, ref bool __result)
        { if (!VanillaCoolingOnly.Applies(__instance)) return true; __result = false; return false; }
    }

    [HarmonyPatch(typeof(CompThermalWeapon), nameof(CompThermalWeapon.PostExposeData))]
    internal static class VanillaCoolingOnlyLoadMigration
    {
        private static void Postfix(CompThermalWeapon __instance)
        { if (Scribe.mode == LoadSaveMode.PostLoadInit) VanillaCoolingOnly.MigrateLoadedState(__instance); }
    }

    [HarmonyPatch(typeof(CompThermalPolicy), nameof(CompThermalPolicy.CompGetGizmosExtra))]
    internal static class VanillaCoolingOnlyPawnGizmos
    {
        private static bool Prefix(CompThermalPolicy __instance, ref IEnumerable<Gizmo> __result)
        {
            Pawn pawn = __instance.parent as Pawn;
            CompThermalWeapon thermal = pawn?.equipment?.Primary?.TryGetComp<CompThermalWeapon>();
            if (!VanillaCoolingOnly.Applies(thermal)) return true;
            __result = pawn.IsColonistPlayerControlled ? VanillaCoolingOnly.StatusOnly(thermal) : Array.Empty<Gizmo>();
            return false;
        }
    }

    /// <summary>Inaccessible compatibility tombstone for RC1 saved/queued reload
    /// jobs. It performs no supply search, reservation, delay, payment or reload.</summary>
    public class JobDriver_RetiredVanillaReload : JobDriver
    {
        // RC1 sink replacement had begin/wait/payment slots 0..2. Ground
        // fuel reload had goto/wait/payment slots; carried fuel used 0..1.
        // Native PostLoadInit rebuilds toils while retaining curToilIndex.
        // Preserve every legitimate saved slot until pre-job-tick retirement:
        // native facing/social/skill queries may read CurToil before that tick.
        internal const int LegacyToilSlots = 3;
        public override bool TryMakePreToilReservations(bool errorOnFailed) => false;
        protected override IEnumerable<Toil> MakeNewToils() => CancelToils(this);
        internal static IEnumerable<Toil> CancelToils(JobDriver driver)
        {
            for (int index = 0; index < LegacyToilSlots; ++index)
                yield return Toils_General.DoAtomic(() => driver.EndJobWith(JobCondition.Incompletable));
        }
    }

    // Old saves deep-serialize the original Core driver type. Its source and DLL
    // stay unchanged; prevent those resumed toils from starting a replacement.
    [HarmonyPatch]
    internal static class VanillaRetiredCoreReloadToils
    {
        private static MethodBase TargetMethod() => AccessTools.DeclaredMethod(typeof(JobDriver_ReplaceHeatSink), "MakeNewToils");
        private static bool Prefix(JobDriver_ReplaceHeatSink __instance, ref IEnumerable<Toil> __result)
        {
            if (!VanillaCoolingOnly.RetiredJob(__instance.job ?? __instance.pawn?.CurJob)) return true;
            __result = JobDriver_RetiredVanillaReload.CancelToils(__instance);
            return false;
        }
    }

    [HarmonyPatch]
    internal static class VanillaRetiredReloadBeforeNativeJobTick
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredMethod(typeof(Pawn_JobTracker), nameof(Pawn_JobTracker.JobTrackerTick));
            yield return AccessTools.DeclaredMethod(typeof(Pawn_JobTracker), nameof(Pawn_JobTracker.JobTrackerTickInterval));
        }
        private static void Prefix(Pawn_JobTracker __instance, Pawn ___pawn) => VanillaCoolingOnly.CancelRetiredJobs(__instance, ___pawn);
    }
}
