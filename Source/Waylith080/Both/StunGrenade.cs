using Verse;

namespace SEAFHD2.CE
{
    // Verse/CE handles blast occlusion. The worker only affects exposed pawns.
    public sealed class DamageWorker_UniversalStun : DamageWorker
    {
        public override DamageResult Apply(DamageInfo dinfo, Thing victim)
        {
            var result = new DamageResult();
            if (victim is Pawn pawn && !pawn.Dead && pawn.stances?.stunner != null)
            {
                pawn.stances.stunner.StunFor(def.constantStunDurationTicks ?? 240, dinfo.Instigator,
                    addBattleLog: false, showMote: true);
                result.stunned = pawn.stances.stunner.Stunned;
            }
            return result;
        }
    }
}
