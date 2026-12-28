using UnityEngine;
using Verse;
using static SEAFHD2.CE.PilotTiming;

namespace SEAFHD2.CE
{
    internal static partial class PilotArt
    {
        static readonly Color cloudGrey=new Color(.86f,.866f,.87f);
        static Color Dust(PilotSurface material) => material switch
        {
            PilotSurface.Water => new Color(.72f,.91f,1f),
            PilotSurface.Wood => new Color(.81f,.61f,.39f),
            PilotSurface.Stone => new Color(.75f,.72f,.69f),
            PilotSurface.Steel => new Color(.83f,.84f,.9f),
            _ => new Color(.82f,.63f,.43f)
        };

        internal static void Render(PilotMark e, int age, float sun)
        {
            float t=age/(float)e.life, fade=Fade(t);
            int k=e.seed;
            Vector3 p=e.p, d=e.dir;
            switch(e.kind)
            {
                case PilotEvent.Wake:
                    float len=d.magnitude, yaw=d.AngleFlat();
                    p+=d*.5f+new Vector3((Noise(k)-.5f)*.42f,0,.18f+.34f*Noise(k+1))*t;
                    float w=e.power*(.235f+.78f*t)*(.87f+.29f*Noise(k+2));
                    Color air=Color.Lerp(cloudGrey*sun,new Color(1,.85f,.59f),Bell(age/2.4f));
                    Paint(ash,p,w,len*1.92f+.43f*t,yaw,air,.78f*fade);
                    Paint(smoke,p,w*.52f,len*2.04f,yaw,air,.66f*fade*fade);
                    return;
                case PilotEvent.Backblast:
                case PilotEvent.Bell:
                case PilotEvent.Tube:
                    bool bell=e.kind==PilotEvent.Bell, tube=e.kind==PilotEvent.Tube;
                    float reach=e.power, scale=bell?1.32f:tube?.62f:1f;
                    if (age<(tube?7:10))
                    {
                        float j=Fade(age/(tube?6.5f:9.7f));
                        Bloom(p,.82f*scale,gold,1.08f*j);
                        for (int i=-1;i<=1;i++)
                        {
                            var a=d.RotatedBy((bell?18:tube?10:13)*i);
                            float l=reach*(i==0?.99f:.71f)*(.58f+.42f*j);
                            Gas(p,a,l,Mathf.Min(l*.8f,scale*(i==0?.58f:.41f)),j*.9f);
                        }
                    }
                    float rise=Grow((age+1)*.2f);
                    if (e.surface==PilotSurface.Air) return;
                    for (int i=0;i<7;++i)
                    {
                        int s=k+157*i;
                        Vector3 a=d.RotatedBy(10*(i-3)+7*(Noise(s)-.5f));
                        float width=Mathf.Min(reach*.7f,(.21f+.47f*rise+.42f*t)*(.76f+.41f*Noise(s+1)));
                        width*=scale;
                        float dist=(reach-width*.52f)*(.56f+.44f*Noise(s+2))*rise;
                        var at=p+a*dist+Vector3.forward*(t*.16f);
                        Paint(ash,at,width,width*1.14f,a.AngleFlat(),Dust(e.surface)*Mathf.Lerp(sun,1,fade*.61f),.77f*fade);
                    }
                    return;
                case PilotEvent.Gas:
                    float plume=.14f+.50f*e.power;
                    for (int i=-1;i<=1;i++)
                    {
                        if (e.power<.5f && i!=0) continue;
                        var a=d.RotatedBy(i*(e.power>.8f?95:35));
                        var at=p+a*(.38f+Noise(k+i)*.56f)*plume*Grow(age*.27f)+Vector3.forward*(t*.22f);
                        float size=plume*(.52f+.96f*t);
                        Paint(smoke,at,size,size*1.43f,a.AngleFlat(),cloudGrey*Mathf.Lerp(sun,1,Bell(age/4f)),.65f*fade);
                    }
                    return;
                case PilotEvent.Vent:
                    // Successive curls peel up from a fixed muzzle location.
                    for (int i=0;i<7;++i)
                    {
                        float v=(age-i*5)/45f;
                        if (v<0 || v>=1) continue;
                        int s=k+i*79;
                        float lift=v*(.63f+.68f*e.power);
                        float curl=(Mathf.Sin(v*7.6f+i*.54f)*.09f+Noise(s)*.25f)*Grow(v*4);
                        var at=p+d*(v*.18f)+new Vector3(curl,0,lift);
                        float width=(.105f+.43f*v)*(.78f+.48f*Noise(s+1));
                        Paint(smoke,at,width,width*1.61f,17*Mathf.Sin(v*7+i*.33f),cloudGrey*(.22f+.78f*sun),
                            (.23f+.40f*e.power)*Fade(v)*Grow(v*15));
                    }
                    return;
                case PilotEvent.JetGas:
                case PilotEvent.LauncherGas:
                    Propellant(e,age,sun);
                    return;
                case PilotEvent.SmallBlast:
                case PilotEvent.GrenadeBlast:
                case PilotEvent.ShapedBlast:
                case PilotEvent.FuseBlast:
                    ShellBurst(e,age,sun);
                    return;
                case PilotEvent.Frag:
                case PilotEvent.HighExplosive:
                case PilotEvent.ImpactGrenade:
                case PilotEvent.Incendiary:
                case PilotEvent.SmokeVent:
                case PilotEvent.StunPulse:
                    ThrowEffect(e,age,sun);
                    return;
                case PilotEvent.EMP:
                case PilotEvent.SmokeShell:
                case PilotEvent.ArcShell:
                    UtilityPulse(e,age,sun);
                    return;
                case PilotEvent.ShotCloud:
                    ShotCloud(e,age,sun);
                    break;
                case PilotEvent.Pellets:
                case PilotEvent.Soft:
                case PilotEvent.Amber:
                    ShotDust(e,age,sun);
                    break;
                case PilotEvent.Pistol:
                case PilotEvent.Suppressor:
                case PilotEvent.Cylinder:
                    CompactSmoke(e,age,sun);
                    return;
                case PilotEvent.RiflePuff:
                case PilotEvent.RifleDrift:
                case PilotEvent.Pressure:
                    RifleSmoke(e,age,sun);
                    return;
                case PilotEvent.PressureHit:
                case PilotEvent.Impact:
                    Strike(e,age,sun);
                    return;
                case PilotEvent.Rocket:
                case PilotEvent.Shell:
                    Burst(e,age,sun);
                    return;
            }
        }

