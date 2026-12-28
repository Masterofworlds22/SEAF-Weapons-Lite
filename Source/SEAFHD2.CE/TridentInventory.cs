using System;
using CombatExtended;
using HarmonyLib;
using RimWorld;
using SEAFHD2.Core;
using Verse;

namespace SEAFHD2.CE
{
    [StaticConstructorOnStartup]
    public static class TridentInventoryHooks
    {
        static TridentInventoryHooks()
        {
            CompThermalWeapon.InventoryChanged += pawn => pawn.TryGetComp<CompInventory>()?.UpdateInventory();
        }

        public static bool ThermalEligible(Pawn pawn, ThingWithComps weapon)
        {
            CompThermalWeapon thermal = weapon?.TryGetComp<CompThermalWeapon>();
            if (thermal == null)
                return true;
            // Automatic fallback chooses a weapon that can actually emit now. The currently
            // equipped Conserve weapon separately waits through hysteresis; manual selection
            // can still equip a hot/burned weapon and replace its sink.
            return thermal.CanEmit(pawn);
        }
    }
}
