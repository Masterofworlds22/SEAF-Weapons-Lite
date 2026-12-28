using System;
using System.Collections.Generic;
using System.Linq;
using CombatExtended;
using CombatExtended.Lasers;
using HarmonyLib;
using RimWorld;
using SEAFHD2.Core;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace SEAFHD2.CE
{

    public class PlasmaRadialExtension : DefModExtension
    {
        public DamageDef damageDef;
        public float innerRadius = .5f;
        public float outerRadius = 1.2f;
        public float damage = 8;
        public float innerAP = 12;
        public float outerAP = 6;
        public float edgeFraction = .5f;
        public bool applyDirect = true;
    }

    public class ArcBeamExtension : DefModExtension
    {
        public bool arc;
        public float buildup = .45f;
        public float buildupDecayPerSecond = .1f;
        public int buildupDelayTicks = 30;
        public int stunTicks = 18;
        public int refractoryTicks = 120;
        public int chainTargets;
        public float chainRange = 6;
        public float chainDamageFactor = .75f;
        public float acquisitionConeDegrees = 12f;
        public float ignitionDwellSeconds;
        public float ignitionChancePerSecond = .2f;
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
        public int lastContactTick = -1;
        public int dwellStartedTick = -1;
        public int lastIgnitionCheck = -99999;
        public Thing dwellVictim;
        public void Begin()
        {
            currentSerial = Current.Game.GetComponent<EnergyControlGameComponent>().NextSerial();
            ContactTargets.Clear();
            DamagedTargets.Clear();
        }
        public void Contact(Thing victim, ArcBeamExtension p, Pawn instigator, int interval)
        {
            int tick = Find.TickManager.TicksGame;
            if (p.arc && victim is Pawn pawn)
                Current.Game.GetComponent<EnergyControlGameComponent>().QualifyingHit(pawn, instigator, currentSerial, p);
            if (p.ignitionDwellSeconds <= 0) return;
            if (dwellVictim != victim || lastContactTick < 0 || tick - lastContactTick > interval + 1)
            { dwellVictim = victim; dwellStartedTick = tick; }
            lastContactTick = tick;
            if (tick - dwellStartedTick < p.ignitionDwellSeconds * 60 || tick - lastIgnitionCheck < 60) return;
            lastIgnitionCheck = tick;
            // Successful primary Sharp injury is a prerequisite; native ignition eligibility,
            // flammability and subsequent heat resistance still apply.
            if (victim.GetStatValue(StatDefOf.Flammability) > 0 && Rand.Chance(p.ignitionChancePerSecond))
                victim.TryAttachFire(.1f, instigator);
        }
    }

    /// <summary>CE owns injury. Actual finalized primary Sharp injury, after native armor,
    /// qualifies control/dwell; redirected blunt and nested secondaries do not.</summary>
    public class DamageWorker_EnergySharp : DamageWorker_AddInjury
    {
        public override DamageResult Apply(DamageInfo dinfo, Thing victim)
        {
            // Delayed ordnance supplies an independent saved launch context. Its
            // explicit outer observation owns control and must not inspect today's gun.
            if (FullControl.HasPrimaryObservation(victim, dinfo)) return base.Apply(dinfo, victim);
            ArcBeamExtension p = dinfo.Weapon?.GetModExtension<ArcBeamExtension>();
            Pawn shooter = dinfo.Instigator as Pawn;
            ThingWithComps gun = shooter?.equipment?.Primary;
            CompEnergyDischarge source = gun?.TryGetComp<CompEnergyDischarge>();
            using (PrimaryInjuryObservation observed = FullControl.BeginPrimaryObservation(victim, dinfo.Def, dinfo.Weapon,
                source?.currentSerial ?? 0, dinfo.Instigator))
            {
                DamageResult result = base.Apply(dinfo, victim);
                if (observed.PositivePrimarySharpInjury && p != null && source?.currentSerial > 0
                    && gun.TryGetComp<CompEquippable>()?.PrimaryVerb is Verb_ShootCE verb && verb.Projectile == dinfo.Weapon)
                {
                    source.DamagedTargets.Add(victim);
                    source.Contact(victim, p, shooter, gun.TryGetComp<CompThermalWeapon>()?.Props.eventIntervalTicks ?? 6);
                }
                return result;
            }
        }
    }

    public class Verb_ArcCE : Verb_ShootCE
    {
        public override bool TryCastShot()
        {
            EquipmentSource?.TryGetComp<CompEnergyDischarge>()?.Begin();
            return base.TryCastShot();
        }
        protected override ProjectileCE SpawnProjectile()
        {
            ProjectileCE shot = base.SpawnProjectile();
            if (shot is EnergyBeamCE beam) beam.sourceDischarge = EquipmentSource?.TryGetComp<CompEnergyDischarge>();
            return shot;
        }
    }

    public class EnergyBeamCE : LaserBeamCE
    {
        public CompEnergyDischarge sourceDischarge;
        public bool observedNativeImpact;
        public float damageScale = 1;
        public readonly HashSet<Thing> chainVictims = new HashSet<Thing>();
        public int chainsRemaining = -1;
        private Map capturedMap;
        private IntVec3 contactCell;
        private Vector3 contactCenter;
        private bool contactedPawn;
        private bool nativeTracePresented;
        private Vector3 arcTraceOrigin;
        private ArcTraceSegment arcTrace;
        public override float DamageAmount => base.DamageAmount * damageScale;
        public override void SpawnBeam(Vector3 a, Vector3 b)
        {
            if (def.GetModExtension<ArcBeamExtension>()?.arc == true)
            {
                if (nativeTracePresented) return;
                nativeTracePresented = true;
                // Primary rays begin at CE's actual muzzle. A chained ray begins at
                // the preceding contact, not a second fictitious 0.9-cell barrel.
                Vector3 start = chainsRemaining >= 0 ? arcTraceOrigin : a;
                arcTrace = Map?.GetComponent<ArcTraceMapComponent>().Register(start, b,
                    chainsRemaining < 0 ? 0 : Math.Max(1, def.GetModExtension<ArcBeamExtension>().chainTargets - chainsRemaining), equipment);
                return;
            }
            CompSustainedBeam presentation = (equipment as ThingWithComps)?.TryGetComp<CompSustainedBeam>();
            if (presentation == null) { base.SpawnBeam(a, b); return; }
            // ProjectileCE supplies the actual traced endpoints before applying impact.
            // Shield reflections are visual sub-rays, not replacements for the main line.
            if (nativeTracePresented) return;
            nativeTracePresented = true;
            presentation.NativeTrace(launcher as Pawn, a, b);
        }
        public override void RayCast(Thing launcher, VerbProperties verbProps, Vector2 origin, float shotAngle, float shotRotation, float shotHeight = 0f, float shotSpeed = -1f, float spreadDegrees = 0f, float aperatureSize = .03f, Thing equipment = null, bool useSameHeight = false, float effectiveRange = 0f)
        {
            nativeTracePresented = false;
            arcTrace = null;
            arcTraceOrigin = new Vector3(origin.x, shotHeight, origin.y);
            ArcBeamExtension p = def.GetModExtension<ArcBeamExtension>();
            if (p?.arc == true && chainsRemaining < 0 && sourceDischarge != null)
            {
                // Arc contacts acquire independently inside a bounded forward cone. CE still
                // traces each resulting ray through cover/terrain/shields. Friendlies remain
                // eligible contacts, matching the deliberately dangerous source weapon.
                float radians = shotRotation * Mathf.Deg2Rad + Mathf.PI * .5f;
                Vector3 forward = new Vector3(Mathf.Cos(radians), 0, Mathf.Sin(radians));
                Vector3 start = new Vector3(origin.x, shotHeight, origin.y);
                float acquisitionRange = effectiveRange > 0f ? effectiveRange : verbProps.range;
                Pawn selected = launcher.Map.mapPawns.AllPawnsSpawned
                    .Where(v => v != launcher && !v.Dead && (v.TrueCenter() - start).Yto0().magnitude <= acquisitionRange
                        && Vector3.Angle(forward, (v.TrueCenter() - start).Yto0()) <= p.acquisitionConeDegrees
                        && GenSight.LineOfSight(start.ToIntVec3(), v.Position, launcher.Map, true))
                    .OrderBy(v => sourceDischarge.ContactTargets.Contains(v) ? 1 : 0)
                    .ThenBy(v => v == intendedTargetThing ? 0 : 1)
                    .ThenBy(v => (v.TrueCenter() - start).Yto0().sqrMagnitude)
                    .ThenBy(v => v.thingIDNumber).FirstOrDefault();
                if (selected != null)
                {
                    sourceDischarge.ContactTargets.Add(selected);
                    intendedTarget = selected;
                    Vector3 destination = CE_Utility.GetBoundsFor(selected).center;
                    Vector3 delta = destination - start;
                    shotRotation = Mathf.Atan2(-delta.x, delta.z) * Mathf.Rad2Deg;
                    shotAngle = Mathf.Atan2(delta.y, delta.Yto0().magnitude);
                }
            }
            base.RayCast(launcher, verbProps, origin, shotAngle, shotRotation, shotHeight, shotSpeed, spreadDegrees, aperatureSize, equipment, useSameHeight, effectiveRange);
        }
        public void BeforeNativeImpact(Thing hit)
        {
            if (arcTrace != null) { arcTrace.Contact = hit; arcTrace.ContactResolved = true; }
            else if (nativeTracePresented && hit != null)
                (equipment as ThingWithComps)?.TryGetComp<CompSustainedBeam>()?.ObserveLaserHit(launcher as Pawn, hit);
            capturedMap = Map;
            contactedPawn = hit is Pawn;
            contactCell = hit?.Position ?? Position;
            contactCenter = hit is Pawn ? CE_Utility.GetBoundsFor(hit).center : hit?.TrueCenter() ?? ExactPosition;
        }
        public void AfterNativeImpact(Thing hit)
        {
            if (observedNativeImpact) return;
            observedNativeImpact = true;
            ArcBeamExtension p = def.GetModExtension<ArcBeamExtension>();
            if (p == null || hit == null) return;
            // Chaining follows an actual pawn contact, including a lethal contact. Stun
            // qualification remains separately gated by the injury worker's positive result.
            if (!p.arc || !contactedPawn || capturedMap == null) return;
            if (chainsRemaining < 0) chainsRemaining = p.chainTargets;
            if (chainsRemaining <= 0) return;
            chainVictims.Add(hit);
            chainVictims.Add(launcher);
            Pawn next = capturedMap.mapPawns.AllPawnsSpawned
                .Where(v => !v.Dead && !chainVictims.Contains(v) && v.Position.DistanceTo(contactCell) <= p.chainRange && GenSight.LineOfSight(contactCell, v.Position, capturedMap, true))
                .OrderBy(v => v.Position.DistanceToSquared(contactCell)).ThenBy(v => v.thingIDNumber).FirstOrDefault();
            if (next == null) return;
            var chain = (EnergyBeamCE)ThingMaker.MakeThing(def);
            chain.sourceDischarge = sourceDischarge;
            chain.damageScale = damageScale * p.chainDamageFactor;
            chain.chainsRemaining = chainsRemaining - 1;
            foreach (Thing old in chainVictims) chain.chainVictims.Add(old);
            chain.intendedTarget = next;
            chain.canTargetSelf = false;
            GenSpawn.Spawn(chain, contactCell, capturedMap);
            Vector3 start = contactCenter;
            Vector3 end = CE_Utility.GetBoundsFor(next).center;
            Vector3 delta = end - start;
            float rotation = Mathf.Atan2(-delta.x, delta.z) * Mathf.Rad2Deg;
            float angle = Mathf.Atan2(delta.y, delta.Yto0().magnitude);
            chain.RayCast(launcher, new VerbProperties { range = p.chainRange + 1 }, new Vector2(start.x, start.z), angle, rotation, start.y, equipment: equipment, effectiveRange: 0f);
        }
    }

    // Native RayCast calls LaserBeamCE.Impact(Thing,Vector3), whose call to BulletCE.Impact
    // bypasses a derived Impact override. Observe only our concrete beam type at that one
    // native boundary; all native collision, shields, injury and graphics remain authoritative.
    [HarmonyPatch(typeof(BulletCE), nameof(BulletCE.Impact))]
    public static class EnergyBeamImpactPatch
    {
        public static bool Prefix(BulletCE __instance, Thing hitThing)
        {
            if (__instance is EnergyBeamCE beam)
            {
                if (beam.observedNativeImpact) return false;
                beam.BeforeNativeImpact(hitThing);
            }
            return true;
        }
        public static void Postfix(BulletCE __instance, Thing hitThing)
        { if (__instance is EnergyBeamCE beam) beam.AfterNativeImpact(hitThing); }
    }

    public sealed class ArcVictimRecord : IExposable
    {
        public ArcControlState state = new ArcControlState();
        public void ExposeData()
        {
            Scribe_Values.Look(ref state.Buildup, "buildup");
            Scribe_Values.Look(ref state.LastHitTick, "lastHitTick", -1);
            Scribe_Values.Look(ref state.LastUpdateTick, "lastUpdateTick", -1);
            Scribe_Values.Look(ref state.RefractoryUntil, "refractoryUntil");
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
        public long NextSerial()
        {
            FullControlGameComponent shared = FullControl.Component;
            if (shared == null) return ++serial;
            shared.ReserveAbove(serial);
            return serial = shared.NextSerial();
        }
        public void ClearLegacyBank(Pawn target)
        {
            if (target == null || !records.TryGetValue(target, out ArcVictimRecord record)) return;
            record.state.Buildup = 0;
            record.state.LastHitTick = -1;
            record.state.LastUpdateTick = Find.TickManager.TicksGame;
        }
        public void QualifyingHit(Pawn target, Pawn source, long discharge, ArcBeamExtension p)
        {
            if (target.Dead || target.Downed || target.stances?.stunner == null ||
                FullControl.Component?.ClaimLegacy(target, discharge) != true) return;
            if (!records.TryGetValue(target, out ArcVictimRecord record)) records[target] = record = new ArcVictimRecord();
            int previousRefractory = record.state.RefractoryUntil;
            if (record.state.QualifyingHit(discharge, Find.TickManager.TicksGame, p.buildup, p.buildupDecayPerSecond, p.buildupDelayTicks, p.refractoryTicks))
            {
                if (!FullControl.TryLegacyStun(target, source, discharge, p.stunTicks))
                    record.state.RefractoryUntil = previousRefractory; // Native refusal cannot create a fake recovery interval.
            }
        }
        public override void ExposeData()
        {
            Scribe_Values.Look(ref serial, "SEAFHD2_energySerial");
            ControlRecords.Look(ref records, "SEAFHD2_arcControl", ref workingKeys, ref workingValues);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                records ??= new Dictionary<Pawn, ArcVictimRecord>();
                FullControl.Component?.ReserveAbove(Math.Max(serial, records.Count == 0 ? 0 : records.Values.Max(record => record.state.LastDischarge)));
            }
        }
        public override void GameComponentTick()
        {
            if (Find.TickManager.TicksGame % 60000 == 0)
                foreach (Pawn pawn in records.Keys.Where(p => p == null || p.Destroyed || p.Dead).ToList()) records.Remove(pawn);
        }
    }
}
