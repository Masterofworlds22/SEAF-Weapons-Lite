using System;
using System.Collections.Generic;
using CombatExtended;
using HarmonyLib;
using Verse;

namespace SEAFHD2.CE
{
    // CE's normal discovery excludes items with neither generation nor trade.
    // Its compatibility callbacks run inside injection, including on settings
    // changes. Register before the first pass, ahead of CE's late IPatch install.
    [HarmonyPatch(typeof(AmmoInjector), nameof(AmmoInjector.InjectAmmos))]
    internal static class ODSTSpecialtySupplies
    {
        private static readonly Func<IEnumerable<ThingDef>> callback = UsedAmmo;

        private static void Prefix()
        {
            var callbacks = CombatExtended.Compatibility.Patches.UsedAmmoCallbacks;
            if (!callbacks.Contains(callback)) callbacks.Add(callback);
        }

        private static IEnumerable<ThingDef> UsedAmmo()
        {
            foreach (var item in ForWeapon("SEAFHD2_Weapon_M7S_Gun", "SEAFHD2_AmmoSet_9x30_caseless", true))
                yield return item;
            foreach (var item in ForWeapon("SEAFHD2_Weapon_M90A_Gun", "SEAFHD2_AmmoSet_8gauge", false))
                yield return item;
        }

        private static IEnumerable<ThingDef> ForWeapon(string weaponName, string setName, bool caseless)
        {
            var gun = DefDatabase<ThingDef>.GetNamedSilentFail(weaponName);
            if (!string.Equals(gun?.modContentPack?.PackageIdPlayerFacing, "seaf.helldivers2.lite",
                StringComparison.OrdinalIgnoreCase)) yield break;
            var set = gun.GetCompProperties<CompProperties_AmmoUser>()?.ammoSet;
            if (set?.defName != setName || set.modContentPack != gun.modContentPack || set.ammoTypes == null) yield break;
            foreach (var link in set.ammoTypes)
            {
                if (link?.ammo == null || link.projectile == null) continue;
                string ammo = link.ammo.defName;
                if (caseless)
                {
                    if (ammo is not ("SEAFHD2_Ammo_9x30_caseless_FMJ" or "SEAFHD2_Ammo_9x30_caseless_AP"
                        or "SEAFHD2_Ammo_9x30_caseless_HP" or "SEAFHD2_Ammo_9x30_caseless_FMJI"
                        or "SEAFHD2_Ammo_9x30_caseless_API")) continue;
                }
                else if (ammo is not ("Ammo_8Gauge_Buck" or "Ammo_8Gauge_Slug"
                    or "Ammo_8Gauge_ElectroSlug" or "Ammo_8Gauge_Flechette")) continue;
                yield return link.ammo;
            }
        }
    }
}
