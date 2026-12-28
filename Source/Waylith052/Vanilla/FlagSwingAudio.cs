using System;
using System.Collections.Generic;
using Verse;
using Verse.Sound;

namespace SEAFHD2.CE
{
    public sealed class CompProperties_FlagSwingAudio : CompProperties
    {
        public SoundDef swingSound;
        public CompProperties_FlagSwingAudio() { compClass = typeof(CompFlagSwingAudio); }

        public override IEnumerable<string> ConfigErrors(ThingDef parentDef)
        {
            foreach (string error in base.ConfigErrors(parentDef)) yield return error;
            if (parentDef.defName != OneTrueFlagProtection.ItemDefName)
                yield return "Flag Swing audio belongs only to CQC-1.";
        }
    }

    public sealed class CompFlagSwingAudio : ThingComp
    {
        private bool posting;

        // Vanilla has no NotifySwing or strike serial. The Flag's one call site
        // follows all existing reach/ownership checks and precedes hit resolution.
        internal static void PostAccepted(Verb_FullMeleeCE verb)
        {
            try
            {
                if (!UnityData.IsInMainThread || Scribe.mode != LoadSaveMode.Inactive
                    || Current.Game == null || Find.TickManager == null || Find.TickManager.Paused) return;

                ThingWithComps weapon = verb.EquipmentSource;
                if (weapon?.def.defName != OneTrueFlagProtection.ItemDefName) return;
                var audio = weapon.TryGetComp<CompFlagSwingAudio>();
                if (audio == null || audio.posting) return;
                SoundDef sound = ((CompProperties_FlagSwingAudio)audio.props).swingSound;
                if (sound == null) return;

                Pawn pawn = verb.CasterPawn;
                audio.posting = true;
                try { sound.PlayOneShot(new TargetInfo(pawn.Position, pawn.Map)); }
                finally { audio.posting = false; }
            }
            catch (Exception)
            {
                // As in the CE donor, a failed presentation must not cancel melee.
            }
        }
    }
}
