using System;
using UnityEngine;
using Verse;
using static SEAFHD2.CE.PilotTiming;

namespace SEAFHD2.CE
{
    // All masks live in memory and are shared across guns and maps. Smoke
    // receives ambient tint. Only the small hot core uses an additive material.
    [StaticConstructorOnStartup]
    internal static partial class PilotArt
    {
        static readonly Material smoke, ash, flame, rim, glow, chip, streak;
        static readonly MaterialPropertyBlock tint = new MaterialPropertyBlock();
        static readonly DrawBatch lights = new DrawBatch();
        static readonly Color orange=new Color(1,.28f,.046f), gold=new Color(1,.62f,.16f), hot=new Color(1,.975f,.79f);
        static float Height => AltitudeLayer.MetaOverlays.AltitudeFor()+.01f;
        static float Sat(float t) => Mathf.Clamp01(t);
        static float Fade(float t) { t=Sat(t); return 1-t*t*(3-2*t); }
        static float Bell(float d) => Mathf.Exp(-d*d);
        static float Grow(float t) => 1-Mathf.Exp(-Mathf.Max(0,t));
        static float Field(float x,float y)
        {
            int u=Mathf.FloorToInt(x), v=Mathf.FloorToInt(y), s=unchecked(u+v*15031);
            float a=1-Fade(x-u), b=1-Fade(y-v);
            return Mathf.Lerp(Mathf.Lerp(Noise(s),Noise(s+1),a),Mathf.Lerp(Noise(s+15031),Noise(s+15032),a),b)-.5f;
        }
        static Material Mask(string name,int size,int layer,Func<float,float,Color> fn,bool light=false)
        {
            var tex=new Texture2D(size,size,TextureFormat.RGBA32,false) { name="Lite_"+name,
                wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear };
            var px=new Color32[size*size];
            for(int i=0;i<px.Length;i++)
            {
                float x=(i%size+.5f)*2f/size-1, z=(i/size+.5f)*2f/size-1;
                px[i]=fn(x,z);
            }
            tex.SetPixels32(px); tex.Apply(false,true);
            return new Material(light ? ShaderDatabase.MoteGlow : ShaderDatabase.TransparentPostLight)
                { mainTexture=tex,name=tex.name,color=Color.white,renderQueue=3180+layer };
        }
        static Color Cloud(float x,float z,float shift)
        {
            float low=Field(x*2.7f+shift,z*2.9f);
            float mid=Field(x*6.1f+low,z*5.7f+shift*.7f);
            float high=Field(x*15,z*16+low*3);
            float n=.48f*low+.29f*mid+.18f*high+.06f*Field(x*32,z*32);
            float r=Mathf.Sqrt(x*x+z*z), density=1-r*1.03f+n;
            float shade=Sat(.7f+.54f*n+.19f*z-.08f*r);
            return new Color(shade,shade,shade,Fade((r-.72f)/.27f)*(1-Fade(density*1.66f)));
        }
        static PilotArt()
        {
            smoke=Mask("Smoke",96,1,(x,z)=>Cloud(x,z,17));
            ash=Mask("Dust",88,0,(x,z)=>Cloud(x,z,3));
            rim=Mask("Shock",144,2,(x,z)=>{
                float d=Mathf.Sqrt(x*x+z*z)-.86f+.018f*Field(x*9,z*9);
                float e=Bell(46*d), shade=.14f+.86f*e;
                return new Color(shade,shade,shade,Sat(e+.37f*Bell(22*(d+.062f))));
            });
            flame=Mask("Gas",96,4,(x,z)=>{
                float t=z*.5f+.5f;
                float n=Field(x*3,z*4)*.47f+Field(13*x,8*z)*.24f+Field(x*31,z*25)*.09f;
                float center=Mathf.Abs(x+.19f*n);
                float r=center/(.19f+.66f*Mathf.Sin(Mathf.PI*Mathf.Pow(t,.74f)));
                float w=Sat(1-r*.7f-t*.59f+n);
                return new Color(1,.19f+.81f*Sat(w*1.5f),.018f+.96f*Sat(w*1.7f-.52f),
                    Sat(2.3f*(w+.035f))*Fade((t-.67f)/.32f)*(1-Fade(t*8))*Fade((center-.76f)*5));
            });
            chip=Mask("Fragment",20,3,(x,z)=>new Color(.94f,.92f,.87f,Fade((Mathf.Abs(x-.24f*z)+.48f*Mathf.Abs(z)-.42f)*4)*Fade((Mathf.Abs(z)-.68f)*4)));
            streak=Mask("Tracer",48,5,(x,z)=>new Color(1,1,1,Bell(x*2.6f)*Sat((z+1)*.76f)*Fade((z-.76f)*5f)));
            glow=Mask("Glow",64,6,(x,z)=>{float i=Mathf.Exp(-6.8f*(x*x+z*z));return new Color(i,i,i,1);},true);
        }

