using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;
using Verse.Sound;

namespace SEAFHD2.CE
{
    // The dedicated recorded rise is finite. Native audio scheduledEndTime owns
    // completion; charge timing and resources remain owned by their old paths.
    internal static class FullQuasarChargeRiseAudio
    {
        internal const string SoundName = "SEAFHD2_Loop_LAS_99";
        private sealed class FirstSample { public bool Started; public FirstSample() { } }
        private sealed class Owner { public CompFullEnergyCharge Comp; public long Token; public SubSustainer Sub; public Game Game; }
        private sealed class Construction { public CompFullEnergyCharge Comp; public long Token; public SoundDef Def; public SubSustainer Sub; public Game Game; }
        [ThreadStatic] private static Construction constructing;
        private static readonly ConditionalWeakTable<SubSustainer, FirstSample> samples = new ConditionalWeakTable<SubSustainer, FirstSample>();
        private static readonly ConditionalWeakTable<Sustainer, Owner> owners = new ConditionalWeakTable<Sustainer, Owner>();

        private static bool IsRise(SubSustainer sub) => sub?.parent?.def?.defName == SoundName
            && sub.subDef?.parentDef == sub.parent.def;

        internal static bool PermitNativeSample(SubSustainer sub)
        {
            if (!IsRise(sub)) return true;
            if (samples.TryGetValue(sub, out FirstSample first))
            {
                if (first.Started) return false;
                first.Started = true;
                return !sub.parent.Ended && owners.TryGetValue(sub.parent, out Owner owner)
                    && ReferenceEquals(owner.Sub, sub) && ReferenceEquals(owner.Game, Current.Game)
                    && owner.Comp.State.ActiveToken == owner.Token && owner.Comp.ContextValid;
            }
            Construction scope = constructing;
            if (scope == null || !ReferenceEquals(scope.Def, sub.parent.def)) return true;
            samples.Add(sub, new FirstSample { Started = true });
            scope.Sub = sub;
            return scope.Game != null && ReferenceEquals(scope.Game, Current.Game) && scope.Comp.IsQuasar
                && scope.Token != 0 && scope.Comp.State.ActiveToken == scope.Token && scope.Comp.ContextValid && !sub.parent.Ended;
        }

        internal static void CaptureNativeSub(SubSustainer sub)
        {
            Construction scope = constructing;
            if (!IsRise(sub) || scope == null || !ReferenceEquals(scope.Def, sub.parent.def)) return;
            scope.Sub = sub;
            if (!samples.TryGetValue(sub, out FirstSample ignored)) samples.Add(sub, new FirstSample());
        }

        internal static Sustainer Spawn(CompFullEnergyCharge comp, SoundDef def, SoundInfo info)
        {
            if (comp == null || !comp.IsQuasar || def?.defName != SoundName) return def?.TrySpawnSustainer(info);
            Construction previous = constructing;
            Construction scope = new Construction { Comp = comp, Token = comp.State.ActiveToken, Def = def, Game = Current.Game };
            constructing = scope;
            try
            {
                Sustainer handle = def.TrySpawnSustainer(info);
                if (handle == null || handle.Ended) return null;
                if (scope.Sub != null && ReferenceEquals(scope.Sub.parent, handle)
                    && scope.Token != 0 && comp.State.ActiveToken == scope.Token && comp.ContextValid
                    && scope.Game != null && ReferenceEquals(scope.Game, Current.Game))
                {
                    owners.Remove(handle);
                    owners.Add(handle, new Owner { Comp = comp, Token = scope.Token, Sub = scope.Sub, Game = scope.Game });
                }
                else handle.End(); // No unowned or unqualified finite handle survives.
                return handle.Ended ? null : handle;
            }
            finally { constructing = previous; }
        }

        internal static void Forget(Sustainer handle)
        {
            if (handle != null) owners.Remove(handle);
        }

        internal static void NativeSampleEnded(SubSustainer sub)
        {
            if (!IsRise(sub) || !owners.TryGetValue(sub.parent, out Owner owner) || !ReferenceEquals(sub, owner.Sub)) return;
            Sustainer handle = sub.parent;
            // Remove first: End invokes cleanup synchronously. A duplicate or
            // reentrant native callback cannot reach the session twice.
            owners.Remove(handle);
            owner.Comp.FinishChargeRise(handle, owner.Token);
        }
    }

    [HarmonyPatch(typeof(SubSustainer), MethodType.Constructor, new Type[] { typeof(Sustainer), typeof(SubSoundDef) })]
    internal static class FullQuasarChargeRiseConstructPatch
    {
        private static void Postfix(SubSustainer __instance) => FullQuasarChargeRiseAudio.CaptureNativeSub(__instance);
    }

    [HarmonyPatch(typeof(SubSustainer), "StartSample", new Type[] { typeof(float) })]
    internal static class FullQuasarChargeRiseStartPatch
    {
        private static bool Prefix(SubSustainer __instance) => FullQuasarChargeRiseAudio.PermitNativeSample(__instance);
    }

    [HarmonyPatch(typeof(SubSustainer), "EndSample", new Type[] { typeof(SampleSustainer) })]
    internal static class FullQuasarChargeRiseEndPatch
    {
        private static void Postfix(SubSustainer __instance) => FullQuasarChargeRiseAudio.NativeSampleEnded(__instance);
    }
}
