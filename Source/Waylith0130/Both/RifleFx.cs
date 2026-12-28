using UnityEngine;
using Verse;
using static SEAFHD2.CE.PilotTiming;

namespace SEAFHD2.CE
{
    // Select by equipment. The Stalwart and MG-43 share these projectiles.
    internal static class RifleFx
    {
        internal const string Liberator = "SEAFHD2_Weapon_AR_23_Gun",
            Penetrator = "SEAFHD2_Weapon_AR_23P_Gun", Concussive = "SEAFHD2_Weapon_AR_23C_Gun",
            Diligence = "SEAFHD2_Weapon_R_63_Gun", Counter = "SEAFHD2_Weapon_R_63CS_Gun",
            MA5C = "SEAFHD2_Weapon_MA5C_Gun";
        internal static bool Cycles(string n) => n is Liberator or Penetrator or MA5C or CompactFx.Defender;
        internal static bool IsRifle(string n) => n is Liberator or Penetrator or MA5C or Concussive or Diligence or Counter;

        // The pose reader accepts pixel centers on a 512-square grid.
        internal static Vector2 Pixel(string n) => n switch {
            Liberator => new Vector2(495.5f,230f),
            Penetrator => new Vector2(495.5f,229f),
            Concussive => new Vector2(495.5f,234f),
            Diligence => new Vector2(495.5f,237f),
            Counter => new Vector2(495.5f,245.5f),
            MA5C => new Vector2(243.5f,112.5f)*2f,  // 256-square source
            _ => default
        };

        internal static float ContactScale(string n) => n switch {
            Counter => .86f, Diligence => .76f, MA5C => .70f, Penetrator => .66f, _ => .60f
        };
    }

    internal static partial class PilotArt
    {
        static readonly Material penSlots=RifleSkin(false), riflePort=RifleSkin(true);
        static readonly Color vapor=new Color(.85f,.91f,.97f);

        // Port masks use the equipped mesh's own UVs. Keep the slot interiors,
        // collar, white shroud and MA5C lower tube transparent.
        static Material RifleSkin(bool small)
        {
            int size=small?256:512;
            var rgba=new Color32[size*size];
            void Strip(int x0,int x1,int y0,int y1)
            {
                for(int y=y0;y<y1;y++)
                    for(int x=x0;x<x1;x++)
                    {
                        float t=small?(x-233)/8f:(x-474)/16f;
                        rgba[(size-1-y)*size+x]=new Color(1,.19f+.22f*t,.048f,.6f+.4f*t);
                    }
            }
            if (small) Strip(233,242,109,115);
            else
            {
                Strip(474,479,222,236);
                Strip(479,491,222,224);
                Strip(479,491,227,231);
                Strip(479,491,235,236);
            }
            var tex=new Texture2D(size,size,TextureFormat.RGBA32,false) {
                name=small?"Lite_MA5CPort":"Lite_PenetratorSlots", filterMode=FilterMode.Bilinear,
                wrapMode=TextureWrapMode.Clamp };
            tex.SetPixels32(rgba);
            tex.Apply(false,true);
            return new Material(ShaderDatabase.TransparentPostLight) {
                mainTexture=tex,name=tex.name,color=Color.white,renderQueue=3183 };
        }

        internal static void RifleHeat(Mesh mesh,Matrix4x4 pose,string name,float heat)
        {
            // A short amber afterglow on the metal. No exterior bloom.
            float t=Mathf.InverseLerp(RifleWarm,.92f,heat);
            float opacity=.81f*Mathf.Sqrt(t);
            tint.Clear();
            tint.SetColor(ShaderPropertyIDs.Color,new Color(1,1,1,opacity));
            pose.m13+=.006f;
            Graphics.DrawMesh(mesh,pose,name==RifleFx.MA5C?riflePort:penSlots,0,null,0,tint);
        }

