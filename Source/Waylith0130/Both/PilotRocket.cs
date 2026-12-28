using RimWorld;
using UnityEngine;
using Verse;
#if LITE_CE
using NativeRocket = CombatExtended.BulletCE;
#else
using NativeRocket = SEAFHD2.CE.Projectile_SealedExplosive;
#endif

namespace SEAFHD2.CE
{
    // Same native body, flight and payload. Do not change CE fuelTicks or
    // acceleration. Trail segments end at positions the rocket actually visited.
    public sealed class Projectile_PilotRocket : NativeRocket
    {
        Vector3 nozzle, entry, axis, launchAxis;
        bool ready;
        internal void Begin(Vector3 front,Vector3 bearing)
        {
            entry = nozzle = front.Yto0();
            axis = launchAxis = bearing;
            ready = true;
        }
        Vector3 Facing()
        {
#if LITE_CE
            return (DrawRotation*Vector3.forward).Yto0().normalized;
#else
            return (ExactRotation*Vector3.forward).Yto0().normalized;
#endif
        }
        void Track()
        {
            try { Sample(); }
            catch (System.Exception e) { PilotFx.Warn(e); }
        }
        void Sample()
        {
            if (!Spawned || landed || PilotTiming.Motor(FlightTicks-1)<=0) return;
            var point = DrawPos.Yto0();
            if (!ready)
            {
                // Recover only the live motor after a load. Never draw a long
                // segment back to the shooter or repeat a rear discharge.
                axis = launchAxis = Facing();
                entry = nozzle = point - axis * .21f;
                ready = true;
                return;
            }
            var facing=Facing();
            var tail=point - facing*.21f;
            var step=(tail-nozzle).Yto0();
            if (step.sqrMagnitude < .0001f || Vector3.Dot(step,axis) <= 0) return;
            if (step.sqrMagnitude <= 16f && Map == Find.CurrentMap)
                Map.GetComponent<PilotFx>()?.Wake(nozzle,tail,thingIDNumber,FlightTicks);
            axis = facing;
            nozzle = tail;
        }
#if LITE_CE
        public override void Tick() { base.Tick(); Track(); }
        public override void DrawAt(Vector3 drawLoc, bool flip=false)
#else
        protected override void TickInterval(int delta) { base.TickInterval(delta); Track(); }
        protected override void DrawAt(Vector3 drawLoc, bool flip=false)
#endif
        {
            if (landed || !Spawned) return;
            if (ready && FlightTicks < 4 && Vector3.Dot((drawLoc-entry).Yto0(),launchAxis) < .14f) return;
            base.DrawAt(drawLoc,flip);
            float power = PilotTiming.Motor(FlightTicks);
            if (!ready || power<=0 || axis.sqrMagnitude < .5f || !PilotFx.Visible(Map,drawLoc)) return;
            var facing=Facing();
            Vector3 outlet = drawLoc - facing * .21f;
            float clearance = Vector3.Dot((outlet-entry).Yto0(),launchAxis);
            if (clearance<.02f) return;
            PilotArt.Motor(outlet,facing,power,thingIDNumber+FlightTicks*73,clearance);
            var fx = Map.GetComponent<PilotFx>();
            if (fx==null) return;
            fx.Motors++;
            fx.LastMotor = outlet;
        }
    }
}
