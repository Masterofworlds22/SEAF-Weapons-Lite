using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using SEAFHD2.Core;
using UnityEngine;
using Verse;
using Verse.AI;

namespace SEAFHD2.CE
{
    // These XML identities deliberately match the mutually exclusive CE backend.
    public class ArcBeamExtension : DefModExtension
    {
        public bool arc;
        public float buildup = .45f, buildupDecayPerSecond = .1f;
        public int buildupDelayTicks = 30, stunTicks = 18, refractoryTicks = 120, chainTargets;
        public float chainRange = 6, chainDamageFactor = .75f, acquisitionConeDegrees = 12;
        public float ignitionDwellSeconds, ignitionChancePerSecond = .2f;
    }
    public class PlasmaRadialExtension : DefModExtension
    {
        public DamageDef damageDef;
        public float innerRadius = .5f, outerRadius = 1.2f, damage = 8, innerAP = 12, outerAP = 6, edgeFraction = .5f;
        public bool applyDirect = true;
    }
    public class DamageWorker_EnergySharp : DamageWorker_AddInjury { }
    internal static class EnergyEmissionObservation
    {
        internal struct Scope { internal Thing Equipment; internal int Count; }
        [ThreadStatic] private static Scope current;
        internal static Scope Begin(Thing equipment)
        { Scope previous = current; current = new Scope { Equipment = equipment }; return previous; }
        internal static void Launched(Thing equipment)
        { if (ReferenceEquals(current.Equipment, equipment)) ++current.Count; }
        internal static bool End(Scope previous)
        { bool emitted = current.Count > 0; current = previous; return emitted; }
    }
    public class CompProperties_EnergyDischarge : CompProperties
    {
        public CompProperties_EnergyDischarge() { compClass = typeof(CompEnergyDischarge); }
    }
    public class CompEnergyDischarge : ThingComp
    {
        public long currentSerial;
        public readonly HashSet<Thing> ContactTargets = new HashSet<Thing>();
        public readonly HashSet<Thing> DamagedTargets = new HashSet<Thing>();
        private int lastContactTick = -1, dwellStartedTick = -1, lastIgnitionCheck = -99999;
        private Thing dwellVictim;
        public void Begin()
        {
            currentSerial = Current.Game.GetComponent<EnergyControlGameComponent>().NextSerial();
            ContactTargets.Clear(); DamagedTargets.Clear();
        }
        public void Contact(Thing victim, ArcBeamExtension p, Pawn instigator, int interval, long serial)
        {
            if (p == null || serial == 0 || !DamagedTargets.Add(victim)) return;
            int tick = GenTicks.TicksGame;
            if (p.arc && victim is Pawn pawn)
                Current.Game.GetComponent<EnergyControlGameComponent>().QualifyingHit(pawn, instigator, serial, p);
            if (p.ignitionDwellSeconds <= 0) return;
            if (dwellVictim != victim || lastContactTick < 0 || tick - lastContactTick > interval + 1)
            { dwellVictim = victim; dwellStartedTick = tick; }
            lastContactTick = tick;
            if (tick - dwellStartedTick < p.ignitionDwellSeconds * 60 || tick - lastIgnitionCheck < 60) return;
            lastIgnitionCheck = tick;
            if (!victim.Destroyed && victim.GetStatValue(StatDefOf.Flammability) > 0 && Rand.Chance(p.ignitionChancePerSecond))
                victim.TryAttachFire(.1f, instigator);
        }
        public override void PostExposeData()
        {
            base.PostExposeData();
            // A discharge is synchronous; transient dwell cannot bridge a save/load interruption.
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            { currentSerial = 0; ContactTargets.Clear(); DamagedTargets.Clear(); dwellVictim = null; lastContactTick = dwellStartedTick = -1; }
        }
    }

