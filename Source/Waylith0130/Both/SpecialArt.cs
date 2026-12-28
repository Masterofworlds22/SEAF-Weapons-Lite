using UnityEngine;
using Verse;
using static SEAFHD2.CE.PilotTiming;

namespace SEAFHD2.CE
{
    internal static partial class PilotArt
    {
        // One luminous blue packet. The dense leading edge and bright inner
        // filament belong to one rotated mask, including on a short shot.
        static readonly Material ionHead=Mask("IonHead",80,7,(x,z)=>{
            float r=Mathf.Sqrt(x*x*(1-.28f*z)+(z-.04f)*(z-.04f));
            float white=Fade((r-.21f)*3.2f)*Sat(1+z*.58f);
            float edge=Bell((r-.65f)*7f);
            return new Color(.055f+.87f*white,.36f+.63f*white+.34f*edge,1,Fade((r-.63f)*3f));
        });
        static readonly Material ionWake=Mask("IonWake",52,4,(x,z)=>{
            float t=.5f+.5f*z;
            float a=Bell(x*(3.8f-1.9f*t));
            return new Color(.46f+.54f*a,1,1,a*(.4f+.6f*t));
        });
        static readonly Material ionFront=Mask("IonFront",168,5,(x,z)=>{
            float r=Mathf.Sqrt(x*x+z*z), n=Field(x*4f,z*4f+8f);
            float chip=Field(x*13+n,z*13), angle=Mathf.Atan2(z,x);
            // Irregular broken filaments, with no light outside the payload.
            float wave=.917f+.105f*n+.046f*chip;
            float d=r-wave, edge=Bell(d*23f), aura=Bell((d+.07f)*7f);
            float gap=Sat(.61f+n+.42f*Mathf.Sin(7*angle+chip)+.16f*Mathf.Sin(18*angle));
            float stream=Bell((d+.19f-.09f*n)*39f)*Sat(.04f+chip*2f);
            return new Color(.04f+.46f*edge,.29f+.52f*edge+.42f*stream,1,
                Fade((r-.963f)*28f)*Sat((edge+.34f*aura)*gap+.63f*stream));
        });
        static readonly Material ionCore=Mask("IonCore",112,7,(x,z)=>{
            float a=Mathf.Atan2(z,x), n=Field(x*6f,z*6f)+.44f*Field(x*17f,z*17f);
            float r=Mathf.Sqrt(x*x+z*z), d=r+.17f*n+.069f*Mathf.Sin(8*a+2*n);
            float inner=Fade((d-.18f)*2.84f);
            return new Color(.062f+.90f*inner,.42f+.58f*Fade((d-.29f)*2.7f),1,
                Fade((d-.40f)*2.36f)*Fade((r-.8f)*5f));
        });
        static readonly Color ionBlue=new Color(.042f,.33f,1f);
        static readonly Color ionIce=new Color(.6f,.92f,1f);

        internal static void PlasmaBolt(Vector3 at,Vector3 tangent,float length,float width)
        {
            float angle=tangent.AngleFlat();
            Paint(ionHead,at,width,length,angle,Color.white,1f);
            Paint(glow,at,Mathf.Min(1.14f*length,1.5f*width),length*1.14f,angle,ionBlue,1.36f);
        }
        internal static void PlasmaWake(Vector3 a,Vector3 b,float width,float fade,Color hue)
        {
            Vector3 step=(b-a).Yto0(),center=(a+b)*.5f;
            float yaw=step.AngleFlat(),length=step.magnitude;
            Paint(ionWake,center,width*3f,length,yaw,hue,fade*hue.a*1.3f);
            Paint(ionWake,center,width,length,yaw,ionIce,fade*.62f);
        }
        internal static void PlasmaBreak(Vector3 at,float r,float age,int seed,PlasmaFlightStyle style)
        {
            float spin=360f*Noise(seed), alpha=1-age, hotFade=Fade(age*1.36f);
            float front=2*r;
            Paint(ionFront,at,front,front,spin+age*23f,Color.white,
                (.68f+.32f*style.impactRingAlpha)*Fade((age-.23f)*1.35f));
            Paint(ionCore,at,front*.93f,front*.85f,spin+age*55f,ionBlue,.45f*alpha);
            Paint(ionCore,at,front*(.27f+.43f*hotFade),front*(.24f+.41f*hotFade),
                -spin-age*55f,Color.white,alpha);
            Bloom(at,front,ionBlue,1.25f*alpha);
            Bloom(at,front*.49f,ionIce,hotFade);
            // Slivers of the single front. Stay inside the live blast radius.
            for(int i=0;i<11;i++)
            {
                int id=unchecked(seed+i*101);
                float u=Noise(id),angle=spin+32.727f*i+19f*u;
                float fraction=.42f+.28f*Noise(id+2)+.17f*age;
                Vector3 direction=Vector3.forward.RotatedBy(angle);
                float length=r*(.10f+.14f*u)*alpha;
                Paint(streak,at+direction*(r*fraction),r*(.036f+.035f*u),length,angle,
                    ionIce,Fade(age*(1.05f+.48f*u)));
            }
        }

        internal static void ArcPulse(Vector3 p,float scale)
        {
            Bloom(p,scale*.86f,new Color(.22f,.47f,1f),.62f);
            Bloom(p,scale*.28f,ionIce,.92f);
        }
    }
}
