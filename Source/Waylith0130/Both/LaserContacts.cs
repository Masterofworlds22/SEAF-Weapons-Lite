using RimWorld;
using UnityEngine;
using Verse;
using static SEAFHD2.CE.PilotTiming;

namespace SEAFHD2.CE
{
    // Lives on the existing sustained session. Every trace starts cold.
    // The projectile's actual impact may qualify that trace before damage
    // destroys the victim. Misses, arcs and shields never drill a surface.
    public sealed partial class CompSustainedBeam
    {
        private int contactGrade;
        internal void ObserveLaserHit(Pawn shooter, Thing hit)
        {
            if (!active || shooter != source || hit == null || hit.Map != sourceMap ||
                NativeTraceTick != GenTicks.TicksGame) return;
            var categories = hit.Stuff?.stuffProps?.categories;
            bool hard = hit is Pawn pawn ? pawn.RaceProps.IsMechanoid :
                hit is Building && (hit.def.building?.isNaturalRock == true ||
                    categories?.Contains(StuffCategoryDefOf.Metallic) == true ||
                    categories?.Contains(StuffCategoryDefOf.Stony) == true);
            contactGrade = hard ? 2 : 1;
        }

        private void DrawLaserEnds(Vector3 a, Vector3 b)
        {
            float size = parent.def.defName switch
            {
                "SEAFHD2_Weapon_LAS_7_Gun" => .64f,
                "SEAFHD2_Weapon_LAS_5_Gun" => .93f,
                "SEAFHD2_Weapon_LAS_98_Gun" => 1.46f,
                _ => 0
            };
            if (size <= 0) return;
            PilotArt.LaserEnds(sourceMap, a, b, size, contactGrade,
                parent.thingIDNumber, GenTicks.TicksGame);
        }
    }

    internal static partial class PilotArt
    {
        // Keep the original continuous white/yellow beam and its width.
        // Soft light at the lens, a small white spot at material contact
        // and short hot flecks thrown back towards the incident side.
        internal static void LaserEnds(Map map, Vector3 a, Vector3 b, float scale,
            int grade, int seed, int tick)
        {
            var d = (b-a).Yto0().normalized;
            var sun = new Color(1f,.77f,.17f);
            if (PilotFx.Visible(map,a))
            {
                Bloom(a, .43f*scale, sun,.56f);
                Bloom(a, .14f*scale, hot,.96f);
            }
            if (grade == 0 || !PilotFx.Visible(map,b)) return;
            float flicker = .91f + .17f*Noise(unchecked(seed+tick/2));
            Bloom(b,.98f*scale, gold,.49f*flicker);
            Bloom(b,.43f*scale, sun,1.24f*flicker);
            Bloom(b,.19f*scale, hot,1.78f);
            if (grade != 2 || scale < .8f) return;
            int count = scale > 1f ? 5 : 2;
            for (int i=0; i<count; i++)
            {
                // Stagger the flecks in simulation time. No frame-based
                // randomness and no particles left over at an old target.
                int clock = unchecked(tick+(seed&15)+i*5);
                int life = 8+i%3;
                int k = unchecked(seed*31+clock/life*97+i*131);
                float t = (clock%life+.5f)/life;
                float angle = (i%2==0 ? 1 : -1)*(22f+64f*Noise(k));
                var axis = (-d).RotatedBy(angle);
                float reach = (.23f+.39f*Noise(k+1))*scale;
                var p = b+axis*(.045f+reach*(1-(1-t)*(1-t)))+Vector3.forward*(.34f*t*(1-t)*scale);
                Spark(p,axis,.036f*scale,(.135f-.072f*t)*scale,gold,1.08f*Fade(t));
            }
        }
    }
}