        static void Strike(PilotMark e,int age,float sun)
        {
            if (e.surface==PilotSurface.Air) return;
            float t=age/(float)e.life, f=Fade(t), s=e.power;
            bool water=e.surface==PilotSurface.Water;
            bool steelHit=e.surface==PilotSurface.Steel;
            bool hard=e.kind!=PilotEvent.PressureHit && (steelHit || e.surface==PilotSurface.Stone);
            Vector3 p=e.p;
            Color dust=Dust(e.surface)*sun;
            if(hard && age<6) Bloom(p,.7f*s,gold,1.65f*Bell(age/2.55f));
            float size=(.18f+.48f*Grow(t*4f))*s;
            Paint(ash,p+Vector3.forward*.35f*t,size,size*(water?1.83f:1.07f),e.seed%90,dust,(steelHit?.48f:.83f)*f);
            if (age>=15) return;
            for(int i=0;i<(steelHit?5:3);i++)
            {
                int k=e.seed+i*157;
                var v=(-e.dir).RotatedBy((Noise(k)-.5f)*152);
                float a=age/15f;
                var pos=p+v*(.31f+.60f*Noise(k+1))*s*Grow(a*2.85f)
                    +Vector3.forward*(a*(1-a)*(water?2.8f:1.14f));
                if (hard) Spark(pos,v,.025f*s,.17f*s,gold,Fade(a)*.94f);
                else Paint(chip,pos,.057f*s,.095f*s,(i*77+age*12)%180,dust,Fade(a));
            }
        }

