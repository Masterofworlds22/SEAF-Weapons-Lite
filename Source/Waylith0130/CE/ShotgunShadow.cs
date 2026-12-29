using System.Collections.Generic;
using System.Reflection.Emit;
using CombatExtended;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace SEAFHD2.CE
{
    // CE projects the body from drawLoc and the shadow separately from
    // ExactPosition. Carry over only the visual departure correction. The
    // original height projection, shadow material selection and RNG remain CE's.
    [StaticConstructorOnStartup]
    [HarmonyPatch(typeof(ProjectileCE), nameof(ProjectileCE.DrawAt))]
    internal static class ShotgunShadow
    {
        static readonly MaterialPropertyBlock tint = new MaterialPropertyBlock();

        static void Draw(Mesh mesh,Vector3 ground,Quaternion angle,Material mat,int layer,
                         ProjectileCE shot,Vector3 body)
        {
            if(ShotgunFx.IsGun(shot.equipment?.def?.defName) && ShotShell.Of(shot)!=null)
            {
                ground+=(body-shot.DrawPos).Yto0();
                int n=shot.Props.pelletCount;
                if(n>1)
                {
                    // Keep the whole overlapping group near 30% opacity.
                    // Never change CE's shared material or the other pellets.
                    tint.SetColor(ShaderPropertyIDs.Color,new Color(0,0,0,.34f/n));
                    Graphics.DrawMesh(mesh,Matrix4x4.TRS(ground,angle,Vector3.one),mat,layer,null,0,tint);
                    return;
                }
            }
            Graphics.DrawMesh(mesh,ground,angle,mat,layer);
        }

        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var code=new List<CodeInstruction>(instructions);
            var shadow=AccessTools.DeclaredPropertyGetter(typeof(ProjectileCE),"ShadowMaterial");
            var draw=AccessTools.DeclaredMethod(typeof(Graphics),nameof(Graphics.DrawMesh),
                new[]{typeof(Mesh),typeof(Vector3),typeof(Quaternion),typeof(Material),typeof(int)});
            int i=shadow==null ? -1 : code.FindIndex(op=>op.Calls(shadow));
            if(i<0 || i+2>=code.Count || i!=code.FindLastIndex(op=>op.Calls(shadow)) ||
               draw==null || code[i+1].opcode!=OpCodes.Ldc_I4_0 || !code[i+2].Calls(draw) ||
               code[i+2].labels.Count!=0 || code[i+2].blocks.Count!=0)
            {
                Log.Warning("[SEAF Weapons Lite] Unrecognized CE shadow draw, retaining native projection.");
                return code;
            }
            code[i+2]=CodeInstruction.Call(typeof(ShotgunShadow),nameof(Draw));
            code.Insert(i+2,new CodeInstruction(OpCodes.Ldarg_1));
            code.Insert(i+2,new CodeInstruction(OpCodes.Ldarg_0));
            return code;
        }
    }
}