        internal static void RifleFlash(string name,Vector3 p,Vector3 d,int age,int seed,float scale)
        {
            float power=age==0?1:age==1?.72f:.26f;
            float reach=(.86f+.27f*Noise(seed))*(.7f+.3f*power);
            switch(name)
            {
                case RifleFx.Concussive:
                    // The striped pressure chamber expels pale gas. There is
                    // no flame, tracer or explosive ring around its target.
                    float length=.255f+.094f*age;
                    Paint(pressureJet,p+d*(length*.49f),.20f+.07f*age,length,d.AngleFlat(),
                        vapor,.96f*power);
                    Paint(glow,p+d*.043f,.21f,.24f,d.AngleFlat(),vapor,.39f*power);
                    return;
                case RifleFx.Counter:
                    // Three slots. Vent at the two lips of the center port.
                    Gas(p,d,.34f*reach,.121f,power);
                    float unit=scale/512f;
                    var brake=p-d*(20.5f*unit);
                    for(int i=-1;i<=1;i+=2)
                    {
                        var opening=brake+d.RotatedBy(90*i)*(10.5f*unit);
                        Gas(opening,d.RotatedBy(i*(104+6*Noise(seed+i))),.27f*reach,.092f,.84f*power);
                    }
                    Bloom(p,.58f,gold,.31f*power);
                    return;
                case RifleFx.Diligence:
                    Gas(p,d,.406f*reach,.137f,power);
                    Bloom(p,.52f,gold,.34f*power);
                    return;
                case RifleFx.Penetrator:
                    Gas(p,d,.348f*reach,.105f,power);
                    Bloom(p,.46f,gold,.25f*power);
                    return;
                case RifleFx.MA5C:
                    Gas(p,d,.238f*reach,.185f,power);
                    Bloom(p,.49f,orange,.37f*power);
                    return;
                default:
                    Flash(p,d,false,age,seed,.61f);
                    return;
            }
        }

        // These curls separate from the muzzle. They age in the existing
        // bounded per-map queue even after the shooter turns or changes guns.
        static void RifleSmoke(PilotMark e,int age,float sun)
        {
            bool vent=e.kind==PilotEvent.RifleDrift, pressure=e.kind==PilotEvent.Pressure;
            float t=age/(float)e.life;
            var p=e.p;
            var axis=e.dir;
            var shade=vapor*Mathf.Lerp(sun,1,Bell(age/3.2f));
            if(pressure)
            {
                // A spreading front moves away from the opening, followed
                // by three lobes that break up sideways in the slipstream.
                var side=new Vector3(-axis.z,0,axis.x);
                float spread=Grow((age+1)*.24f);
                for(int i=-1;i<=1;i++)
                {
                    float skew=Noise(e.seed+i)-.5f;
                    float w=.118f+(.23f+.13f*skew)*spread+.12f*t;
                    var at=p+axis*(.10f+(.36f-.12f*i*i)*spread)+side*(i*.194f+skew*.041f)*spread
                        +Vector3.forward*(.126f*t);
                    Paint(smoke,at,w*1.29f,w,axis.AngleFlat()+i*33,shade,.91f*Fade(t));
                }
                if(age<6)
                    Paint(pressureArc,p+axis*(.11f+.34f*spread),.31f+.42f*spread,.26f+.27f*spread,
                        axis.AngleFlat(),vapor,.80f*Fade(age/6f));
                return;
            }
            int curls=vent?3:2;
            for(int i=0;i<curls;i++)
            {
                float u=vent?(age-i*4)/29f:t;
                if(u<0 || u>=1)continue;
                float n=Noise(e.seed+i*31)-.5f;
                float drift=Grow(u*5);
                var pos=p+axis*((vent?.053f:.12f+.067f*i)*drift)+
                    new Vector3((.047f*Mathf.Sin(6*u+i)+n*.095f)*drift,0,u*(vent?.52f:.16f));
                float width=(vent?.063f:.088f)+(.19f+.06f*n)*u;
                float alpha=vent?(.19f+.28f*e.power)*Grow(u*14):e.power*(i==0?1:.5f);
                Paint(smoke,pos,width,width*(vent?1.64f:1.27f),vent?18*n:axis.AngleFlat()+i*35,
                    shade,alpha*Fade(u));
            }
        }

        // The narrow throat is anchored to the live muzzle. It widens
        // into the detached front only while gas is still escaping.
        static readonly Material pressureJet=Mask("RifleJet",64,2,(x,z)=>{
            float t=.5f*(z+1f);
            float n=Field(5*x,6*z);
            float w=.29f+.58f*t+.11f*n;
            float a=Bell((x+.12f*n)/w)*Fade((t-.42f)/.58f);
            return new Color(.93f,.97f,1,a);
        });

        static readonly Material pressureArc=Mask("RiflePressure",64,2,(x,z)=>{
            float edge=z-(.56f-.96f*x*x);
            float a=Bell(9*edge)*Fade((Mathf.Abs(x)-.52f)/.42f);
            return new Color(.87f,.92f,1,a);
        });
    }
}
