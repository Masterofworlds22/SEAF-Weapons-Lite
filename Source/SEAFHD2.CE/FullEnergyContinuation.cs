using System;
using System.Collections.Generic;
using System.Linq;
using CombatExtended;
using HarmonyLib;
using RimWorld;
using SEAFHD2.Core;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.Sound;

namespace SEAFHD2.CE
{
    /// <summary>Normal native CE finite-cell fire, including its late-false deterioration branch.
    /// No second count: a real launched projectile that bypassed OnCastSuccessful pays the native
    /// magazine once. All ordinary successful shots keep CE's own Notify_ShotFired unchanged.</summary>
    public class Verb_FiniteCellEnergyCE : Verb_ShootCE
    {
        private ProjectileCE pendingProjectile;
        protected bool NativeEmissionObserved { get; private set; }
        protected override ProjectileCE SpawnProjectile()
        {
            pendingProjectile = base.SpawnProjectile();
            return pendingProjectile;
        }
        public override bool TryCastShot()
        {
            ThingWithComps gun = EquipmentSource;
            CompAmmoUser ammo = CompAmmo;
            int count = ammo?.CurMagCount ?? 0;
            int before = numShotsFired;
            pendingProjectile = null;
            NativeEmissionObserved = false;
            bool accepted = false;
            try { accepted = base.TryCastShot(); return accepted; }
            finally
            {
                NativeEmissionObserved = accepted || numShotsFired != before || pendingProjectile?.equipment == gun && gun != null;
                if (NativeEmissionObserved && ammo?.UseAmmo == true && count > 0 && ammo.CurMagCount == count)
                {
                    ammo.Notify_ShotFired(1);
                    if (!ammo.CanBeFiredNow) ammo.TryStartReload();
                }
                pendingProjectile = null;
            }
        }
    }
}
