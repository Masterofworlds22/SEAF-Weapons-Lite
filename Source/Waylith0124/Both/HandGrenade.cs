using UnityEngine;
using Verse;
#if LITE_CE
using NativeGrenade = CombatExtended.ProjectileCE_Explosive;
#else
using NativeGrenade = Verse.Projectile_Explosive;
#endif

namespace SEAFHD2.CE
{
    // Only the six hand-thrown grenade defs use this renderer. Leave flight,
    // interception, fuse, save data and detonation to the native projectile.
    public sealed class Projectile_HandGrenade : NativeGrenade
    {
#if LITE_CE
        // CE computes time to ground *beyond* an upright target. A throw that
        // strikes that target can otherwise end halfway through its visual arc.
        private float throwRange;
        public override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            if (throwRange <= 0) throwRange = Range(origin, Destination, intendedTarget);
            float progress = landed ? 1f : Mathf.Clamp01(Vector2.Distance(origin, new Vector2(ExactPosition.x, ExactPosition.z)) / throwRange);
            RenderThrow(progress, throwRange);
#else
        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            RenderThrow(landed ? 1f : DistanceCoveredFractionArc, (destination - origin).Yto0().magnitude);
#endif
            Comps_PostDraw();
        }

        internal static float Range(Vector2 origin, Vector2 end, LocalTargetInfo target)
        {
            float distance = Vector2.Distance(origin, end);
            if (target.IsValid && !target.ThingDestroyed && target.Cell.IsValid)
            {
                Vector3 center = target.Cell.ToVector3Shifted();
                float toTarget = Vector2.Distance(origin, new Vector2(center.x, center.z));
                if (target.HasThing) toTarget -= .4f;
                if (toTarget > 0) distance = distance <= .01f ? toTarget : Mathf.Min(distance, toTarget);
            }
            return Mathf.Max(distance, .01f);
        }

        internal static float Rise(float t, float distance)
            => 4f * t * (1f - t) * Mathf.Min(2.35f, .22f * distance);

        private void RenderThrow(float t, float distance)
        {
            // Draw from the ground projection in both versions. CE's DrawPos
            // already incorporates a separate, gradual height adjustment.
            Vector3 ground = ExactPosition.WithY(def.Altitude);
            float height = Rise(t, distance);
            if (height > .02f)
            {
                float fade = height / 2.35f;
                FlightPreviewDrawing.Draw(PlasmaShapes.Disc, ground.WithY(ground.y - .001f),
                    Quaternion.identity, new Vector3(.24f + .045f * fade, 1, .115f + .025f * fade),
                    new Color(.025f, .022f, .018f, .42f - .22f * fade));
            }
            Graphics.DrawMesh(MeshPool.GridPlane(def.graphicData.drawSize), ground + Vector3.forward * height,
                Quaternion.AngleAxis(360f * t, Vector3.up), def.DrawMatSingle, 0);
        }
    }
}
