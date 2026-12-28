// Vanilla save compatibility for the original 0.14.0 candidate.
// The shared XML still identifies the old job and the guns with possible saved casts.
// No vanilla selector, attack interception, firing loop or spread patch is compiled.
using System.Collections.Generic;
using Verse;
using Verse.AI;

namespace SEAFHD2.CE
{
    public sealed class CompProperties_ContinuousFire : CompProperties
    {
        public CompProperties_ContinuousFire() { compClass = typeof(CompRetireSavedTrigger); }
    }

    public sealed class CompRetireSavedTrigger : ThingComp
    {
        private bool heldAtSave;

        public override void PostExposeData()
        {
            base.PostExposeData();
            if (Scribe.mode == LoadSaveMode.LoadingVars)
                Scribe_Values.Look(ref heldAtSave, "seafContinuousActive");
            if (Scribe.mode != LoadSaveMode.PostLoadInit || !heldAtSave) return;
            heldAtSave = false;

            // Stances can tick before the restored job. Only a held trigger on
            // this weapon is eligible. Ordinary bursts can coexist with an old
            // selected preference and must survive loading unchanged.
            Verb held = parent.GetComp<CompEquippable>()?.PrimaryVerb;
            if (held == null) return;
            held.Reset();
            var user = (parent.ParentHolder as Pawn_EquipmentTracker)?.pawn ?? held.caster as Pawn;
            if (user?.stances?.curStance is Stance_Warmup warm && warm.verb == held)
                user.stances.CancelBusyStanceSoft();
        }
    }

    // The saved driver has exactly one toil. An active one resumes at index 0,
    // while an old queued order enters through initAction. Neither can fire.
    public sealed class JobDriver_ContinuousFire : JobDriver
    {
        public override bool TryMakePreToilReservations(bool errorOnFailed) => true;

        protected override IEnumerable<Toil> MakeNewToils()
        {
            var retire = ToilMaker.MakeToil("SEAFHD2_SustainAutomatic");
            retire.defaultCompleteMode = ToilCompleteMode.Never;
            retire.initAction = retire.tickAction = Retire;
            yield return retire;
        }

        private void Retire() => EndJobWith(JobCondition.Succeeded);
    }
}
