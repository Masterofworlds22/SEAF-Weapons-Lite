using System;
using System.Runtime.CompilerServices;
using UnityEngine;
using Verse;
using static SEAFHD2.CE.PilotTiming;

namespace SEAFHD2.CE
{
    internal static class ShotgunFx
    {
        internal const string Punisher="SEAFHD2_Weapon_SG_8_Gun", Slugger="SEAFHD2_Weapon_SG_8S_Gun",
            Breaker="SEAFHD2_Weapon_SG_225_Gun", Spray="SEAFHD2_Weapon_SG_225SP_Gun",
            Incendiary="SEAFHD2_Weapon_SG_225IE_Gun", M90="SEAFHD2_Weapon_M90A_Gun";
        internal static bool IsGun(string name) => name is Punisher or Slugger or Breaker or Spray or Incendiary or M90;
        internal static bool Quick(string name) => name is Breaker or Spray or Incendiary;
        internal static Vector2 Pixel(string name) => name switch {
            Punisher => new Vector2(495.5f,227.5f),
            Slugger => new Vector2(477.5f,236.5f), // lower tube projects another 18 px
            Breaker => new Vector2(495.5f,219f),
            Spray => new Vector2(495.5f,223.5f),
            Incendiary => new Vector2(495.5f,221f),
            M90 => new Vector2(243.5f,116f)*2, // 256-square art
            _ => default
        };
        internal static float Light(string name) => name switch {
            Spray=>.073f, Breaker=>.093f, Incendiary=>.11f, Slugger=>.091f, M90=>.15f, _=>.128f
        };
    }

    // The same cast may produce many independent projectiles. Membership
    // survives the next cast, even if an older pellet is still in flight.
    // Never hold a projectile, gun or map alive and never serialize cosmetics.
    internal sealed class ShotShell
    {
        static readonly ConditionalWeakTable<Thing,ShotShell> owners=new();
        internal readonly bool Slug, Soft, Hot;
        readonly int limit;
        internal PelletGroup Group;

        internal ShotShell(string gun,string projectile)
        {
            Slug=projectile.EndsWith("_Slug",StringComparison.Ordinal) ||
                 projectile.EndsWith("_ElectroSlug",StringComparison.Ordinal);
            Soft=projectile.EndsWith("_Beanbag",StringComparison.Ordinal);
            Hot=gun==ShotgunFx.Incendiary && projectile=="SEAFHD2_Projectile_Converted_SG_225IE_Shot";
            limit=Slug || Soft ? 1 : gun==ShotgunFx.Spray ? 2 : 3;
        }
        internal static ShotShell Of(Thing p) => owners.TryGetValue(p,out var s)?s:null;
        internal void Bind(Thing p) => owners.Add(p,this);
        internal bool Allow(Vector3 p) => Group.Keep(p.x,p.z,limit);

        internal PilotMark Cloud(string gun,Vector3 p,Vector3 dir,int seed)
        {
            bool heavy=gun==ShotgunFx.M90, quick=ShotgunFx.Quick(gun);
            float size=Soft?.42f:Slug?.60f:heavy?1.24f:gun==ShotgunFx.Spray?.73f:quick?.84f:1f;
            int life=heavy?24:quick?(gun==ShotgunFx.Spray?9:12):Slug?13:17;
            return new PilotMark(PilotEvent.ShotCloud,p,dir,seed,life,size);
        }
    }

