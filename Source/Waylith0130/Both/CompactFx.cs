using UnityEngine;
using Verse;
#if LITE_CE
using CombatExtended;
using HarmonyLib;
#endif
using static SEAFHD2.CE.PilotTiming;

namespace SEAFHD2.CE
{
    // All six are identified by their equipment, never by a shared cartridge.
    internal static class CompactFx
    {
        internal const string Defender="SEAFHD2_Weapon_SMG_37_Gun", Peace="SEAFHD2_Weapon_P_2_Gun",
            Redeemer="SEAFHD2_Weapon_P_19_Gun", Senator="SEAFHD2_Weapon_P_4_Gun",
            Socom="SEAFHD2_Weapon_M6C_SOCOM_Gun", M7S="SEAFHD2_Weapon_M7S_Gun";
        internal static bool Quiet(string name) => name is Socom or M7S;
        internal static bool IsGun(string name) => name is Defender or Peace or Redeemer or Senator || Quiet(name);
        internal static Vector2 Pixel(string name) => name switch {
            Peace => new Vector2(495.5f,171f),
            Redeemer => new Vector2(494.5f,129f),
            Senator => new Vector2(495.5f,198f),
            Defender => new Vector2(495.5f,234f),
            Socom => new Vector2(243.5f,94f)*2, // original 256-square image
            M7S => new Vector2(243.5f,116f)*2,
            _ => default
        };
        internal static float Light(string name) => Quiet(name) ? .10f :
            name==Senator ? .115f : name==Defender ? .078f : name==Peace ? .051f : .038f;
        internal static float StrikeScale(string name) => name switch {
            Senator=>.68f, Socom or Defender=>.49f, M7S=>.39f, _=>.42f
        };
    }

    internal static partial class PilotArt
    {
        internal static void CompactFlash(string name, PilotGun gun, Vector3 tip, Vector3 axis, int age)
        {
            float strength=CompactPulse(age,name==CompactFx.Senator);
            float v=(.90f+.20f*Noise(gun.LastRound))*(.72f+.28f*strength);
            if (CompactFx.Quiet(name))
            {
                // A short copper glint inside the lip, no jet or luminous streak.
                bool pistol=name==CompactFx.Socom;
                float width=pistol?.041f:.032f;
                var center=tip+axis*.011f;
                Paint(glow,center,width,width*1.63f,axis.AngleFlat(),gold,strength*(pistol?.86f:.66f));
                Bloom(center,width*2.55f,orange,.16f*strength);
                return;
            }
            switch(name)
            {
                case CompactFx.Peace:
                    Gas(tip,axis,.130f*v,.058f,.81f*strength);
                    break;
                case CompactFx.Redeemer:
                    Gas(tip,axis,.152f*v,.052f,.78f*strength);
                    break;
                case CompactFx.Defender:
                    Gas(tip,axis,.205f*v,.084f,.90f*strength);
                    Bloom(tip+axis*.04f,.245f,orange,.19f*strength);
                    break;
                case CompactFx.Senator:
                    Gas(tip,axis,.34f*v,.154f,strength);
                    Bloom(tip+axis*.061f,.43f,orange,.42f*strength);
                    // A hint of ignition through the cylinder seam. The gas
                    // that follows is released at the earlier firing pose.
                    Paint(glow,gun.GapPort,.026f,.078f,gun.GapAxis.AngleFlat(),gold,.48f*strength);
                    break;
            }
        }

        internal static void CompactSmoke(PilotMark e,int age,float sun)
        {
            bool gap=e.kind==PilotEvent.Cylinder, quiet=e.kind==PilotEvent.Suppressor;
            float t=age/(float)e.life, drift=Grow(t*3.2f);
            float yaw=e.dir.AngleFlat();
            float n=Noise(e.seed+47)-.5f;
            float size=gap?.083f:quiet?.133f:.128f*e.power;
            var col=cloudGrey*Mathf.Lerp(sun,1,Bell(age/2.5f));
            var side=new Vector3(-e.dir.z,0,e.dir.x);
            // Two soft lobes shear apart. The first one lengthens from the
            // muzzle and the trailing curl lifts out of the line of fire.
            for(int j=0;j<2;j++)
            {
                float reach=(j==0?1:.49f)*size;
                var pos=e.p+e.dir*(reach*(.20f+drift*1.1f)+(gap?.038f:0))+
                    side*(n*drift*(j==0?.066f:-.034f))+Vector3.forward*(t*(gap?.064f:j==0?.059f:.117f));
                float w=size*(.37f+.53f*drift+.48f*t);
                float opacity=(gap?.54f:quiet?.39f:.33f)*Fade(t)*(j==0?1:.69f);
                Paint(smoke,pos,w,w*(j==0?1.77f:1.12f),yaw+n*27,col,opacity);
            }
        }
    }

#if LITE_CE
    // CE's native reload job requests a full cylinder even on a top-up.
    // Bound only the cosmetic ejection count on this revolver. CE still owns
    // the magazine, reload, casing settings, flecks and filth.
    [HarmonyPatch(typeof(CompAmmoUser),nameof(CompAmmoUser.DropCasing))]
    static class SenatorBrass
    {
        static void Prefix(CompAmmoUser __instance, ref int __0)
        {
            if (__instance.parent?.def?.defName==CompactFx.Senator &&
                __instance.parent.TryGetComp<PilotGun>() is PilotGun gun)
                __0=TakeCases(ref gun.SpentCases,__0);
        }
    }
#endif
}
