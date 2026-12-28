using UnityEngine;
using Verse;
using static SEAFHD2.CE.PilotTiming;

namespace SEAFHD2.CE
{
    internal static partial class PilotArt
    {
        // Widen from the point of origin, with narrow furrows that break
        // up toward the leading edge. One small shared mask, no per-throw textures.
        static readonly Material spray=Mask("Scatter",112,1,(x,z)=>{
            float t=(z+1)*.5f;
            float u=x/(.11f+.86f*t);
            float n=Field(u*4.2f,t*4.7f)+.64f*Field(u*11,t*13);
            float groove=Field(u*23,t*2)+.5f*Field(u*55,t*6);
            float edge=Fade((Mathf.Abs(u)+n*.38f-.27f)*1.26f);
            float length=Fade((t+.15f*n+.17f*groove-.46f)*2.06f);
            float grain=Field(x*41,t*78);
            float shade=Sat(.63f+.33f*groove+.24f*grain+.29f*n);
            return new Color(shade,shade,shade,edge*length*(1-Fade(t*6))*
                Sat(.81f+.52f*groove+.72f*n+.49f*grain)*Fade((t-.89f)*10));
        });

        // Shock's ridge is at 0.86 of the mask radius. Work in actual
        // detonation radii, without the thrust or forward spall of a shell.
        static void Front(Vector3 p,float radius,Color hue,float alpha)
        {
            float side=2f*radius/.86f;
            Paint(rim,p,side,side,0,hue,alpha);
        }

        static void ThrowEffect(PilotMark e,int age,float sun)
        {
            float t=age/(float)e.life;
            float r=e.power;
            switch(e.kind)
            {
                case PilotEvent.SmokeVent:
                    // A short cold vent at the canister. The dark outer
                    // volume, spread and persistence belong to BlindSmoke.
                    float swell=Grow((age+1)*.16f), fade=Fade(t);
                    for(int i=0;i<6;i++)
                    {
                        int k=e.seed+i*239;
                        Vector3 ray=Vector3.forward.RotatedBy(i*60+Noise(k)*42);
                        float w=r*(.11f+.28f*swell+.10f*t)*(.82f+.41f*Noise(k+1));
                        var at=e.p+ray*r*(.06f+.25f*Noise(k+2))*swell+Vector3.forward*r*t*.16f;
                        Paint(smoke,at,w,w*1.33f,ray.AngleFlat(),new Color(.94f,.97f,1)*sun,.98f*fade);
                    }
                    Paint(ash,e.p+Vector3.forward*.32f*t,r*.46f*swell,r*.4f,0,cloudGrey*sun,fade);
                    return;
                case PilotEvent.StunPulse:
                    // A single silver concussion with a bright core.
                    // Neither a lingering lamp nor branching EMP sparks.
                    float ring=r*Grow((age+1)*.37f);
                    var white=new Color(.84f,.96f,1);
                    Front(e.p,ring,white,.96f*Fade((t-.27f)/.73f));
                    Bloom(e.p,1.55f*r,new Color(.49f,.79f,1),1.44f*Bell(age/5.7f));
                    Bloom(e.p,.87f*r,white,2.95f*Bell(age/3.2f));
                    Paint(glow,e.p,1.78f*r,.098f*r,0,white,1.63f*Bell(age/3.7f));
                    return;
                case PilotEvent.Incendiary:
                    // Keep this flash low and brief, leaving the real burning
                    // fuel visible as the native cell front moves outward.
                    float spread=Grow((age+1)*.26f);
                    Bloom(e.p,2.17f*r,orange,1.72f*Bell(age/7f));
                    Bloom(e.p,.78f*r,hot,1.68f*Bell(age/3.4f));
                    for(int i=0;i<9;i++)
                    {
                        int k=e.seed+i*251;
                        var v=Vector3.forward.RotatedBy(i*40+Noise(k)*25);
                        float u=Sat(t+.18f*Noise(k+1));
                        float reach=r*spread*(.27f+.49f*Noise(k+2));
                        float width=r*(.26f+.32f*spread)*(.61f+.65f*Noise(k+3));
                        var at=e.p+v*reach;
                        Paint(flame,at,width,width*1.19f,v.AngleFlat(),new Color(1,.76f,.44f),.84f*Fade(u));
                        Paint(ash,at,width*1.58f,width*1.67f,v.AngleFlat(),new Color(1,.41f,.11f),.94f*Fade(u));
                        Bloom(at,width*1.92f,orange,1.18f*Fade(u));
                    }
                    return;
                default: HandBlast(e,age,sun,t,r); return;
            }
        }

