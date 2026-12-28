using System;
using RimWorld;
using Verse;

namespace SEAFHD2.CE
{
    public sealed class ConvertedControlExtension : DefModExtension
    {
        public bool buildupStun;
        public int staggerTicks;
    }

    // Lite has one concussive conversion. Only the direct injury qualifies.
    public sealed class DamageWorker_ConvertedImpact : DamageWorker_AddInjury
    {
        public override DamageResult Apply(DamageInfo dinfo, Thing victim)
        {
            var effect = def.GetModExtension<ConvertedControlExtension>();
            if (victim is not Pawn pawn || effect == null || effect.staggerTicks <= 0)
                return base.Apply(dinfo, victim);
#if LITE_CE
            if (FullControl.HasPrimaryObservation(victim, dinfo)) return base.Apply(dinfo, victim);
            using var observation = FullControl.BeginPrimaryObservation(victim, dinfo.Def, dinfo.Weapon,
                FullControl.CurrentSourceEvent, dinfo.Instigator);
#endif
            var result = base.Apply(dinfo, victim);
#if LITE_CE
            bool injured = observation.PositivePrimarySharpInjury;
#else
            bool injured = result.wounded && !result.deflected && result.totalDamageDealt > 0;
#endif
            if (injured && !pawn.Dead)
                pawn.stances?.stagger?.StaggerFor(Math.Max(6, (int)(effect.staggerTicks / Math.Max(1f, pawn.BodySize))));
            return result;
        }
    }
}