    internal static partial class PilotArt
    {
        internal static void ShotFlash(string name,PilotGun g,Vector3 tip,Vector3 d,float pulse)
        {
            ShotShell shell=g.Shell;
            int seed=g.LastRound;
            bool wide=name==ShotgunFx.Spray, heavy=name==ShotgunFx.M90;
            bool focused=shell.Slug || shell.Soft;
            float length=shell.Soft?.22f:shell.Slug?.49f:wide?.252f:heavy?.515f:
                         name==ShotgunFx.Punisher?.41f:shell.Hot?.387f:.342f;
            float width=focused?.122f:heavy?.286f:wide?.224f:shell.Hot?.225f:.202f;
            length*=(.92f+.16f*Noise(seed))*(.65f+.35f*pulse);
            // Start with a narrow throat, especially at the recessed Slugger.
            // The two short, uneven lobes belong to the same fading pulse.
            Gas(tip,d,length,width*(.70f+.30f*pulse),pulse*(shell.Soft?.62f:1f));
            if(focused)return;
            var color=shell.Hot?new Color(1f,.31f,.074f):new Color(1f,.76f,.46f);
            var root=tip+d*(length*.17f);
            for(int sign=-1;sign<=1;sign+=2)
            {
                float offset=(wide?36f:24f)+Noise(seed+sign*23)*9f;
                Vector3 lobe=d.RotatedBy(sign*offset);
                float len=length*(.49f+.31f*Noise(seed+sign*19));
                Paint(flame,root+lobe*len*.49f,width*.59f,len,lobe.AngleFlat(),color,.91f*pulse);
                if(shell.Hot)
                    Paint(glow,root+lobe*len*.62f,width,len*1.45f,lobe.AngleFlat(),orange,pulse*.93f);
            }
            Bloom(root+d*length*.13f,width*2.41f,orange,(shell.Hot?.72f:.32f)*pulse);
        }

        internal static void ShotCloud(PilotMark e,int age,float sun)
        {
            float t=age/(float)e.life, fade=Fade(t), size=e.power;
            float travel=Grow((age+1)*(e.life>20?.072f:.153f));
            float shade=Mathf.Lerp(sun,1f,Bell(age/3f));
            for(int i=-1;i<=1;i++)
            {
                int k=e.seed+149*i;
                Vector3 d=e.dir.RotatedBy(i*(13f+Noise(k)*14f)*size);
                float w=size*(.105f+(.31f+.12f*Noise(k+1))*travel);
                float s=(i==0?.54f:.36f)+Noise(k+2)*.13f;
                Vector3 at=e.p+d*(.076f+size*travel*s)+Vector3.forward*(.23f*t*t);
                Paint(smoke,at,w,w*1.32f,d.AngleFlat(),cloudGrey*shade,fade*(i==0?.61f:.40f));
            }
        }

        internal static void ShotDust(PilotMark e,int age,float sun)
        {
            if(e.surface==PilotSurface.Air)return;
            bool ember=e.kind==PilotEvent.Amber;
            bool spark=e.kind==PilotEvent.Pellets && e.surface is PilotSurface.Steel or PilotSurface.Stone;
            float t=age/(float)e.life, k=Fade(t), s=e.power;
            float w=(.103f+.33f*Grow(t*4f))*s;
            var p=e.p;
            Paint(ash,p+Vector3.forward*(.16f*t),w,w*(e.surface==PilotSurface.Water?1.6f:1.07f),
                e.seed%90,Dust(e.surface)*sun,(spark?.51f:.74f)*k);
            if(!ember && !spark)
            {
                if(e.kind!=PilotEvent.Soft && age<8)
                {
                    float drift=age/8f;
                    var d=(-e.dir).RotatedBy(114f*(Noise(e.seed)-.5f));
                    var at=p+d*(.28f*s*Grow(3f*drift))+Vector3.forward*(drift*(1f-drift)*.68f);
                    bool wet=e.surface==PilotSurface.Water;
                    Paint(wet?ash:chip,at,wet?.075f:.038f,e.surface==PilotSurface.Wood?.118f:.076f,
                        wet?0:(age*9+e.seed)%180,Dust(e.surface)*sun,Fade(drift));
                }
                return;
            }
            if(ember)Bloom(p,.51f,orange,1.15f*Bell(age/3f));
            if(age>=(ember?11:5))return;
            float a=age/(ember?11f:5f);
            for(int i=0;i<(ember?3:1);i++)
            {
                int seed=e.seed+i*129;
                Vector3 d=(-e.dir).RotatedBy(148f*(Noise(seed)-.5f));
                var pos=p+d*(.12f+.29f*Noise(seed+8))*Grow(3f*a)*s+Vector3.forward*(a*(1-a)*(ember?.87f:.37f));
                if(ember)
                {
                    Paint(glow,pos,.086f,.133f,d.AngleFlat(),orange,2.03f*Fade(a));
                    Paint(glow,pos,.038f,.066f,d.AngleFlat(),gold,1.42f*Fade(a));
                }
                else Spark(pos,d,.018f*s,.108f*s,gold,.84f*Fade(a));
            }
        }
    }
}
