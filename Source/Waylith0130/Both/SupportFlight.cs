using System;
using UnityEngine;
using Verse;

namespace SEAFHD2.CE
{
    // One transient cursor lives on each missile. Deposited smoke remains in
    // map space. Steering cannot rotate a prior segment or another tube's jet.
    internal struct SupportFlight
    {
        internal const float Nozzle = .20f;
        Vector3 last, offset;
        int tick, mapId;
        float distance;
        bool ready;

        internal void Begin(Thing body, Vector3 muzzle, Vector3 heading)
        {
            last = muzzle.Yto0();
            offset = last + heading * Nozzle - body.DrawPos.Yto0();
            tick = GenTicks.TicksGame;
            mapId = body.Map.uniqueID;
            ready = true;
        }

        internal Vector3 Center(Vector3 native) => native + offset;

        internal void Sample(Thing body, Vector3 facing, int age, bool guided)
        {
            if (!body.Spawned || body.Destroyed || !guided && PilotTiming.Motor(age-1)<=0) return;
            int now = GenTicks.TicksGame;
            if (ready && now==tick) return;
            // Decay the muzzle correction once, even for a rocket doubling
            // back. From tick six onward this is the native draw position.
            if (!ready || tick+1!=now || mapId!=body.Map.uniqueID) offset=Vector3.zero;
            else if (age>0 && age<=6) offset *= (6-age)/(float)(7-age);
            else offset=Vector3.zero;
            Vector3 tip = Center(body.DrawPos).Yto0() - facing * Nozzle;
            if (!QuasarPresentation.Finite(tip) || facing.sqrMagnitude<.5f)
            {
                ready=false;
                return;
            }
            Vector3 from=last;
            float length=(tip-from).magnitude;
            bool join = ready && tick+1==now && mapId==body.Map.uniqueID && length<2.5f;
            // Never bridge a load, teleport, change of map, or missing tick.
            distance = join ? Mathf.Min(2f,distance+length) : 2f;
            tick=now;
            last=tip;
            mapId=body.Map.uniqueID;
            ready=true;
            if (join && length>.002f && body.Map==Find.CurrentMap)
                body.Map.GetComponent<PilotFx>()?.Wake(from,tip,body.thingIDNumber,age,guided?.74f:1f);
        }

        internal void Draw(Thing body, Vector3 center, Vector3 facing, int age, bool guided)
        {
            if (!ready || age<1 || tick!=GenTicks.TicksGame || facing.sqrMagnitude<.5f ||
                !PilotFx.Visible(body.Map,center)) return;
            float gain = guided ? .9f : PilotTiming.Motor(age);
            if(gain<=0 || distance<=.02f) return;
            var nozzle=center-facing*Nozzle;
            PilotArt.Motor(nozzle,facing,gain,body.thingIDNumber+age*73,distance,guided?.73f:1f);
            var fx=body.Map.GetComponent<PilotFx>();
            if(fx!=null) { fx.Motors++; fx.LastMotor=nozzle; }
        }
    }

#if LITE_CE
    public partial class Projectile_GuidedMissileCE
#else
    public sealed partial class Projectile_GuidedMissileVanilla
#endif
    {
        internal SupportFlight exhaust;
        // CE's ExactRotation is the initial firing solution. DrawRotation is
        // recomputed after steering, from the same movement used for the body.
        Vector3 NozzleHeading =>
#if LITE_CE
            (DrawRotation*Vector3.forward).Yto0().normalized;
#else
            (ExactRotation*Vector3.forward).Yto0().normalized;
#endif
        void SampleExhaust()
        {
            if (!Spawned || landed || def.defName!=PilotGun.Missile) return;
            try { exhaust.Sample(this,NozzleHeading,age,true); }
            catch(Exception e){ PilotFx.Warn(e); }
        }
#if LITE_CE
        public override void DrawAt(Vector3 drawLoc,bool flip=false)
#else
        protected override void DrawAt(Vector3 drawLoc,bool flip=false)
#endif
        {
            bool active=Spawned && !landed && def.defName==PilotGun.Missile;
            var center=active?exhaust.Center(drawLoc):drawLoc;
            base.DrawAt(center,flip);
            if(!active) return;
            try { exhaust.Draw(this,center,NozzleHeading,age,true); }
            catch(Exception e){ PilotFx.Warn(e); }
        }
    }

#if !LITE_CE
    // CE's nine rocket rounds already inherit ProjectileFleck. Only vanilla
    // needs a flight renderer here. Keep its native impact and save format.
    public sealed class Projectile_RecoillessFlight : Projectile_BallisticExplosive
    {
        internal SupportFlight exhaust;
        Vector3 NozzleHeading => (ExactRotation*Vector3.forward).Yto0().normalized;
        protected override void TickInterval(int delta)
        {
            base.TickInterval(delta);
            if (!Spawned || landed) return;
            try { exhaust.Sample(this,NozzleHeading,FlightTicks,false); }
            catch(Exception e){ PilotFx.Warn(e); }
        }
        protected override void DrawAt(Vector3 drawLoc,bool flip=false)
        {
            var center=exhaust.Center(drawLoc);
            base.DrawAt(center,flip);
            if(!Spawned || landed) return;
            try { exhaust.Draw(this,center,NozzleHeading,FlightTicks,false); }
            catch(Exception e){ PilotFx.Warn(e); }
        }
    }
#endif
}
