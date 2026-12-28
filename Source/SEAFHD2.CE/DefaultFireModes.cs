using CombatExtended;
using HarmonyLib;
using Verse;

namespace SEAFHD2.CE
{
    public class WeaponDefaultsExtension : DefModExtension
    {
        public FireMode fireMode = FireMode.SingleFire;
        public AimMode aimMode = AimMode.Snapshot;
    }
    /// <summary>Set prototype defaults once on new weapons; never overwrite a saved player selection.</summary>
    [HarmonyPatch(typeof(CompFireModes), nameof(CompFireModes.InitAvailableFireModes))]
    internal static class DefaultFireModes
    {
        private static void Prefix(bool ___newComp, out bool __state) => __state = ___newComp;

        private static void Postfix(CompFireModes __instance, bool __state)
        {
            if (!__state) return;
            WeaponDefaultsExtension defaults = __instance.parent.def.GetModExtension<WeaponDefaultsExtension>();
            if (defaults != null)
            {
                __instance.CurrentFireMode = defaults.fireMode;
                __instance.CurrentAimMode = defaults.aimMode;
                return;
            }
            switch (__instance.parent.def.defName)
            {
                case "SEAFHD2_Weapon_P_2_Gun":
                    __instance.CurrentFireMode = FireMode.SingleFire;
                    __instance.CurrentAimMode = AimMode.Snapshot;
                    break;
                case "SEAFHD2_Weapon_MG_43_Gun":
                    __instance.CurrentAimMode = AimMode.SuppressFire;
                    break;
                case "SEAFHD2_Weapon_AC_8_Gun":
                case "SEAFHD2_Weapon_JAR_5_Gun":
                    __instance.CurrentFireMode = FireMode.SingleFire;
                    __instance.CurrentAimMode = AimMode.AimedShot;
                    break;
                case "SEAFHD2_Weapon_AR_23_Gun":
                    __instance.CurrentAimMode = AimMode.AimedShot;
                    break;
                case "SEAFHD2_Weapon_LAS_13_Gun":
                    __instance.CurrentAimMode = AimMode.Snapshot;
                    break;
            }
        }
    }
}