    public class Verb_ArcCE : Verb_Shoot
    {
        protected override bool TryCastShot()
        {
            CompEnergyDischarge discharge = EquipmentSource?.TryGetComp<CompEnergyDischarge>();
            discharge?.Begin();
            LocalTargetInfo requested = currentTarget;
            ArcBeamExtension p = Projectile?.GetModExtension<ArcBeamExtension>();
            if (p?.arc == true && CasterPawn?.Spawned == true)
            {
                Vector3 start = caster.DrawPos, forward = (requested.CenterVector3 - start).Yto0();
                Pawn selected = caster.Map.mapPawns.AllPawnsSpawned
                    .Where(v => v != caster && !v.Dead && (v.TrueCenter() - start).Yto0().magnitude <= verbProps.range
                        && Vector3.Angle(forward, (v.TrueCenter() - start).Yto0()) <= p.acquisitionConeDegrees
                        && GenSight.LineOfSight(caster.Position, v.Position, caster.Map, true))
                    .OrderBy(v => discharge?.ContactTargets.Contains(v) == true ? 1 : 0)
                    .ThenBy(v => v == requested.Thing ? 0 : 1).ThenBy(v => v.Position.DistanceToSquared(caster.Position))
                    .ThenBy(v => v.thingIDNumber).FirstOrDefault();
                if (selected != null) { discharge?.ContactTargets.Add(selected); currentTarget = selected; }
            }
            try { return base.TryCastShot(); }
            finally { currentTarget = requested; }
        }
    }

