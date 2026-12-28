using UnityEngine;
using Verse;

namespace SEAFHD2.CE
{
    public sealed partial class ArcTraceSegment
    {
        // Physical Start and End stay immutable, including a CE collision
        // surface that differs from the origin of the subsequent chain.
        private Vector3 visualStart;
        private bool sampled, visible;

        internal bool DrawElectric(Map map,int age,int shade,ref Thing lastRoot)
        {
            string id=Equipment?.def?.defName;
            bool spread=id=="SEAFHD2_Weapon_ARC_12_Gun";
            if (!spread && id!="SEAFHD2_Weapon_ARC_3_Gun") return false;
            if (!sampled)
            {
                visualStart=Start;
                visible=(End-Start).Yto0().sqrMagnitude>=.0001f &&
                    (Hop!=0 || MuzzlePose.StartRay(Equipment,map,ref visualStart,End));
                sampled=true;
            }
            // One muzzle pulse for the entire five-ray Blitzer discharge.
            // Only brighten real contacts. Never synthesize a target or fork.
            float pulse=age<=1 ? 1f : Mathf.Clamp01((Lifetime-age)/6f);
            float power=(.7f+.3f*pulse)*(spread ? .87f : Hop==0 ? 1.22f : .98f);
            bool contact=PilotFx.Visible(map,End);
            if (visible && PilotFx.Visible(map,visualStart) && contact)
            {
                if (Hop==0 && lastRoot!=Equipment)
                {
                    lastRoot=Equipment;
                    PilotArt.ArcPulse(visualStart,.90f*pulse);
                }
                Vector3[] points=ArcTraceGeometry.Points(visualStart,End,Serial,age/2);
                for (int i=1;i<points.Length;i++)
                {
                    Vector3 a=points[i-1], b=points[i];
                    EffectPreviewBeamGeometry.Ribbon(a,b,.183f*power,ArcTraceGeometry.Halo[shade],.006f);
                    EffectPreviewBeamGeometry.Ribbon(a,b,.067f*power,ArcTraceGeometry.Inner[shade],.007f);
                    EffectPreviewBeamGeometry.Ribbon(a,b,.031f*power,ArcTraceGeometry.Core[shade],.008f);
                }
            }
            if (contact && ContactResolved && Contact!=null)
            {
                PilotArt.ArcPulse(End,power*pulse);
                EffectPreviewBeamGeometry.Disk(End,.22f*power,ArcTraceGeometry.Halo[shade],.009f);
                EffectPreviewBeamGeometry.Disk(End,.092f*power,ArcTraceGeometry.Core[shade],.010f);
            }
            return true;
        }

        private const int Lifetime=ArcTraceMapComponent.LifetimeTicks;
    }
}