        static void Paint(Material m, Vector3 pos, float w,float h,float angle,Color color,float opacity)
        {
            if (w<.002f || h<.002f || opacity<.006f) return;
            var mat=Matrix4x4.TRS(pos.WithY(Height),Quaternion.AngleAxis(angle,Vector3.up),new Vector3(w,1,h));
            if(ReferenceEquals(m,glow))
            {
                lights.DrawMesh(MeshPool.plane10,mat,m,0,new Color(color.r*opacity,color.g*opacity,color.b*opacity,1),true);
                return;
            }
            color.a=Sat(opacity);
            tint.Clear(); tint.SetColor(ShaderPropertyIDs.Color,color);
            Graphics.DrawMesh(MeshPool.plane10,mat,m,0,null,0,tint);
        }
        internal static void Flush() => lights.Flush();
        static void Bloom(Vector3 at,float size, Color color,float gain) => Paint(glow,at,size,size,0,color,gain);
        static void Spark(Vector3 p, Vector3 axis,float w,float len,Color hue,float gain)
        {
            float yaw=axis.AngleFlat();
            Paint(streak,p,w,len,yaw,hot,gain);
            Paint(glow,p,w*3.6f,len*1.4f,yaw,hue,gain);
        }
        static void Gas(Vector3 p, Vector3 d, float length,float width,float fade)
        {
            float yaw=d.AngleFlat();
            Paint(flame,p+d*length*.48f,width,length,yaw,Color.white,fade);
            Paint(glow,p+d*length*.34f,width*1.68f,length*1.6f,yaw,gold,1.3f*fade);
            Paint(glow,p+d*length*.25f,width*.68f,length*1.1f,yaw,hot,1.96f*fade);
        }
        internal static void Brake(Vector3 slots,Vector3 tip,Vector3 axis,int age,int seed)
        {
            float k=Fade(age/6f);
            float l=.48f+.26f*Noise(seed);
            Gas(tip,axis,l*(.47f+.53f*k),.26f,k);
            Bloom(slots,1.09f,gold,k*.69f);
            for(int side=-1;side<=1;side+=2)
            {
                var jet=axis.RotatedBy(side*(106+5*Noise(seed+side)));
                Gas(slots,jet,(.48f+.21f*Noise(seed-side))*(.45f+.55f*k),.18f,.87f*k);
                Gas(slots-axis*.036f,jet,.33f,.083f,k*.73f);
            }
        }
        internal static void Flash(Vector3 point, Vector3 dir, bool heavy, int age, int seed,float size=1f)
        {
            float gain=heavy ? Fade(age/6.7f) : age==0?1:age==1?.62f:.21f;
            float len=size*(heavy?.81f:.45f)*(.81f+.51f*Noise(seed))*(.62f+.38f*gain);
            Bloom(point,size*(heavy?1.68f:.94f),orange,(heavy?.94f:.65f)*gain);
            Gas(point,dir,len,size*(heavy?.43f:.24f),gain);
            for(int side=-1;side<=1;side+=2)
            {
                var jet=dir.RotatedBy(side*(heavy?99:56+Noise(seed+side)*20));
                Gas(point-dir*(heavy?.048f:.022f),jet,size*(heavy?.57f:.14f)*(.6f+.4f*gain),size*(heavy?.23f:.095f),gain*.89f);
            }
        }
        internal static void Motor(Vector3 nozzle,Vector3 axis,float power,int seed,float clearance,float scale=1f)
        {
            float size=Mathf.Min(clearance,scale*JetLength(2f,power,seed));
            if (size<.02f) return;
            float width=scale*.24f*Mathf.Sqrt(Sat(size/(.65f*scale)));
            Gas(nozzle,-axis,size,width,power);
            Paint(glow,nozzle-axis*(size*.32f),width*3.8f,size*1.89f,axis.AngleFlat(),orange,power*.86f);
        }
        internal static void Tracer(Vector3 at,Vector3 d,bool ac,bool rifle)
        {
            if (rifle)
            {
                Spark(at-d*.126f,d,.025f,.30f,gold,.59f);
                return;
            }
            float len=ac?.74f:.62f;
            Spark(at-d*len*.42f,d,ac?.065f:.041f,len,ac?orange:gold,ac?1.28f:1);
        }
    }
}
