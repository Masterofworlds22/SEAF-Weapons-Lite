using UnityEngine;
using Verse;

namespace SEAFHD2.CE
{
    // Fit the Sickle's warm body AND halo between the actual muzzle and a
    // nearby full cell. Never change flight, hit detection or the impact flash.
    internal struct SickleDeparture
    {
        private MuzzleDeparture normal;
        private Thing gun;
        private IntVec3 cell;
        private Vector3 origin, tip, axis;
        private float range, room, half;
        private bool resolved;
        internal float Length { get; private set; }

        internal SickleDeparture(Thing equipment, Vector3 from, LocalTargetInfo target) : this()
        {
            normal = new MuzzleDeparture(equipment, from);
            origin = from;
            gun = equipment;
            cell = target.IsValid ? target.Cell : IntVec3.Invalid;
        }

        internal void Resolve(Map map, float bodyLength)
        {
            if (resolved) return;
            resolved = true;
            Length = bodyLength;
            normal.Resolve(map, .57f * bodyLength);
            Thing weapon = gun;
            gun = null;
            if (!cell.IsValid || !cell.InBounds(map) || !cell.Filled(map) ||
                !MuzzlePose.TryGet(weapon,map,out var pose)) return;
            Vector3 center = cell.ToVector3Shifted();
            Vector3 lane = (center - origin).Yto0();
            if (lane.sqrMagnitude < .01f || lane.sqrMagnitude >= 4.5f*4.5f ||
                Vector3.Dot(lane.normalized,pose.forward) < .90f ||
                (pose.tip-origin).Yto0().sqrMagnitude >= 4f) return;
            tip = pose.tip.WithY(origin.y);
            Vector3 gap = (center-tip).Yto0();
            axis = gap.normalized;
            if (Vector3.Dot(axis,pose.forward) < .9f) return;
            range = Vector3.Dot(lane,axis);
            // Near face of the aimed square along this bore, with a small
            // clearance for filtered edges. Include the 1.14x outer halo.
            float face = .5f / Mathf.Max(Mathf.Abs(axis.x),Mathf.Abs(axis.z));
            room = Mathf.Max(0, gap.magnitude - face - .018f);
            Length = Mathf.Min(bodyLength, room * .72f);
            half = Length * .57f;
        }

        internal Vector3 Point(Vector3 native, bool tail=false)
        {
            if (range <= 0) return normal.Point(native,tail);
            float travel = Vector3.Dot((native-origin).Yto0(),axis);
            if (travel > range+.5f) return native;
            if (tail && travel < .001f) return tip;
            return (tip + axis*Mathf.Lerp(half,room-half,travel/range)).WithY(native.y);
        }
        internal Vector3 End(Vector3 native, bool finished)
        {
            if (!finished) return Point(native);
            if (range <= 0) return native;
            float travel = Vector3.Dot((native-origin).Yto0(),axis);
            return travel > range+.5f || travel < range-1f ? native :
                (tip + axis*room).WithY(native.y);
        }
        internal Vector3 Direction(Vector3 at,Vector3 motion) => range>0 ? axis : normal.Direction(at,motion);
        internal bool Forwards(Vector3 a,Vector3 b) => normal.Forwards(a,b);
        internal void Flash(int tick,Color color,float size) => normal.Flash(tick,color,size);
    }
}
