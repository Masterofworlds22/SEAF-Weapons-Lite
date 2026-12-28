using HarmonyLib;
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
            new Harmony("seaf.helldivers2.lite").PatchAll(typeof(Bootstrap).Assembly);
            Log.Message("[SEAF Weapons Lite] Vanilla support arsenal initialized.");
        }
    }
}
