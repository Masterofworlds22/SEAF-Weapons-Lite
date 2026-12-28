using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace SEAFHD2.CE
{
    public sealed class BallisticBlastProperties : DefModExtension
    {
        public float radius = 1f;
        public int damage = -1;
        public DamageDef damageDef;
        public float armorPenetration = -1f;
        public int armingDelay;
        public SoundDef sound;
        public bool applyDamageToExplosionCellsNeighbors;
        public bool damageFalloff = true;
        public float chanceToStartFire;
    }

    /// <summary>Bullet owns direct damage. One native explosion owns splash;
    /// native Projectile_Explosive is deliberately not involved.</summary>
    public class Projectile_BallisticExplosive : Bullet
    {
        private bool blastCommitted;
        private int flightTicks;
        public int FlightTicks => flightTicks;
        public bool BlastCommitted => blastCommitted;
        public override int UpdateRateTicks => 1;
        protected override void TickInterval(int delta)
        { flightTicks += delta; base.TickInterval(delta); }
        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            if (Destroyed || blastCommitted) return;
            blastCommitted = true;
            Map impactMap = Map;
            IntVec3 cell = ExactPosition.ToIntVec3();
            if (hitThing?.Spawned == true && hitThing.Map == impactMap)
            {
                // Native interception can discover an occupied cell before
                // moving Position to the segment endpoint. Keep splash on the
                // actual struck footprint, including a multi-cell building.
                CellRect occupied = hitThing.OccupiedRect();
                cell = new IntVec3(Mathf.Clamp(cell.x, occupied.minX, occupied.maxX), 0,
                    Mathf.Clamp(cell.z, occupied.minZ, occupied.maxZ));
            }
            Thing source = launcher;
            ThingDef sourceWeapon = equipmentDef;
            BallisticBlastProperties blast = def.GetModExtension<BallisticBlastProperties>();
            base.Impact(hitThing, blockedByShield);
            if (impactMap == null || !cell.InBounds(impactMap) || blast == null
                || blast.radius <= 0 || flightTicks < Math.Max(0, blast.armingDelay)) return;
            GenExplosion.DoExplosion(cell, impactMap, blast.radius, blast.damageDef ?? DamageDefOf.Bomb,
                source, blast.damage, blast.armorPenetration, blast.sound, sourceWeapon, def, hitThing,
                applyDamageToExplosionCellsNeighbors: blast.applyDamageToExplosionCellsNeighbors,
                chanceToStartFire: blast.chanceToStartFire, damageFalloff: blast.damageFalloff);
        }
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref blastCommitted, "seafVanillaBlastCommitted");
            Scribe_Values.Look(ref flightTicks, "seafVanillaFlightTicks");
        }
    }

    public sealed class CompProperties_SealedLauncher : CompProperties
    {
        public int tubes = 1;
        public CompProperties_SealedLauncher() { compClass = typeof(CompSealedLauncher); }
    }

    /// <summary>Only a completed native projectile Launch spends a sealed tube.
    /// Empty launchers remain available for steering until their last flight ends.</summary>
    public sealed class CompSealedLauncher : ThingComp
    {
        private int remaining = -1;
        private int launches;
        private List<Projectile> flights = new List<Projectile>();
        public CompProperties_SealedLauncher Props => (CompProperties_SealedLauncher)props;
        public int RemainingTubes => remaining < 0 ? Math.Max(1, Props.tubes) : remaining;
        public int NativeLaunchCount => launches;
        public int ActiveFlightCount { get { PruneFlights(); return flights.Count; } }
        public override void PostPostMake() { base.PostPostMake(); remaining = Math.Max(1, Props.tubes); }
        private void PruneFlights() { flights.RemoveAll(p => p == null || p.Destroyed); }
        internal bool RegisterLaunched(Projectile projectile)
        {
            if (projectile == null || projectile.Destroyed || parent.Destroyed || RemainingTubes <= 0) return false;
            remaining = RemainingTubes - 1;
            ++launches;
            if (!flights.Contains(projectile)) flights.Add(projectile);
            if (remaining == 0) projectile.Map?.GetComponent<SealedLauncherMapComponent>().Watch(parent);
            return true;
        }
        internal void FlightResolved(Projectile projectile, Map sourceMap)
        {
            flights.Remove(projectile);
            if (!parent.Destroyed && RemainingTubes == 0)
                (sourceMap ?? parent.MapHeld)?.GetComponent<SealedLauncherMapComponent>().Watch(parent);
        }
        internal bool DisposeIfSpent()
        {
            if (parent.Destroyed) return true;
            if (RemainingTubes != 0 || ActiveFlightCount != 0) return false;
            parent.Destroy(DestroyMode.Vanish);
            return true;
        }
        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);
            if (RemainingTubes == 0) parent.Map?.GetComponent<SealedLauncherMapComponent>().Watch(parent);
        }
        public override void Notify_Equipped(Pawn pawn)
        {
            base.Notify_Equipped(pawn);
            if (RemainingTubes == 0) pawn.Map?.GetComponent<SealedLauncherMapComponent>().Watch(parent);
        }
        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref remaining, "seafVanillaSealedTubes", -1);
            Scribe_Values.Look(ref launches, "seafVanillaSealedLaunches");
            Scribe_Collections.Look(ref flights, "seafVanillaSealedFlights", LookMode.Reference);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                remaining = Mathf.Clamp(RemainingTubes, 0, Math.Max(1, Props.tubes));
                if (flights == null) flights = new List<Projectile>();
                PruneFlights();
                if (remaining == 0) parent.MapHeld?.GetComponent<SealedLauncherMapComponent>().Watch(parent);
            }
        }
        public override bool CompAllowVerbCast(Verb verb) => RemainingTubes > 0 && base.CompAllowVerbCast(verb);
        public override string CompInspectStringExtra() => $"Sealed tubes: {RemainingTubes}/{Math.Max(1, Props.tubes)}; cannot reload.";
    }

    public sealed class SealedLauncherMapComponent : MapComponent
    {
        private readonly List<ThingWithComps> pending = new List<ThingWithComps>();
        public SealedLauncherMapComponent(Map map) : base(map) { }
        public void Watch(ThingWithComps weapon)
        { if (weapon != null && !weapon.Destroyed && !pending.Contains(weapon)) pending.Add(weapon); }
        public override void MapComponentTick()
        {
            for (int i = pending.Count - 1; i >= 0; --i)
            {
                ThingWithComps weapon = pending[i];
                if (weapon == null || weapon.Destroyed || weapon.TryGetComp<CompSealedLauncher>()?.DisposeIfSpent() != false)
                    pending.RemoveAt(i);
            }
        }
        public override void FinalizeInit()
        {
            base.FinalizeInit();
            foreach (Thing thing in map.listerThings.AllThings)
                if (thing is ThingWithComps item && item.TryGetComp<CompSealedLauncher>()?.RemainingTubes == 0) Watch(item);
            foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned)
            {
                ThingWithComps primary = pawn.equipment?.Primary;
                if (primary?.TryGetComp<CompSealedLauncher>()?.RemainingTubes == 0) Watch(primary);
                if (pawn.inventory == null) continue;
                foreach (Thing thing in pawn.inventory.innerContainer)
                    if (thing is ThingWithComps item && item.TryGetComp<CompSealedLauncher>()?.RemainingTubes == 0) Watch(item);
            }
        }
        public override void MapRemoved() { pending.Clear(); base.MapRemoved(); }
    }

    public sealed class Verb_SealedLauncher : Verb_Shoot
    {
        public CompSealedLauncher Sealed => EquipmentSource?.TryGetComp<CompSealedLauncher>();
        public override bool Available() => Sealed?.RemainingTubes > 0 && base.Available();
        protected override bool TryCastShot()
        {
            CompSealedLauncher tubes = Sealed;
            if (tubes == null || tubes.RemainingTubes <= 0) return false;
            CompLaserGuidance guide = EquipmentSource.TryGetComp<CompLaserGuidance>();
            if (guide != null) guide.DesignationTarget = currentTarget;
            int before = tubes.NativeLaunchCount;
            bool fired = base.TryCastShot();
            return fired && tubes.NativeLaunchCount == before + 1;
        }
    }

    public class Projectile_SealedExplosive : Projectile_BallisticExplosive
    {
        private ThingWithComps sealedWeapon;
        public ThingWithComps SealedWeapon => sealedWeapon;
        public override void Launch(Thing launcher, Vector3 origin, LocalTargetInfo usedTarget,
            LocalTargetInfo intendedTarget, ProjectileHitFlags hitFlags, bool preventFriendlyFire = false,
            Thing equipment = null, ThingDef targetCoverDef = null)
        {
            CompSealedLauncher tubes = equipment?.TryGetComp<CompSealedLauncher>();
            if (tubes == null || tubes.RemainingTubes <= 0) { Destroy(DestroyMode.Vanish); return; }
            base.Launch(launcher, origin, usedTarget, intendedTarget, hitFlags, preventFriendlyFire, equipment, targetCoverDef);
            sealedWeapon = equipment as ThingWithComps;
            tubes.RegisterLaunched(this);
        }
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref sealedWeapon, "seafVanillaSealedWeapon");
        }
        public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
        {
            Map sourceMap = Map;
            base.Destroy(mode);
            sealedWeapon?.TryGetComp<CompSealedLauncher>()?.FlightResolved(this, sourceMap);
        }
    }
}