        static void Burst(PilotMark e,int age,float sun)
        {
            int k=e.seed;
            bool rocket=e.kind==PilotEvent.Rocket, air=e.surface==PilotSurface.Air, water=e.surface==PilotSurface.Water;
            float rise=Grow((age+1)*.185f), flash=Bell(age/(rocket?3.8f:3.3f)), burn=Bell(age/(rocket?8.1f:6.8f));
            bool compact=e.kind==PilotEvent.SmallBlast;
            float scale=Mathf.Clamp(e.power,compact?.50f:.65f,2.9f);
            if(compact){flash*=.80f;burn*=.84f;}
            float t=age/(float)e.life, f=Fade((t-.11f)/.89f);
            Vector3 p=e.p, d=e.dir;
            Vector3 shove=d*(rocket?.39f:.23f)*rise*scale;
            Color haze=Dust(e.surface)*Mathf.Lerp(sun,1,burn);
            if (age<15)
            {
                float diameter=(.36f+2.35f*rise)*scale;
                Paint(rim,p,diameter,diameter*(water?.67f:.9f),0,water?haze:Color.white,(water?.85f:.54f)*Fade(age/14f));
                Bloom(p,scale*3.75f,orange,1.39f*flash);
                Bloom(p,scale*1.93f,hot,2.68f*flash);
                float core=(.65f+rise*.79f)*scale;
                Paint(flame,p+shove,core,core*(rocket?1.73f:1.21f),d.AngleFlat(),Color.white,burn);
                for(int i=0;i<4;i++)
                {
                    int seed=k+i*193;
                    Vector3 point=d.RotatedBy(i*90+Noise(seed)*41);
                    float l=core*(.35f+.32f*Noise(seed+1));
                    Paint(flame,p+point*l*.27f,l*.71f,l,point.AngleFlat(),Color.white,burn*.93f);
                }
            }
            if (!air)
                for (int i=0;i<6;i++)
                {
                    int seed=k+283*i;
                    Vector3 ray=Vector3.forward.RotatedBy(i*60+Noise(seed)*41);
                    float w=scale*(.44f+.73f*rise+.23f*t)*(.79f+.41f*Noise(seed+1));
                    var at=p+shove+ray*(.45f+.48f*Noise(seed+2))*scale*rise;
                    float lift=(water?.63f:.3f)*scale*rise;
                    Paint(ash,at+Vector3.forward*lift,w,w+lift,ray.x*32,haze,.88f*f);
                }
            if (!water)
                for(int i=0;i<3;i++)
                {
                    float w=scale*(.35f+.78f*rise+.38f*Noise(k+143*i));
                    Vector3 at=p+shove*(i*.57f)+new Vector3((Noise(k-i)-.5f)*rise*(compact?Mathf.Min(scale,1f):1f),0,(.15f*i*rise+.67f*t)*scale);
                    var shade=Color.Lerp(new Color(.51f,.49f,.46f)*sun,new Color(1,.62f,.21f),burn);
                    Paint(smoke,at,w,w*1.21f,k%90+47*i,shade,.83f*f);
                }
            if (age>=26) return;
            for(int i=0;i<11;i++)
            {
                int seed=k+319*i;
                float a=age/(16f+10f*Noise(seed));
                if (a>=1) continue;
                bool ember=i<6 && !water;
                if (!ember && air) continue;
                float yaw=rocket && i<5 ? (Noise(seed+1)-.5f)*113 : i*67+24*Noise(seed+1);
                Vector3 v=d.RotatedBy(yaw);
                var pos=p+v*scale*(.85f+.93f*Noise(seed+2))*Grow(a*3.3f)+Vector3.forward*(a*(1-a)*1.86f);
                if (ember) Spark(pos,v,.042f,.10f+.19f*Fade(a),gold,Fade(a));
                else Paint(chip,pos,.072f,.11f,(i*83+age*16)%180,haze,Fade(a));
            }
        }
    }
}
