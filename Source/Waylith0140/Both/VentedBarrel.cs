using System;
using UnityEngine;
using Verse;
using static SEAFHD2.CE.PilotTiming;

namespace SEAFHD2.CE
{
    internal static partial class PilotArt
    {
        // Use the equipment UVs, including native flips, on the final recoil pose.
        // A cooler rear section lets the heat spread back from the muzzle.
        static readonly Material stalwartFront = BarrelSkin(PilotGun.Stalwart,false), stalwartRear = BarrelSkin(PilotGun.Stalwart,true);
        static readonly Material hmgFront = BarrelSkin(PilotGun.HMG,false), hmgRear = BarrelSkin(PilotGun.HMG,true);
        static readonly Material mgFront = BarrelSkin(PilotGun.MG,false), mgRear = BarrelSkin(PilotGun.MG,true);

        internal static void Barrel(Mesh mesh, Matrix4x4 pose, string gun, float heat, Vector3 tip, Vector3 axis, float scale)
        {
            bool heavy = gun==PilotGun.HMG, light = gun==PilotGun.Stalwart;
            // Match the late-burst glow across three different cosmetic charge
            // rates. Only the painted tip reaches yellow-white. No heat is added.
            float t = Mathf.InverseLerp(Warm,light?.57f:heavy?.98f:.78f,heat);
            float peak = Mathf.SmoothStep(0,1,Mathf.InverseLerp(.65f,1,t));
            var color = Color.Lerp(new Color(.92f,.06f,.01f),new Color(1,.54f,.08f),t);
            color = Color.Lerp(color,new Color(1,.99f,.82f),peak);
            pose.m13 += .006f;
            void Draw(Material skin, float gain)
            {
                if (gain <= 0f) return;
                color.a = Mathf.Sqrt(gain);
                tint.Clear();
                tint.SetColor(ShaderPropertyIDs.Color, color);
                Graphics.DrawMesh(mesh,pose,skin,0,null,0,tint);
            }
            Draw(heavy?hmgFront:light?stalwartFront:mgFront,t);
            Draw(heavy?hmgRear:light?stalwartRear:mgRear,Sat((t-.14f)/.86f));

            // A dim optical halo, centered INSIDE the tip. No bright additive
            // spot at the muzzle anchor, which is outside the painted steel.
            float unit = scale/512f;
            var center = tip-axis*((heavy?19.5f:light?9f:13f)*unit);
            Paint(glow,center,(heavy?48:36)*unit,(heavy?66:48)*unit,axis.AngleFlat(),orange,.16f*t*t);
        }

        // Geometry in the approved 512 px drawing's upper-left coordinates.
        // The build checks each channel of both layers against the art study.
        // This runs once per material, never per shot or frame.
        static Color32[] BarrelPixels(string gun, bool rear)
        {
            const int size = 512;
            var pixels = new Color32[size*size];
            bool heavy = gun==PilotGun.HMG, light = gun==PilotGun.Stalwart;
            static double Clamp(double x) => Math.Min(1,Math.Max(0,x));
            static double Fade(double x) { x=Clamp(x); return x*x*(3-2*x); }
            static byte Channel(double x) => (byte)Math.Floor(255*Clamp(x)+.5);
            static double Slope(double x) => x<=-1 ? 0 : x>=1 ? 1 :
                x<0 ? (1+x)*(1+x)/2 : 1-(1-x)*(1-x)/2;

            void Row(int y, double left, double right, double center, double radius, double strength,
                     double highlight, double edge, bool window=false, bool collar=false)
            {
                double py=y+.5, v=(py-center)/radius, core=1-.38*v*v;
                double start=heavy?362:light?340:273;
                for (int x=(int)Math.Floor(left); x<(int)Math.Ceiling(right); x++)
                {
                    double px=x+.5, coverage=1;
                    if (window)
                        coverage=(left==341?1:Slope(px-left))*(right==453?1:Slope(right-px));
                    if (collar)
                    {
                        double dx=px-(x<430?426.5:434.5), dy=py-(y<223?219:226.5);
                        double distance=Math.Sqrt(dx*dx+dy*dy);
                        if (distance<=Math.Sqrt(8)) continue;
                        coverage*=Fade((distance-2.78)/1.08);
                    }
                    double f=Clamp((px-start)/((light?491:487)-start));
                    double stop=Math.Min(1,Math.Min(px-left,right-px)/2.5);
                    double bevel=1-edge*.24*(1-stop), spread=1;
                    double white=(window?.09*f:highlight)*(1-v*v);
                    if (!heavy && !light && rear)
                    {
                        double z=(px-454)/24;
                        spread=Fade((px-272)/43);
                        white=.56*Math.Exp(-z*z)*(1-v*v);
                    }
                    byte a=Channel(coverage*strength*core*(.8+.2*f)*spread*bevel);
                    if (a==0) continue;
                    double amber=(.22+.23*f)*core;
                    pixels[(511-y)*size+x]=new Color32(255,Channel(amber+(1-amber)*white),
                                                        Channel(.028+.97*white*white),a);
                }
            }
            void Face(int left,int right,int top,int bottom,double strength,double highlight,
                      double edge,bool collar=false)
            {
                for(int y=top;y<bottom;y++)
                    Row(y,left,right,(top+bottom)*.5,(bottom-top)*.5,strength,highlight,edge,false,collar);
            }
            if (light)
            {
                // The five diagonal windows exclude the ivory braces. Partial
                // coverage preserves each bevel down to the stepped sleeve.
                for(int y=236;y<243;y++)
                {
                    double d=y+.5-234;
                    if(rear)
                    {
                        Row(y,341,362.5-d,239.5,3.5,1,0,.55,true);
                        Row(y,372-d,380+d,239.5,3.5,1,0,.55,true);
                        Row(y,391+d,415.5-d,239.5,3.5,1,0,.55,true);
                    }
                    else
                    {
                        Row(y,425-d,428+d,239.5,3.5,1,0,.55,true);
                        Row(y,438.5+d,453,239.5,3.5,1,0,.55,true);
                    }
                }
                if (!rear)
                {
                    Face(465,470,236,244,.96,.30,.3);
                    Face(468,470,244,246,.63,.04,.3);
                    Face(470,480,233,246,.95,.45,1);
                    Face(482,491,236,243,1,1,.65);
                }
            }
            else if (!heavy)
            {
                // Keep the MG-43 collar and folded support cold.
                if (rear) Face(273,462,219,230,1,.56,.5);
                else Face(478,487,220,229,1,1,.65);
            }
            else if (rear) Face(389,406,214,234,.62,0,1);
            else
            {
                // MG-206 casing, vent holes and the ported collar are distinct.
                Face(409,417,216,232,.96,0,1);
                Face(420,442,211,233,.50,0,.8,true);
                Face(445,462,216,232,1,.44,.7);
                Face(465,483,214,234,1,1,.4);
                Face(483,487,214,234,.78,.56,.3);
            }
            return pixels;
        }

        static Material BarrelSkin(string gun,bool rear)
        {
            const int size=512;
            bool heavy=gun==PilotGun.HMG, light=gun==PilotGun.Stalwart;
            var pixels=BarrelPixels(gun,rear);
            var tex = new Texture2D(size,size,TextureFormat.RGBA32,false) {
                name = "Lite_"+(heavy?"HMG":light?"Stalwart":"MG43")+(rear?"Rear":"Front"),
                wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            tex.SetPixels32(pixels);
            tex.Apply(false,true);
            return new Material(ShaderDatabase.TransparentPostLight) {
                mainTexture=tex,name=tex.name,color=Color.white,renderQueue=3183 };
        }
    }
}
