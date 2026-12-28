using System.Linq;
using CombatExtended;
using HarmonyLib;
using Verse;

namespace SEAFHD2.CE
{
    // The shared ammo sets must still start with the ordinary Liberator,
    // Diligence and Punisher loads. Only select a variant on a new weapon.
    public sealed class CompProperties_InitialAmmo : CompProperties
    {
        public AmmoDef ammo;
        public CompProperties_InitialAmmo() { compClass = typeof(CompInitialAmmo); }
    }

    public sealed class CompInitialAmmo : ThingComp
    {
        public override void PostPostMake()
        {
            base.PostPostMake();
            var magazine = parent.TryGetComp<CompAmmoUser>();
            var choice = ((CompProperties_InitialAmmo)props).ammo;
            var links = magazine?.CurAmmoSet?.ammoTypes;
            if (links == null || choice == null) return;
            var link = links.FirstOrDefault(l => l.ammo == choice);
            if (link == null && Controller.settings.GenericAmmo && choice.defName == "Ammo_10Gauge_Slug")
                link = links.FirstOrDefault(l => l.ammo.ammoClass == choice.ammoClass);
            if (link == null) return;
            magazine.CurrentAmmo = link.ammo;
            magazine.SelectedAmmo = link.ammo;
        }
    }

    // CE's whole-set substitution would drop the SEAF-only flechette link.
    // Translate the stock inputs only, leaving the attached projectiles alone.
    [HarmonyPatch(typeof(AmmoGeneralizer), nameof(AmmoGeneralizer.GeneralizeAmmo))]
    internal static class BreakerGenericShells
    {
        private static void Postfix()
        {
            if (!Controller.settings.GenericAmmo) return;
            var generic = DefDatabase<AmmoSetDef>.GetNamedSilentFail("AmmoSet_Shotgun");
            MapShells(generic, "SEAFHD2_AmmoSet_12gauge");
            MapShells(generic, "SEAFHD2_AmmoSet_Conversion_SG_225IE");
        }

        private static void MapShells(AmmoSetDef generic, string setName)
        {
            var breaker = DefDatabase<AmmoSetDef>.GetNamedSilentFail(setName);
            if (generic?.ammoTypes == null || breaker?.ammoTypes == null) return;
            foreach (var link in breaker.ammoTypes)
            {
                if (!link.ammo.defName.StartsWith("Ammo_12Gauge_", System.StringComparison.Ordinal)) continue;
                var replacement = generic.ammoTypes.FirstOrDefault(l => l.ammo.ammoClass == link.ammo.ammoClass)?.ammo;
                if (replacement == null || replacement == link.ammo) continue;
                link.ammo.AmmoSetDefs.Remove(breaker);
                link.ammo = replacement;
                if (!replacement.AmmoSetDefs.Contains(breaker)) replacement.AmmoSetDefs.Add(breaker);
            }
        }
    }
}
