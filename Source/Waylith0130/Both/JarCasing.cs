using RimWorld;
using UnityEngine;
using Verse;
using static SEAFHD2.CE.PilotTiming;

namespace SEAFHD2.CE
{
    // CE creates the fleck synchronously on a successful shot. The last
    // launch on this map supplies the receiver, never a later recoil pose.
    internal readonly struct JarPort
    {
        internal readonly Vector3 point, axis;
        internal readonly int tick, seed;
        internal JarPort(Vector3 p,Vector3 d,int id)
        {
            point=p; axis=d; tick=GenTicks.TicksGame; seed=id;
        }

#if !LITE_CE
        internal void Eject(Map map)
        {
            if(!point.ShouldSpawnMotesAt(map) || map.moteCounter.SaturatedLowPriority)return;
            var def=DefDatabase<FleckDef>.GetNamed("SEAFHD2_JarCasing");
            Rand.PushState(seed);
            try
            {
                var data=FleckMaker.GetDataStatic(point,map,def);
                data.airTimeLeft=.356f+.083f*Noise(seed);
                map.flecks.CreateFleck(data);
            }
            finally { Rand.PopState(); }
        }
#endif
    }

    // Only this def uses the system. Leave CE's visibility, saturation,
    // randomized flight time, collision, landing sound and filth path intact.
    public sealed class JarCaseSystem : FleckSystemBase<JarCasing>
    {
        public JarCaseSystem(FleckManager manager) : base(manager) { }
        public override void CreateFleck(FleckCreationData data)
        {
            var port=parent.parent.GetComponent<PilotFx>().Case;
            if(port.tick==GenTicks.TicksGame && port.axis.sqrMagnitude>.5f &&
                (port.point-data.spawnPosition).Yto0().sqrMagnitude<2.25f)
            {
                data.spawnPosition=port.point.WithY(data.spawnPosition.y);
                float hand=port.axis.x<0?-1:1;
                float duration=Mathf.Max(.1f,data.airTimeLeft??.35f);
                // A tumbling blackened sleeve arcs clear of the action.
                // The ground path stays on the shooter's side of the bore.
                var slide=port.axis*(.08f+.16f*Noise(port.seed+13))+
                    Vector3.back*(.49f+.24f*Noise(port.seed+27));
                data.velocityAngle=slide.AngleFlat();
                data.velocitySpeed=slide.magnitude/duration;
                data.rotation=port.axis.AngleFlat()-hand*6;
                data.rotationRate=-hand*(280+72*Noise(port.seed+7))/duration;
            }
            data.scale=.207f;
            base.CreateFleck(data);
        }
    }

    // Use the game's own thrown-fleck simulation for flight and landing.
    // Match its projected arc to each individual case's native airtime.
    public struct JarCasing : IFleck
    {
        FleckThrown sleeve;
        public void Setup(FleckCreationData data)
        {
            sleeve.Setup(data);
            sleeve.archHeight=1.12f;
            sleeve.archDuration=sleeve.airTimeLeft;
        }
        public bool TimeInterval(float seconds,Map map)=>sleeve.TimeInterval(seconds,map);
        public Vector3 GetPosition()=>sleeve.GetPosition();
        public void Draw(DrawBatch batch)=>sleeve.Draw(batch);
    }
}
