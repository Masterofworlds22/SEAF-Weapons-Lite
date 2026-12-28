using UnityEngine;
using Verse;

namespace SEAFHD2.CE
{
    public sealed partial class Projectile_PlasmaCE
    {
        // Presentation is deliberately transient. A restored projectile resumes at
        // its real position and must never attach to a second copy of the muzzle.
        private bool restoredVisual;
        private float displayRange = -1f;
        private bool Lobbed => def.defName == "SEAFHD2_Projectile_SG_8P_Base_Shot";

        private Vector3 VisualPoint()
        {
            // The radial worker uses map X/Z. In CE DrawPos adds height to Z,
            // even at impact. Project the same ground track in both backends,
            // with one bounded arc for the Punisher alone. Do not double lift.
            Vector3 p = ExactPosition.WithY(DrawPos.y);
            if (!Lobbed) return p;
#if LITE_CE
            Vector3 launch = new Vector3(origin.x, 0f, origin.y);
            if (displayRange < 0f)
            {
                displayRange = 0f;
                if (intendedTarget.IsValid)
                {
                    IntVec3 aim = intendedTarget.Cell;
                    if (aim.IsValid) displayRange = (aim.ToVector3Shifted() - launch).magnitude;
                }
            }
#else
            Vector3 launch = origin.Yto0();
            if (displayRange < 0f) displayRange = (destination.Yto0() - launch).magnitude;
#endif
            if (displayRange <= 4f) return p;
            float progress = Mathf.Clamp01((p.Yto0() - launch).magnitude / displayRange);
            float top = Mathf.Min(1.75f, (displayRange - 4f) * .17f);
            return p + Vector3.forward * (4f * progress * (1f - progress) * top);
        }
    }

    public sealed partial class PlasmaPresentationMapComponent
    {
        internal void DrawBolt(Vector3 position, Vector3 motion, PlasmaFlightStyle style, float scale)
        {
            if (!PilotFx.Visible(map,position) || !FlightPreviewDrawing.Finite(motion)
                || motion.sqrMagnitude < .000001f || scale <= .01f) return;
            PilotArt.PlasmaBolt(position, motion, style.bodyLength * scale, style.bodyWidth * scale);
            ++BodyDrawCount;
        }

        private void DrawPlasmaTrail(Trail trail, int tick)
        {
            PlasmaFlightStyle style = trail.Style;
            // Both outlines fit the same 1.14x envelope as the Sickle. The near
            // face of solid cover limits the head and the end of the last wake.
            trail.Departure.Resolve(map, style.bodyLength);
            float scale = trail.Departure.Length / style.bodyLength;
            if (scale <= .01f) return;
            int last = trail.Points.Count - 1;
            if (last < 0) return;
            if (PilotFx.Visible(map,trail.Departure.Point(trail.Points[0].Position,true)))
                trail.Departure.Flash(tick,style.bodyColor,Mathf.Min(.20f,style.bodyWidth * .7f) * scale);
            if (!trail.Finished && trail.Frame == Time.frameCount)
            {
                Vector3 head = trail.Departure.Point(trail.Head);
                Vector3 tangent = trail.Motion;
                for (int i=last; i>=0; --i)
                {
                    if ((trail.Head - trail.Points[i].Position).Yto0().sqrMagnitude < .00001f) continue;
                    var along = (head - trail.Departure.Point(trail.Points[i].Position)).Yto0();
                    if (along.sqrMagnitude > .00001f) tangent = along;
                    break;
                }
                DrawBolt(head,trail.Departure.Direction(trail.Head,tangent),style,scale);
            }

            float length = style.trailLength * scale;
            float remaining = length;
            for (int i=last; i>0 && remaining>0; --i)
            {
                var newer=trail.Points[i];
                var older=trail.Points[i-1];
                float age=(tick-older.Tick)/(float)style.trailTicks;
                if (age>=1f) break;
                Vector3 a=trail.Departure.Point(older.Position,true);
                Vector3 b=trail.Departure.End(newer.Position,trail.Finished && i==last);
                if (!trail.Departure.Forwards(a,b)) continue;
                Vector3 step=(b-a).Yto0();
                float n=Mathf.Min(step.magnitude,remaining);
                if (n<.00001f) continue;
                Vector3 tail=b-step.normalized*n;
                if (PilotFx.Visible(map,tail) && PilotFx.Visible(map,b))
                {
                    PilotArt.PlasmaWake(tail,b,style.trailWidth*scale,(1f-age)*remaining/length,style.trailColor);
                    ++TrailDrawCount;
                }
                remaining-=n;
            }
        }

        public override void MapComponentUpdate()
        {
            if ((trails.Count==0 && impacts.Count==0) || !MuzzlePose.Drawing(map)) return;
            int tick=GenTicks.TicksGame;
            try
            {
                foreach (Trail trail in trails) DrawPlasmaTrail(trail,tick);
                foreach (Flash impact in impacts)
                {
                    int t=tick-impact.Tick, life=impact.Lifetime;
                    if (t<0 || t>=life || !PilotFx.Visible(map,impact.Position)) continue;
                    float u=Mathf.Clamp01((t+1)/4f);
                    float front=impact.Radius*(1f-.78f*(1-u)*(1-u)*(1-u));
                    PilotArt.PlasmaBreak(impact.Position,front,t/(float)life,impact.Tick,impact.Style);
                    ++ImpactDrawCount;
                }
            }
            finally { PilotArt.Flush(); }
        }
    }
}
