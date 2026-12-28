using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace SEAFHD2.CE
{
    // Presentation-only optional Flag comp. It does not extend FullMelee's
    // properties or modify an existing combat/resource/state owner.
    public sealed class CompProperties_FlagSwingAudio : CompProperties
    {
        public SoundDef swingSound;
        public CompProperties_FlagSwingAudio() { compClass = typeof(CompFlagSwingAudio); }
        public override IEnumerable<string> ConfigErrors(ThingDef parentDef)
        {
            foreach (string error in base.ConfigErrors(parentDef)) yield return error;
            if (parentDef.defName != FlagSwingAudio.WeaponName)
                yield return "Flag Swing audio belongs only to CQC-1.";
        }
    }

    public sealed class CompFlagSwingAudio : ThingComp
    {
        private Game receiptGame;
        private long receiptSerial;
        private bool posting;
        internal CompProperties_FlagSwingAudio Props => (CompProperties_FlagSwingAudio)props;
        internal bool Exact => parent.def.defName == FlagSwingAudio.WeaponName;

        internal void PostAccepted(FlagSwingAttempt attempt, long serial)
        {
            // Revalidate the same synchronous original call before claiming.
            if (posting || Props.swingSound == null || !FlagSwingAudio.IsCurrent(attempt, serial)
                || ReferenceEquals(receiptGame, attempt.Game) && serial <= receiptSerial) return;
            attempt.Claimed = true;
            receiptGame = attempt.Game;
            receiptSerial = serial;
            posting = true;
            try { Props.swingSound.PlayOneShot(new TargetInfo(attempt.Pawn.Position, attempt.Map)); }
            catch (Exception)
            {
                // Optional presentation cannot cancel native melee. The claim
                // stays consumed after a failed or reentrant sound callback.
            }
            finally { posting = false; }
        }

        private void ClearTransient() { receiptGame = null; receiptSerial = 0; posting = false; }
        public override void PostExposeData()
        {
            base.PostExposeData();
            if (Scribe.mode == LoadSaveMode.LoadingVars) ClearTransient();
        }
        public override void PostDestroy(DestroyMode mode, Map previousMap)
        { ClearTransient(); base.PostDestroy(mode, previousMap); }
    }

    // One stack-scoped observation of the actual original TryCastShot call.
    // No pending job, saved intent, asynchronous callback or resource owner.
    internal sealed class FlagSwingAttempt
    {
        internal FlagSwingAttempt Previous;
        internal Verb_FullMeleeCE Verb;
        internal CompFullMelee Melee;
        internal CompFlagSwingAudio Audio;
        internal ThingWithComps Weapon;
        internal Pawn Pawn;
        internal Thing Target;
        internal Game Game;
        internal Map Map;
        internal int Tick;
        internal long SerialBefore;
        internal bool Claimed;
    }

    internal static class FlagSwingAudio
    {
        internal const string WeaponName = "SEAFHD2_Melee_CQC_1_Def";
        [ThreadStatic] private static FlagSwingAttempt active;
        // These are observed, never assigned. Actual metadata qualification must
        // prove their declaring types, names and types in the unchanged owner.
        private const BindingFlags ObservedField = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        private static readonly FieldInfo strike = typeof(Verb_FullMeleeCE).GetField("strikeSerial", ObservedField);
        private static readonly FieldInfo striking = typeof(Verb_FullMeleeCE).GetField("striking", ObservedField);
        private static readonly FieldInfo actionTick = typeof(CompFullMelee).GetField("lastActionTick", ObservedField);
        private static bool FieldsValid => strike?.FieldType == typeof(long) && striking?.FieldType == typeof(bool)
            && actionTick?.FieldType == typeof(int);

        internal static FlagSwingAttempt Enter(Verb_FullMeleeCE verb)
        {
            try
            {
                if (!UnityData.IsInMainThread || !FieldsValid || Scribe.mode != LoadSaveMode.Inactive
                    || Current.Game == null || Find.TickManager == null || Find.TickManager.Paused) return null;
                ThingWithComps weapon = verb?.EquipmentSource;
                CompFlagSwingAudio audio = weapon?.TryGetComp<CompFlagSwingAudio>();
                CompFullMelee melee = weapon?.TryGetComp<CompFullMelee>();
                Pawn pawn = verb?.CasterPawn;
                Thing target = verb?.CurrentTarget.Thing;
                if (audio?.Exact != true || audio.Props.swingSound == null || melee == null || melee.Props.style != "CQC_1"
                    || !melee.OwnedBy(pawn) || melee.IsServicing || target == null || target.Destroyed
                    || !target.Spawned || target.Map != pawn.Map) return null;
                var state = new FlagSwingAttempt { Previous = active, Verb = verb, Melee = melee, Audio = audio,
                    Weapon = weapon, Pawn = pawn, Target = target, Game = Current.Game, Map = pawn.Map,
                    Tick = Find.TickManager.TicksGame, SerialBefore = (long)strike.GetValue(verb) };
                active = state;
                return state;
            }
            catch (Exception) { return null; }
        }

        internal static void Exit(FlagSwingAttempt state)
        {
            if (state != null) active = state.Previous;
        }

        internal static bool IsCurrent(FlagSwingAttempt state, long serial)
        {
            return state != null && ReferenceEquals(active, state) && !state.Claimed
                && UnityData.IsInMainThread && Scribe.mode == LoadSaveMode.Inactive
                && state.Game != null && ReferenceEquals(Current.Game, state.Game)
                && Find.TickManager != null && !Find.TickManager.Paused && Find.TickManager.TicksGame == state.Tick
                && state.Audio?.Exact == true && ReferenceEquals(state.Audio.parent, state.Weapon)
                && state.Melee != null && ReferenceEquals(state.Melee.parent, state.Weapon)
                && state.Melee.Props.style == "CQC_1" && state.Melee.OwnedBy(state.Pawn) && !state.Melee.IsServicing
                && state.Pawn.Map == state.Map && state.Target != null && !state.Target.Destroyed
                && state.Target.Spawned && state.Target.Map == state.Map
                && ReferenceEquals(state.Verb.EquipmentSource, state.Weapon) && ReferenceEquals(state.Verb.CasterPawn, state.Pawn)
                && ReferenceEquals(state.Verb.CurrentTarget.Thing, state.Target)
                && serial > 0 && serial > state.SerialBefore && (long)strike.GetValue(state.Verb) == serial
                && (bool)striking.GetValue(state.Verb) && (int)actionTick.GetValue(state.Melee) == state.Tick;
        }

        internal static void ObservedOriginalSwing(CompFullMelee melee, Pawn pawn, Thing target, bool ranOriginal)
        {
            try
            {
                FlagSwingAttempt state = active;
                if (!ranOriginal || state == null || !ReferenceEquals(melee, state.Melee)
                    || !ReferenceEquals(pawn, state.Pawn) || !ReferenceEquals(target, state.Target)) return;
                long serial = (long)strike.GetValue(state.Verb);
                if (IsCurrent(state, serial)) state.Audio.PostAccepted(state, serial);
            }
            catch (Exception) { /* Observation failure must leave native mechanics untouched. */ }
        }
    }

    [HarmonyPatch(typeof(Verb_FullMeleeCE), nameof(Verb_FullMeleeCE.TryCastShot), new Type[] { })]
    internal static class FlagSwingAttemptObservation
    {
        private static void Prefix(Verb_FullMeleeCE __instance, out FlagSwingAttempt __state)
            => __state = FlagSwingAudio.Enter(__instance);
        private static Exception Finalizer(FlagSwingAttempt __state, Exception __exception)
        {
            FlagSwingAudio.Exit(__state);
            return __exception;
        }
    }

    [HarmonyPatch(typeof(CompFullMelee), nameof(CompFullMelee.NotifySwing), new[] { typeof(Pawn), typeof(Thing) })]
    internal static class FlagSwingAcceptedNotificationObservation
    {
        private static void Postfix(CompFullMelee __instance, Pawn pawn, Thing target, bool __runOriginal)
            => FlagSwingAudio.ObservedOriginalSwing(__instance, pawn, target, __runOriginal);
    }
}
