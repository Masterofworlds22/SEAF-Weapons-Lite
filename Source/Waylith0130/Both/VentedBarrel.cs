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
            var center = tip-axis*((heavy?14f:light?9f:7.5f)*unit);
            Paint(glow,center,(heavy?48:36)*unit,(heavy?66:48)*unit,axis.AngleFlat(),orange,.16f*t*t);
        }

        // Half-open spans in the native 512 square sprite, origin at top left.
        // Bake once. Transparent borders and perforations stay cold at any heat.
        static Material BarrelSkin(string gun, bool rear)
        {
            const int size = 512;
            var pixels = new Color32[size*size];
            bool heavy = gun==PilotGun.HMG, light = gun==PilotGun.Stalwart;
            void Row(int y, int start, int end, float center, float radius, float strength, float highlight=0)
            {
                float height = Mathf.Abs(y+.5f-center)/radius;
                float core = 1-.33f*height*height;
                for (int x=start; x<end; x++)
                {
                    float forward = Mathf.InverseLerp(heavy?362:light?340:273,492,x);
                    float shine = highlight*(1-height*height);
                    if (!light && !heavy && rear)
                        shine = .56f*Bell((x-460)/24f)*(1-height*height);
                    float gain = strength*core*(.80f+.20f*forward);
                    if (!light && !heavy && rear)
                        gain *= Mathf.SmoothStep(0,1,Mathf.InverseLerp(272,315,x));
                    float amber = (.22f+.23f*forward)*core;
                    pixels[(511-y)*size+x] = new Color(1,Mathf.Lerp(amber,1,shine),.028f+.97f*shine*shine,gain);
                }
            }

            if (light)
            {
                // Barrel visible through the five alternating triangular windows.
                // The white ribs, lower tube and rail are separate surfaces.
                for (int i=0; i<7; i++)
                {
                    int y = 236+i;
                    if (rear)
                    {
                        Row(y,341,359-i,239.5f,3.5f,1);
                        Row(y,373-i,381+i,239.5f,3.5f,1);
                        Row(y,395+i,Mathf.Min(411,412-i),239.5f,3.5f,1);
                    }
                    else
                    {
                        Row(y,Mathf.Max(420,425-i),429+i,239.5f,3.5f,1);
                        Row(y,Mathf.Max(443,442+i),453,239.5f,3.5f,1);
                        Row(y,466,467,239.5f,3.5f,.8f);
                        Row(y,482,491,239.5f,3.5f,1,1);
                    }
                }
                if (!rear)
                    for (int y=234; y<246; y++) Row(y,470,480,240,6,.95f,.45f);
            }
            else if (!heavy)
            {
                // MG-43. Stop on both sides of the fixed collar and above the rail.
                if (rear)
                    for (int y=220; y<229; y++) Row(y,273,468,224.5f,4.5f,1);
                else
                    for (int y=221; y<228; y++) Row(y,484,493,224.5f,3.5f,1,1);
            }
            else if (rear)
            {
                // MG-206. The long strip below the shroud belongs to the casing.
                for (int y=215; y<233; y++) Row(y,389,406,224,9,.62f);
            }
            else
            {
                for (int y=217; y<231; y++)
                {
                    Row(y,409,417,224,7,.96f);
                    Row(y,445,468,224,7,1,.44f);
                }
                // Ported collar and the brake's bright end bevel retain their detail.
                for (int y=211; y<233; y++) Row(y,420,442,222,11,.50f);
                for (int y=215; y<233; y++)
                {
                    Row(y,471,488,224,9,1,1);
                    Row(y,488,492,224,9,.78f,.56f);
                }
                for (int y=216; y<230; y++)
                    for (int x=423; x<439; x++)
                    {
                        float dx=x+.5f-(x<430?426.5f:434.5f), dy=y+.5f-(y<223?219:226.5f);
                        if (dx*dx+dy*dy<=8) pixels[(511-y)*size+x] = default;
                    }
            }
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
