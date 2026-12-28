using UnityEngine;
using Verse;
using static SEAFHD2.CE.PilotTiming;

namespace SEAFHD2.CE
{
    internal static partial class PilotArt
    {
        // A brief kick at the bore. The jet on the JAR projectile starts at
        // its own nozzle and never stretches across the gap to the muzzle.
        internal static void Impulse(string name,Vector3 tip,Vector3 d,int age,int seed)
        {
            bool jet=name==Ordnance.Jar;
            float gain=Fade(age/(float)Ordnance.FlashLife(name));
            float len=(jet?.196f:.23f)*(.85f+.28f*Noise(seed))*(.57f+.43f*gain);
            Gas(tip,d,len,jet?.131f:.19f,(jet?.95f:.57f)*gain);
            Bloom(tip,jet?.44f:.56f,jet?orange:gold,(jet?.56f:.45f)*gain);
            if(!jet)return;
            for(int side=-1;side<=1;side+=2)
            {
                var v=d.RotatedBy(side*(45+Noise(seed+side)*19));
                Gas(tip,v,.61f*len,.073f,.85f*gain);
            }
        }

        static void Propellant(PilotMark e,int age,float sun)
        {
            bool jet=e.kind==PilotEvent.JetGas;
            float t=age/(float)e.life, rise=Grow((age+1)*(jet?.30f:.20f));
            Color haze=Color.Lerp(cloudGrey*sun,new Color(1,.85f,.65f),Bell(age/2.5f));
            for(int i=0;i<(jet?3:5);i++)
            {
                int k=e.seed+271*i;
                float yaw=(i-(jet?1:2))*(jet?37:21)+15*(Noise(k)-.5f);
                Vector3 ray=e.dir.RotatedBy(yaw);
                float reach=(jet?.46f:.76f)*(.48f+.52f*Noise(k+1))*rise;
                float w=(jet?.42f:.67f)*(.25f+.53f*rise+.56f*t)*(.74f+.32f*Noise(k+2));
                Vector3 p=e.p+ray*reach+Vector3.forward*((jet?.18f:.37f)*t);
                Paint(smoke,p,w,w*1.38f,ray.AngleFlat(),haze,(jet?.36f:.78f)*Fade(t));
            }
        }

        // Use the radius and final cell supplied by the native explosion.
        // The shaped charge gets a short axial spall fan. Timed bursts have
        // no contact dust or debris and shed falling sparks in open air.
        static void ShellBurst(PilotMark e,int age,float sun)
        {
            Burst(e,age,sun);
            bool shaped=e.kind==PilotEvent.ShapedBlast, airborne=e.kind==PilotEvent.FuseBlast;
            if(!(shaped || airborne) || age>=17 || e.surface==PilotSurface.Water)return;
            float radius=Mathf.Min(e.power,2.9f);
            if(shaped && age<6)
                Gas(e.p,e.dir,radius*.96f,radius*.24f,Fade(age/6f));
            for(int i=0;i<(shaped?6:9);i++)
            {
                int k=e.seed+i*151;
                float a=age/(11f+Noise(k)*6);
                if(a>=1)continue;
                var v=(shaped?e.dir:Vector3.back).RotatedBy((Noise(k+1)-.5f)*(shaped?53:155));
                float distance=(.58f+.60f*Noise(k+2))*radius*Grow(a*3.6f);
                var p=e.p+v*distance;
                if(airborne)p.z-=.39f*a*a;
                Spark(p,v,.029f,.10f+.26f*Fade(a),gold,.89f*Fade(a));
            }
        }

        static void UtilityPulse(PilotMark e,int age,float sun)
        {
            float t=age/(float)e.life, fade=Fade(t);
            if(e.kind==PilotEvent.SmokeShell)
            {
                // Only the initial cold vent. The game's smoke grid owns
                // sustained density, drift, dispersal and obstruction.
                float grow=Grow((age+1)*.21f);
                for(int i=0;i<6;i++)
                {
                    int k=e.seed+i*283;
                    var dir=Vector3.forward.RotatedBy(i*60+Noise(k)*27);
                    float w=(.33f+.78f*grow+.38f*t)*(.85f+.42f*Noise(k+1));
                    var at=e.p+dir*(.41f+.4f*Noise(k+2))*grow+Vector3.forward*.38f*t;
                    Paint(smoke,at,w,w*1.36f,dir.AngleFlat(),cloudGrey*sun,.98f*fade);
                }
                return;
            }
            bool arc=e.kind==PilotEvent.ArcShell;
            Color cold=arc?new Color(.29f,.78f,1):new Color(.43f,.38f,1);
            Bloom(e.p,arc?1.46f:2.34f,cold,1.8f*fade);
            Bloom(e.p,arc?.62f:1.14f,Color.white,1.9f*Bell(age/3f));
            // The arc renderer already draws resolved contacts. Do not add
            // random branches that could be mistaken for more targets.
            if(arc)return;
            float radius=e.power*Grow((age+1)*.245f);
            float diam=2.30f*radius;
            Paint(rim,e.p,diam,diam,0,new Color(.52f,.76f,1),.86f*fade);
            for(int i=0;i<10;i++)
            {
                int k=e.seed+97*i+age/3;
                var v=Vector3.forward.RotatedBy(i*36+Noise(k)*22);
                var p=e.p+v*radius;
                var spark=v.RotatedBy(74+Noise(k+1)*44);
                Spark(p,spark,.034f,.16f+.24f*Noise(k+2),cold,.85f*fade);
            }
        }
    }
}