        static void HandBlast(PilotMark e,int age,float sun,float t,float r)
        {
            bool frag=e.kind==PilotEvent.Frag, he=e.kind==PilotEvent.HighExplosive;
            bool wet=e.surface==PilotSurface.Water, air=e.surface==PilotSurface.Air;
            float rise=Grow((age+1)*(he?.182f:frag?.27f:.36f));
            float flash=Bell(age/(he?3.82f:frag?2.72f:2.14f));
            float burn=Bell(age/(he?7.6f:frag?4.78f:3.79f));
            Color dust=Dust(e.surface)*Mathf.Lerp(sun,1,burn);
            Color light=wet?new Color(.58f,.86f,1):he?orange:gold;
            // HE has the only sustained, complete pressure front.
            if(he && age<19) Front(e.p,r*Grow((age+1)*.27f),hot,.82f*Fade((age-4)/15f));
            if(age<15)
            {
                float size=he?1f:frag?.62f:.75f;
                Bloom(e.p,r*size*3.11f,light,1.63f*flash);
                Bloom(e.p,r*size*1.67f,hot,2.77f*flash);
                if(!wet)
                {
                    int n=he?7:5;
                    for(int i=0;i<n;i++)
                    {
                        int k=e.seed+181*i;
                        Vector3 v=Vector3.forward.RotatedBy(360f*i/n+Noise(k)*36);
                        float len=r*size*(.54f+.53f*rise)*(.69f+.45f*Noise(k+1));
                        Paint(flame,e.p+v*len*.31f,len*(he?.88f:.47f),len,v.AngleFlat(),Color.white,burn);
                    }
                }
            }
            // Short, separated jets of soil for frag. HE gets a continuous,
            // slower rolling dust collar. G-16 gives a fast close kick.
            int lobes=he?9:frag?10:8;
            if(!air)
            for(int i=0;i<lobes;i++)
            {
                int k=e.seed+i*307;
                float yaw=he ? (i+Noise(k)*.66f)*40f : i*137.51f+Noise(k)*55;
                Vector3 v=Vector3.forward.RotatedBy(yaw);
                float lift=(wet?.36f:.12f)*rise*r;
                if(he)
                {
                    float reach=r*rise*(.5f+.24f*Noise(k+1));
                    float w=r*1.04f*(.18f+.75f*rise+.49f*t)*(.68f+.51f*Noise(k+2));
                    Paint(ash,e.p+v*reach+Vector3.forward*lift,w,w*1.10f,yaw,dust,.94f*Fade((t-.16f)/.84f));
                    continue;
                }
                float roll=Noise(k+2);
                float scale=(.12f+.9f*rise)*r;
                float len=scale*(.58f+.86f*Noise(k+1))*(frag?1f:.79f);
                float width=scale*(.14f+.54f*roll+.30f*t);
                float opacity=Fade(t*(.92f+.44f*Noise(k+3)));
                var foot=e.p+Vector3.forward*lift*.4f;
                Paint(spray,foot+v*len*(.53f+t*.18f),width,len,yaw,dust,1.19f*opacity);
                // Offset the billows from the rays so neither reads as a row
                // of detached blobs when the first few ticks have passed.
                if(i%2==0 || !frag)
                {
                    float w=scale*(.35f+.53f*Noise(k+4)+.47f*t);
                    Paint(ash,foot+v*(len*.44f)+Vector3.forward*lift,w,w*1.16f,yaw+29,
                        dust,(frag?.61f:.80f)*opacity);
                }
            }
            if(!wet)
            {
                // The lighter inward edge stays luminous a little longer
                // than the sparks, then the center rolls into cool smoke.
                for(int i=0;i<(he?4:2);i++)
                {
                    int k=e.seed+397*i;
                    Vector3 v=Vector3.forward.RotatedBy(i*97+Noise(k)*45);
                    float w=r*(he?1.04f:.66f)*(.42f+.74f*rise+.29f*t)*(.82f+.43f*Noise(k+1));
                    var at=e.p+v*rise*r*.25f+Vector3.forward*(.38f*t*r);
                    Color soot=Color.Lerp(new Color(.48f,.45f,.44f)*sun,new Color(1,.58f,.22f),burn);
                    Paint(smoke,at,w,w*1.21f,v.AngleFlat(),soot,.87f*Fade(t));
                }
            }
            // Tiny glints and chips are local to the mark. CE owns the
            // actual ballistic fragments and their independent endpoints.
            if(age>=20)return;
            int specks=frag?17:he?9:12;
            for(int i=0;i<specks;i++)
            {
                int k=e.seed+i*197;
                float u=age/((he?12f:frag?9f:6f)+Noise(k)*8f);
                if(u>=1)continue;
                Vector3 v=Vector3.forward.RotatedBy(i*137.51f+Noise(k+1)*21);
                float dist=r*(.6f+.55f*Noise(k+2))*Grow((u+.048f)*3.23f);
                Vector3 at=e.p+v*dist+Vector3.forward*(u*(1-u)*.69f);
                if(!wet && (i%3!=1 || e.surface==PilotSurface.Steel))
                    Spark(at,v,.036f,(frag?.31f:he?.23f:.41f)*Fade(u)+.066f,light,Fade(u));
                else if(!air)Paint(chip,at,.065f,.108f,(i*83+age*19)%180,dust,Fade(u));
            }
        }
    }
}