    public class Verb_ThermalCE : Verb_Shoot
    {
        public CompThermalWeapon Thermal => EquipmentSource?.TryGetComp<CompThermalWeapon>();
        private Pawn owner;
        private Job job;
        private int jobId;
        private Map ownerMap;
        private IntVec3 origin;
        private LocalTargetInfo intent = LocalTargetInfo.Invalid;
        private bool bound, waitingForThermal, freshAcquisition;
        protected override int ShotsPerBurst => Thermal == null ? 1 : EnergyMath.ThermalSessionBound(
            Thermal.Props.capacity, Thermal.Props.heatPerEvent, Thermal.Props.eventIntervalTicks,
            Thermal.Props.coolingDelayTicks, Thermal.Props.coolingPerSecond);
        public override float WarmupTime
        {
            get
            {
                float factor = CasterPawn?.GetStatValue(StatDefOf.AimingDelayFactor) ?? 1;
                return factor > 0 && !float.IsNaN(factor) && !float.IsInfinity(factor)
                    ? (Thermal?.Props.acquisitionTicks ?? 84) / (60f * factor) : base.WarmupTime;
            }
        }
        private bool OwnsOrder => bound && owner != null && owner.Spawned && !owner.Dead && !owner.Downed
            && owner.equipment?.Primary == EquipmentSource && owner.CurJob == job && job?.loadID == jobId
            && owner.Map == ownerMap && owner.Position == origin && owner.pather?.Moving != true && currentTarget == intent;
        public override bool TryStartCastOn(LocalTargetInfo target, LocalTargetInfo destination, bool surpriseAttack = false,
            bool canHitNonTargetPawns = true, bool preventFriendlyFire = false, bool nonInterruptingSelfCast = false)
        {
            if (bound && (!OwnsOrder || intent != target)) Abort();
            if (!Bursting && !WarmingUp)
            {
                Pawn pawn = CasterPawn;
                if (pawn?.CurJob == null || Thermal?.IsHeldBy(pawn) != true || pawn.pather?.Moving == true) return false;
                owner = pawn; job = pawn.CurJob; jobId = job.loadID; ownerMap = pawn.Map; origin = pawn.Position; intent = target; bound = true;
            }
            bool result;
            try { result = base.TryStartCastOn(target, destination, surpriseAttack, canHitNonTargetPawns, preventFriendlyFire, nonInterruptingSelfCast); }
            catch { Reset(); throw; }
            if (!result && !Bursting && !WarmingUp) Reset();
            return result;
        }
        public override bool Available()
        {
            CompThermalWeapon thermal = Thermal;
            thermal?.Advance();
            return base.Available() && thermal != null && thermal.State.InstalledSink && !thermal.State.Burned && thermal.State.ActiveReplacement == 0;
        }
        public override void WarmupComplete()
        {
            if (!OwnsOrder || !intent.IsValid || intent.ThingDestroyed) { Abort(); return; }
            if (!Thermal.CanEmit(owner))
            {
                if (Thermal.State.Burned || !Thermal.State.InstalledSink || Thermal.State.ActiveReplacement != 0) { Abort(); return; }
                waitingForThermal = freshAcquisition = true;
                owner.stances.SetStance(new Stance_Warmup(Thermal.TicksUntilResume, intent, this)); return;
            }
            if (waitingForThermal || freshAcquisition)
            {
                waitingForThermal = freshAcquisition = false;
                owner.stances.SetStance(new Stance_Warmup(Thermal.Props.acquisitionTicks, intent, this)); return;
            }
            base.WarmupComplete();
        }
        protected override bool TryCastShot()
        {
            if (!OwnsOrder || !intent.IsValid || intent.ThingDestroyed) { Abort(); return false; }
            CompThermalWeapon thermal = Thermal;
            Pawn pawn = owner;
            long token = thermal.ReserveEmission(pawn);
            if (token == 0) { EquipmentSource.TryGetComp<CompSustainedBeam>()?.Stop("thermal-gate"); return false; }
            EquipmentSource.TryGetComp<CompEnergyDischarge>()?.Begin();
            EnergyEmissionObservation.Scope previous = EnergyEmissionObservation.Begin(EquipmentSource);
            try { return base.TryCastShot(); }
            finally { thermal.CommitEmission(token, EnergyEmissionObservation.End(previous), pawn); }
        }
        internal void EquippedTick(Pawn pawn)
        {
            Thermal?.Advance();
            if (bound && !OwnsOrder) { Abort(); return; }
            if (waitingForThermal && Thermal.CanEmit(pawn)) WarmupComplete();
        }
        private void Abort()
        {
            Pawn pawn = CasterPawn;
            Reset();
            if (pawn?.stances?.curStance is Stance_Busy busy && busy.verb == this) pawn.stances.CancelBusyStanceSoft();
        }
        public override void Reset()
        {
            EquipmentSource?.TryGetComp<CompSustainedBeam>()?.Stop("verb-reset");
            bound = waitingForThermal = freshAcquisition = false; owner = null; job = null; ownerMap = null; intent = LocalTargetInfo.Invalid;
            base.Reset();
        }
        public override void ExposeData() { base.ExposeData(); if (Scribe.mode == LoadSaveMode.PostLoadInit) Reset(); }
    }

    [HarmonyPatch(typeof(Pawn_EquipmentTracker), nameof(Pawn_EquipmentTracker.EquipmentTrackerTick))]
    internal static class EnergyEquipmentTick
    {
        private static void Postfix(Pawn_EquipmentTracker __instance)
        {
            if (__instance.Primary?.TryGetComp<CompEquippable>()?.PrimaryVerb is Verb_ThermalCE thermal) thermal.EquippedTick(__instance.pawn);
        }
    }

