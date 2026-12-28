using System;
using UnityEngine;
using Verse;

namespace SEAFHD2.CE
{
    // Use each engine's actual last segment. The wake has no simulated projectile,
    // damage, launch or sound of its own. The same runtime class also serves plasma.
    public partial class Projectile_FullEnergyCE
    {
        CompQuasarProjectilePresentation QuasarVisual => def.defName == QuasarPresentation.ProjectileName
            ? this.TryGetComp<CompQuasarProjectilePresentation>() : null;
#if LITE_CE
        Vector3 QuasarPrevious => LastPos;
        Vector3 QuasarDirection => (ExactPosition - LastPos).Yto0().sqrMagnitude > .000001f
            ? ExactPosition - LastPos : velocity;
#else
        Vector3 QuasarPrevious => previousPosition;
        Vector3 QuasarDirection => destination - origin;
#endif
        void SampleQuasar()
        {
            if (Destroyed || landed || impactCommitted) return;
            try { QuasarVisual?.NativeTick(QuasarDirection); }
            catch (Exception error) { QuasarPresentation.Fault(error); }
        }

        bool DrawQuasar()
        {
            var visual = QuasarVisual;
            if (visual == null) return false;
            try { visual.DrawFlight(DrawPos, QuasarPrevious, QuasarDirection, launcher as Pawn); }
            catch (Exception error) { QuasarPresentation.Fault(error); }
            return true;
        }

        void DrawEnergyImpact(Map map, Vector3 center, float radius, bool absorbed)
        {
            var visual = QuasarVisual;
            if (visual == null)
            {
                map.GetComponent<FullEnergyMapComponent>().Impact(center, radius, false);
                return;
            }
            try { visual.Contact(center, radius, absorbed, QuasarDirection); }
            catch (Exception error) { QuasarPresentation.Fault(error); }
        }

#if LITE_CE
        void QuasarIntercepted(Vector3 position)
        {
            // Some CE interceptors destroy the shot without calling Impact.
            // The presentation component records the contact once on either path.
            if (!Destroyed && !landed) return;
            try { QuasarVisual?.Contact(position, .3f, true, QuasarDirection); }
            catch (Exception error) { QuasarPresentation.Fault(error); }
        }
#endif
    }
}
