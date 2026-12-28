using RimWorld;
using UnityEngine;
using Verse;

namespace SEAFHD2.CE
{
    internal static class FireSector
    {
        internal static Vector3 Direction(float yaw) =>
            new Vector3(Mathf.Sin(yaw * Mathf.Deg2Rad), 0, Mathf.Cos(yaw * Mathf.Deg2Rad));

        internal static float Heading(Pawn p, Pawn mark) => (mark.TrueCenter() - p.TrueCenter()).AngleFlat();

        internal static bool Hostile(Pawn p, Pawn mark) =>
            mark != null && mark != p && mark.Spawned && mark.Map == p.Map && !mark.Dead && !mark.Downed
            && !mark.Position.Fogged(p.Map) && !mark.IsPsychologicallyInvisible() && !mark.IsHiddenFromPlayer()
            && !mark.IsPrisonerOfColony && mark.HostileTo(p);

        internal static bool Intended(Pawn p, Pawn mark, Verb v) =>
            Hostile(p, mark) && !p.Position.AdjacentTo8WayOrInside(mark.Position)
            && !p.mindState.MeleeThreatStillThreat && v != null
            && p.Position.DistanceToSquared(mark.Position) <= v.EffectiveRange * v.EffectiveRange
            && v.CanHitTarget(mark) && Clear(p, mark.Position) && NativeFire.Line(p, v, mark);

        internal static bool Inside(float center, float yaw, int arc) =>
            Mathf.Abs(Mathf.DeltaAngle(center, yaw)) <= arc * .5f + .001f;

        // Do not inherit suppression's ability to shoot at a remembered cell through a wall.
        private static bool Clear(Pawn p, IntVec3 cell) =>
            cell.InBounds(p.Map) && !cell.Fogged(p.Map) && !cell.Filled(p.Map)
            && GenSight.LineOfSight(p.Position, cell, p.Map);

        internal static Pawn Next(Pawn p, Verb verb, float center, int arc, float yaw)
        {
            Pawn best = null;
            float turn = 181f;
            foreach (Pawn candidate in p.Map.mapPawns.AllPawnsSpawned)
            {
                if (!Hostile(p, candidate)) continue;
                float angle = Heading(p, candidate);
                if (!Inside(center, angle, arc)) continue;
                float distance = Mathf.Abs(Mathf.DeltaAngle(yaw, angle));
                if (distance > turn || (distance == turn && best != null && candidate.thingIDNumber >= best.thingIDNumber))
                    continue;
                if (!Intended(p, candidate, verb)) continue;
                turn = distance;
                best = candidate;
            }
            return best;
        }

        // Cover the angular gap between consecutive emissions, even for a slow shotgun.
        // Check the real target and the moving line independently. A friendly entering
        // this corridor releases the trigger before any reservation or projectile.
        internal static bool Safe(Pawn gunner, Pawn target, Verb v, float previous, float yaw, float extra)
        {
            Vector3 source = gunner.TrueCenter();
            float reach = (target.TrueCenter() - source).Yto0().magnitude;
            float sweep = Mathf.DeltaAngle(previous, yaw);
            int samples = Mathf.Max(1, Mathf.CeilToInt(2f * reach * Mathf.Abs(sweep) * Mathf.Deg2Rad));
            IntVec3 last = IntVec3.Invalid;
            for (int i = 0; i <= samples; i++)
            {
                IntVec3 cell = (source + reach * Direction(previous + sweep * i / samples)).ToIntVec3();
                if (cell != last && cell != target.Position && !Clear(gunner, cell)) return false;
                last = cell;
            }
            if (last != target.Position && !NativeFire.Line(gunner, v, last)) return false;
            float angle = Mathf.Min(80f, extra + NativeFire.BaseCone(v) + Mathf.Abs(sweep) * .5f);
            float slope = Mathf.Tan(angle * Mathf.Deg2Rad);
            Vector3 axis = Direction(previous + sweep * .5f);
            float range = v.EffectiveRange;
            foreach (Pawn other in gunner.Map.mapPawns.AllPawnsSpawned)
            {
                if (other == target || other == gunner || other.Dead || !other.Spawned ||
                    (other.HostileTo(gunner) && !other.IsPrisonerOfColony)) continue;
                // Include the next step of moving allies, neutrals and non-combatants.
                if (Crosses(other.Position, gunner, axis, slope, range) ||
                    (other.pather?.Moving == true && Crosses(other.pather.nextCell, gunner, axis, slope, range)))
                    return false;
            }
            return true;
        }

        private static bool Crosses(IntVec3 cell, Pawn gunner, Vector3 axis, float slope, float range)
        {
            if (!cell.InBounds(gunner.Map)) return false;
            IntVec3 d = cell - gunner.Position;
            float forward = d.x * axis.x + d.z * axis.z;
            return forward > 0f && forward <= range + .5f &&
                Mathf.Abs(d.x * axis.z - d.z * axis.x) <= .8f + slope * forward &&
                GenSight.LineOfSight(gunner.Position, cell, gunner.Map);
        }

        internal static void Preview(Pawn p, LocalTargetInfo hover, JobDriver_ContinuousFire active, float range, int arc)
        {
            Vector3 from = p.TrueCenter();
            from.y = AltitudeLayer.MetaOverlays.AltitudeFor();
            if (!hover.IsValid && active == null) return;
            float angle = hover.IsValid ? (hover.CenterVector3 - from).AngleFlat() : active.Center;
            if (active != null && Inside(active.Center, angle, arc)) angle = active.Center;
            Vector3 prev = from;
            for (int i = 0; i <= 24; i++)
            {
                Vector3 point = from + range * Direction(angle + arc * (i / 24f - .5f));
                GenDraw.DrawLineBetween(prev, point, SimpleColor.Yellow, .06f);
                prev = point;
            }
            GenDraw.DrawLineBetween(prev, from, SimpleColor.Yellow, .06f);
            if (active != null) GenDraw.DrawLineBetween(from, from + range * Direction(active.Yaw), SimpleColor.White, .04f);
        }
    }
}