    public class EnergyBeamCE : Bullet
    {
        private long serial;
        private float damageScale = 1;
        private int chainsRemaining = -1;
        private HashSet<Thing> chainVictims = new HashSet<Thing>();
        private bool impacted;
        public override int DamageAmount => Mathf.RoundToInt(base.DamageAmount * damageScale);
        internal CompEnergyDischarge Source => (equipment as ThingWithComps)?.TryGetComp<CompEnergyDischarge>();
        internal bool MatchesPrimary(DamageInfo dinfo) => dinfo.Def == def.projectile.damageDef
            && dinfo.Instigator == launcher && dinfo.Weapon == equipmentDef;
        internal void QualifyingInjury(Pawn victim)
        {
            Source?.Contact(victim, def.GetModExtension<ArcBeamExtension>(), launcher as Pawn,
                (equipment as ThingWithComps)?.TryGetComp<CompThermalWeapon>()?.Props.eventIntervalTicks ?? 6, serial);
        }
        public override void Launch(Thing launcher, Vector3 origin, LocalTargetInfo usedTarget, LocalTargetInfo intendedTarget,
            ProjectileHitFlags hitFlags, bool preventFriendlyFire = false, Thing equipment = null, ThingDef targetCoverDef = null)
        {
            base.Launch(launcher, origin, usedTarget, intendedTarget, hitFlags, preventFriendlyFire, equipment, targetCoverDef);
            EnergyEmissionObservation.Launched(equipment);
            if (serial == 0) serial = Source?.currentSerial ?? 0;
            // Advance the ACTUAL native projectile path, including every intervening free-intercept
            // check. Never jump directly to ImpactSomething or apply a second synthetic ray.
            int budget = Math.Min(10000, Math.Max(1, ticksToImpact + 1));
            for (int i = 0; i < budget && Spawned && !Destroyed; ++i) base.TickInterval(1);
            if (Spawned && !Destroyed) Destroy(DestroyMode.Vanish);
        }
        protected override void DrawAt(Vector3 drawLoc, bool flip = false) { }
        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            if (impacted) return;
            impacted = true;
            Map map = Map; Vector3 contact = hitThing?.TrueCenter() ?? ExactPosition;
            ArcBeamExtension p = def.GetModExtension<ArcBeamExtension>();
            if (p?.arc == true)
            {
                ArcTraceSegment trace = map.GetComponent<ArcTraceMapComponent>().Register(origin, contact,
                    chainsRemaining < 0 ? 0 : Math.Max(1, p.chainTargets - chainsRemaining), equipment);
                if (trace != null) { trace.Contact = hitThing; trace.ContactResolved = true; }
            }
            else
            {
                var session = (equipment as ThingWithComps)?.TryGetComp<CompSustainedBeam>();
                session?.NativeTrace(launcher as Pawn, origin, contact);
                if (!blockedByShield) session?.ObserveLaserHit(launcher as Pawn, hitThing);
            }
            EnergyBeamCE previous = EnergyFinalInjuryObservation.Active;
            Thing oldVictim = EnergyFinalInjuryObservation.Victim;
            EnergyFinalInjuryObservation.Active = this; EnergyFinalInjuryObservation.Victim = hitThing;
            try { base.Impact(hitThing, blockedByShield); }
            finally { EnergyFinalInjuryObservation.Active = previous; EnergyFinalInjuryObservation.Victim = oldVictim; }
            if (blockedByShield || p?.arc != true || !(hitThing is Pawn) || map == null) return;
            if (chainsRemaining < 0) chainsRemaining = p.chainTargets;
            if (chainsRemaining <= 0) return;
            chainVictims.Add(hitThing); chainVictims.Add(launcher);
            Pawn next = map.mapPawns.AllPawnsSpawned.Where(v => !v.Dead && !chainVictims.Contains(v)
                && (v.TrueCenter() - contact).Yto0().magnitude <= p.chainRange
                && GenSight.LineOfSight(contact.ToIntVec3(), v.Position, map, true))
                .OrderBy(v => (v.TrueCenter() - contact).Yto0().sqrMagnitude).ThenBy(v => v.thingIDNumber).FirstOrDefault();
            if (next == null) return;
            var chain = (EnergyBeamCE)ThingMaker.MakeThing(def);
            chain.serial = serial; chain.damageScale = damageScale * p.chainDamageFactor; chain.chainsRemaining = chainsRemaining - 1;
            foreach (Thing victim in chainVictims) chain.chainVictims.Add(victim);
            GenSpawn.Spawn(chain, contact.ToIntVec3(), map);
            chain.Launch(launcher, contact, next, next, ProjectileHitFlags.All, false, equipment);
        }
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref serial, "vanillaEnergySerial"); Scribe_Values.Look(ref damageScale, "vanillaEnergyScale", 1);
            Scribe_Values.Look(ref chainsRemaining, "vanillaEnergyChains", -1); Scribe_Values.Look(ref impacted, "vanillaEnergyImpacted");
            Scribe_Collections.Look(ref chainVictims, "vanillaEnergyVictims", LookMode.Reference);
            if (Scribe.mode == LoadSaveMode.PostLoadInit) chainVictims ??= new HashSet<Thing>();
        }
    }

    // The native method receives the post-armor DamageInfo, including conversion to Blunt.
    // Scope identity fences unrelated and nested injuries; its positive return is finalized injury.
    [HarmonyPatch]
    internal static class EnergyFinalInjuryObservation
    {
        [ThreadStatic] internal static EnergyBeamCE Active;
        [ThreadStatic] internal static Thing Victim;
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(DamageWorker_AddInjury), "FinalizeAndAddInjury",
            new[] { typeof(Pawn), typeof(Hediff_Injury), typeof(DamageInfo), typeof(DamageWorker.DamageResult) });
        private static void Postfix(Pawn pawn, DamageInfo dinfo, float __result)
        {
            EnergyBeamCE beam = Active;
            if (beam == null || pawn != Victim || __result <= 0 || !beam.MatchesPrimary(dinfo)) return;
            beam.QualifyingInjury(pawn);
        }
    }

    public sealed class ArcVictimRecord : IExposable
    {
        public ArcControlState state = new ArcControlState();
        public void ExposeData()
        {
            Scribe_Values.Look(ref state.Buildup, "buildup"); Scribe_Values.Look(ref state.LastHitTick, "lastHitTick", -1);
            Scribe_Values.Look(ref state.LastUpdateTick, "lastUpdateTick", -1); Scribe_Values.Look(ref state.RefractoryUntil, "refractoryUntil");
            Scribe_Values.Look(ref state.LastDischarge, "lastDischarge");
        }
    }
    public class EnergyControlGameComponent : GameComponent
    {
        private long serial;
        private Dictionary<Pawn, ArcVictimRecord> records = new Dictionary<Pawn, ArcVictimRecord>();
        private List<Pawn> workingKeys;
        private List<ArcVictimRecord> workingValues;
        public EnergyControlGameComponent(Game game) { }
        public long NextSerial() { serial = serial == long.MaxValue ? 1 : serial + 1; return serial; }
        public void QualifyingHit(Pawn target, Pawn source, long discharge, ArcBeamExtension p)
        {
            if (target.Dead || target.Downed || target.stances?.stunner == null) return;
            if (!records.TryGetValue(target, out ArcVictimRecord record)) records[target] = record = new ArcVictimRecord();
            int oldRefractory = record.state.RefractoryUntil;
            if (!record.state.QualifyingHit(discharge, GenTicks.TicksGame, p.buildup, p.buildupDecayPerSecond, p.buildupDelayTicks, p.refractoryTicks)) return;
            int before = target.stances.stunner.StunTicksLeft;
            target.stances.stunner.StunFor(p.stunTicks, source);
            if (target.stances.stunner.StunTicksLeft <= before) record.state.RefractoryUntil = oldRefractory;
        }
        public override void ExposeData()
        {
            Scribe_Values.Look(ref serial, "SEAFHD2_energySerial");
            ControlRecords.Look(ref records, "SEAFHD2_arcControl", ref workingKeys, ref workingValues);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                records ??= new Dictionary<Pawn, ArcVictimRecord>();
                foreach (ArcVictimRecord record in records.Values) if (record != null) serial = Math.Max(serial, record.state.LastDischarge);
            }
        }
        public override void GameComponentTick()
        {
            if (GenTicks.TicksGame % 60000 == 0)
                foreach (Pawn pawn in records.Keys.Where(p => p == null || p.Destroyed || p.Dead).ToList()) records.Remove(pawn);
        }
    }
}
