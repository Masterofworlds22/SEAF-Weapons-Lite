using System;
using HarmonyLib;
using RimWorld;
using Verse;

namespace SEAFHD2.CE
{
    public class SEAFHD2Mod : Mod
    {
        public SEAFHD2Mod(ModContentPack content) : base(content) => Bootstrap.EnsurePatched();
    }

    [StaticConstructorOnStartup]
    public static class Bootstrap
    {
        private static bool patched;
        static Bootstrap() => EnsurePatched();
        public static void EnsurePatched()
        {
            if (patched) return;
            patched = true;
            var harmony = new Harmony("seaf.helldivers2.lite");
            // Harmony may initialize a target while compiling its original.
            // CE caches DefOf categories in readonly softStuffs. Delay only the
            // two armor observers; all other hooks including WAV import stay early.
            foreach (Type type in AccessTools.GetTypesFromAssembly(typeof(Bootstrap).Assembly))
            {
                if (!type.IsDefined(typeof(HarmonyPatch), false)) continue;
                if (type == typeof(FullControlArmorObservation)
                    || type == typeof(FullControlResidualPenetrationObservation)) continue;
                harmony.CreateClassProcessor(type).Patch();
            }
            Log.Message("[SEAF Weapons Lite] Frozen support arsenal initialized; armor observers await DefOf binding.");
        }
    }

    [StaticConstructorOnStartup]
    public static class LateArmorObservationBootstrap
    {
        static LateArmorObservationBootstrap()
        {
            if (StuffCategoryDefOf.Fabric == null || StuffCategoryDefOf.Leathery == null)
                throw new InvalidOperationException("Lite armor observers require bound native stuff categories.");
            var harmony = new Harmony("seaf.helldivers2.lite");
            harmony.CreateClassProcessor(typeof(FullControlArmorObservation)).Patch();
            harmony.CreateClassProcessor(typeof(FullControlResidualPenetrationObservation)).Patch();
            Log.Message("[SEAF Weapons Lite] Armor observers installed after native DefOf binding.");
        }
    }
}
