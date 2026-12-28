using System;
using RimWorld;
using Verse;
using Verse.Sound;

namespace SEAFHD2.CE
{
    // Verse owns the ingestion job, interruption, inventory and consumption of one unit.
    public sealed class IngestionOutcomeDoer_Stim : IngestionOutcomeDoer
    {
        public HediffDef effect;
        public SoundDef injectionSound;
        public bool experimental;

        protected override void DoIngestionOutcomeSpecial(Pawn pawn, Thing ingested, int count)
        {
            if (count < 1 || pawn.Dead || pawn.health == null || !pawn.RaceProps.IsFlesh) return;
            var active = (Hediff_CombatStim)pawn.health.hediffSet.GetFirstHediffOfDef(effect);
            if (active == null)
            {
                active = (Hediff_CombatStim)HediffMaker.MakeHediff(effect, pawn);
                active.Restart(experimental);
                pawn.health.AddHediff(active);
            }
            else
            {
                // Change stage in place. Never briefly drop pain relief between injections.
                active.Restart(experimental);
                pawn.health.Notify_HediffChanged(active);
            }
            // IngestibleProperties.ingestSound plays at job start. Only a committed
            // dose should be heard, including a dose that replaces an active stim.
            if (pawn.Spawned) injectionSound?.PlayOneShot(SoundInfo.InMap(pawn));
        }
    }

    public sealed class Hediff_CombatStim : Hediff
    {
        const int Duration = 240, PulseInterval = 30;
        const float HealingPerPulse = 3f;
        int elapsed;
        public override bool ShouldRemove => elapsed >= Duration || base.ShouldRemove;
        public override string LabelInBrackets => Math.Max(0, Duration - elapsed).TicksToSeconds().ToString("0.0") + " s";

        internal void Restart(bool experimental)
        {
            elapsed = 0;
            Severity = experimental ? 1f : 0.5f;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref elapsed, "seafStimElapsed");
        }

        public override void PostTick()
        {
            base.PostTick();
            if (elapsed >= Duration || elapsed++ % PulseInterval != 0) return;
            // Spend one shared budget, starting with the worst bleeder. Unused points
            // expire immediately. A scratch cannot multiply healing on other wounds.
            float left = HealingPerPulse;
            var hediffs = pawn.health.hediffSet.hediffs;
            while (left > 0f)
            {
                Hediff_Injury best = null;
                foreach (var h in hediffs)
                {
                    if (!(h is Hediff_Injury wound) || wound.Severity <= 0f ||
                        !wound.CanHealNaturally() || wound.Part == null ||
                        pawn.health.hediffSet.PartIsMissing(wound.Part)) continue;
                    if (best == null || wound.BleedRate > best.BleedRate ||
                        (wound.BleedRate == best.BleedRate && wound.Severity > best.Severity))
                        best = wound;
                }
                if (best == null) break;
                float amount = Math.Min(left, best.Severity);
                float before = best.Severity;
                best.Heal(amount);
                if (best.Severity >= before) break;
                left -= amount;
            }
        }
    }
}
