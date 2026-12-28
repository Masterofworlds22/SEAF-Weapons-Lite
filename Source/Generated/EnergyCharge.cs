using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using SEAFHD2.Core;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.Sound;

namespace SEAFHD2.CE
{
    public sealed class CompProperties_FullEnergyCharge : CompProperties
    {
        public string model = "quasar";
        public ThingDef rapidProjectile, chargedProjectile;
        public int acquisitionTicks = 180, minimumTicks = 180, releaseTicks = 180, catastrophicTicks, cooldownTicks = 900;
        public bool chargeIncludesAcquisition = true;
        public SoundDef chargeStartSound, chargeLoopSound, warningSound, ventSound, cooldownSound, ruptureSound, readySound;
        public CompProperties_FullEnergyCharge() { compClass = typeof(CompFullEnergyCharge); }
        public override IEnumerable<string> ConfigErrors(ThingDef parentDef)
        {
            foreach (string error in base.ConfigErrors(parentDef)) yield return error;
            if (model != "quasar") yield return "Vanilla Lite only implements the selected Quasar charge model.";
            if (chargedProjectile == null) yield return "Quasar requires a resolved charged projectile.";
            if (minimumTicks < 0 || releaseTicks < minimumTicks || cooldownTicks < 0) yield return "Invalid Quasar timing.";
        }
    }
    public sealed class CompFullEnergyCharge : ThingComp
    {
        public readonly FullEnergyChargeState State = new FullEnergyChargeState();
        private Pawn owner;
        private Job ownerJob;
        private int ownerJobId, readyTick, ventTick = -1000;
        private Map ownerMap;
        private IntVec3 origin;
        private LocalTargetInfo target = LocalTargetInfo.Invalid;
        private Sustainer chargingAudio;
        private bool audioStarted;
        public CompProperties_FullEnergyCharge Props => (CompProperties_FullEnergyCharge)props;
        public int Now => GenTicks.TicksGame;
        public bool IsQuasar => Props.model == "quasar";
        public bool HasBoundContext => owner != null;
        public Pawn Wielder => (parent.ParentHolder as Pawn_EquipmentTracker)?.pawn;
        public Verb_FullEnergyChargeCE Verb => parent.TryGetComp<CompEquippable>()?.PrimaryVerb as Verb_FullEnergyChargeCE;
        public int ChargeAge => State.Age(Now);
        public float ChargeProgress => Mathf.Clamp01(ChargeAge / (float)Math.Max(1, Props.releaseTicks));
        public bool ContextValid => owner != null && owner.Spawned && !owner.Dead && !owner.Downed && !parent.Destroyed
            && owner.equipment?.Primary == parent && owner.Map == ownerMap && owner.Position == origin
            && owner.CurJob == ownerJob && ownerJob?.loadID == ownerJobId && owner.pather?.Moving != true
            && owner.stances?.stunner?.Stunned != true && target.IsValid && !target.ThingDestroyed
            && (!target.HasThing || target.Thing.Map == ownerMap) && Verb?.CurrentTarget == target;
        public bool PresentationActive => State.ActiveToken != 0 || State.Cooling(Now) || Now - ventTick < 15;
        public bool Ready => State.ActiveToken != 0 && ContextValid && Now >= readyTick
            && State.CanRelease(Now, Props.minimumTicks, Props.releaseTicks);
        public int NextWaitTicks => State.Cooling(Now) ? Math.Max(1, State.CooldownUntil - Now)
            : Math.Max(1, Math.Max(readyTick - Now, State.StartedTick + Props.releaseTicks - Now));
        public bool Begin(Pawn pawn, LocalTargetInfo requested)
        {
            if (pawn?.Spawned != true || pawn.CurJob == null || pawn.equipment?.Primary != parent || State.Cooling(Now)) return false;
            if (State.ActiveToken != 0) Cancel(false);
            Bind(pawn, requested);
            if (State.Begin(Now) == 0) return false;
            int duration = Math.Max(Props.acquisitionTicks, Math.Max(Props.minimumTicks, Props.releaseTicks));
            readyTick = Now > int.MaxValue - duration ? int.MaxValue : Now + duration;
            ownerMap.GetComponent<FullEnergyMapComponent>().Register(this);
            return true;
        }
        private void Bind(Pawn pawn, LocalTargetInfo requested)
        {
            owner = pawn; ownerJob = pawn.CurJob; ownerJobId = ownerJob.loadID;
            ownerMap = pawn.Map; origin = pawn.Position; target = requested;
            ownerMap.GetComponent<FullEnergyMapComponent>().Register(this);
        }
        public bool BindCooldownWait(Pawn pawn, LocalTargetInfo requested)
        {
            if (!State.Cooling(Now) || pawn?.Spawned != true || pawn.CurJob == null || pawn.equipment?.Primary != parent) return false;
            Bind(pawn, requested); return true;
        }
        public void Cancel(bool vent)
        {
            bool charging = State.ActiveToken != 0;
            var before = QuasarOwnerEvent.Read(this, State.ActiveToken, false);
            State.Cancel(); StopAudio();
            before.Cancelled();
            if (charging && vent && owner?.Spawned == true)
            { ventTick = Now; owner.Map.GetComponent<FullEnergyMapComponent>().Register(this); }
            owner = null; ownerJob = null; ownerMap = null; target = LocalTargetInfo.Invalid;
        }
        public void VentCharge()
        {
            Pawn pawn = owner;
            bool audible = State.ActiveToken != 0 && State.EmissionToken == 0 && ContextValid && audioStarted;
            Cancel(true);
            if (audible && pawn?.Spawned == true) Props.ventSound?.PlayOneShot(SoundInfo.InMap(pawn));
            foreach (Verb verb in parent.TryGetComp<CompEquippable>()?.AllVerbs ?? Enumerable.Empty<Verb>()) verb.Reset();
            if (pawn?.stances?.curStance is Stance_Busy busy && busy.verb?.EquipmentSource == parent) pawn.stances.CancelBusyStanceSoft();
        }
        public void EndEmission(long token, bool emitted)
        {
            Pawn pawn = owner;
            var before = emitted ? QuasarOwnerEvent.Read(this, token, true) : default;
            if (!State.CompleteEmission(token, emitted, Now, Props.cooldownTicks)) return;
            before.AcceptedEmission();
            StopAudio();
            if (pawn?.Spawned == true)
            { Props.cooldownSound?.PlayOneShot(SoundInfo.InMap(pawn)); pawn.Map.GetComponent<FullEnergyMapComponent>().Register(this); }
            owner = null; ownerJob = null; ownerMap = null; target = LocalTargetInfo.Invalid;
        }
        private void StopAudio() { FullQuasarChargeRiseAudio.Forget(chargingAudio); chargingAudio?.End(); chargingAudio = null; audioStarted = false; }
        public void FinishChargeRise(Sustainer completed, long token)
        {
            if (ReferenceEquals(chargingAudio, completed) && State.ActiveToken == token) chargingAudio = null;
            completed?.End();
        }
        public void UpdateSession()
        {
            if (HasBoundContext && !ContextValid) { AbortSession(); return; }
            if (State.ActiveToken == 0) { StopAudio(); return; }
            bool ownStance = owner?.stances?.curStance is Stance_Busy busy && busy.verb == Verb;
            if (!ownStance && Verb?.Bursting != true) { AbortSession(); return; }
            if (!audioStarted)
            {
                audioStarted = true;
                Props.chargeStartSound?.PlayOneShot(SoundInfo.InMap(owner));
                chargingAudio = FullQuasarChargeRiseAudio.Spawn(this, Props.chargeLoopSound, SoundInfo.InMap(owner, MaintenanceType.PerTick));
            }
            chargingAudio?.Maintain();
        }
        private void AbortSession()
        {
            Pawn pawn = owner; Verb verb = Verb;
            Cancel(true); verb?.Reset();
            if (pawn?.stances?.curStance is Stance_Busy busy && busy.verb == verb) pawn.stances.CancelBusyStanceSoft();
        }
        public void DrawCharge()
        {
            if (CompQuasarHardwarePresentation.SuppressGeneric(this)) return;
            Pawn pawn = Wielder;
            if (pawn?.Spawned != true || pawn.Map != Find.CurrentMap || !PresentationActive) return;
            Vector3 heading = target.IsValid ? (target.CenterVector3 - pawn.DrawPos).Yto0().normalized : pawn.Rotation.FacingCell.ToVector3();
            if (heading.sqrMagnitude < .01f) heading = Vector3.forward;
            Vector3 muzzle = pawn.DrawPos + heading * .72f;
            muzzle.y = AltitudeLayer.MoteOverhead.AltitudeFor();
            // Existing frozen procedural Quasar presentation, with no new assets/effect design.
            FullEnergyDrawing.Charge(muzzle, heading, ChargeProgress, State.ActiveToken != 0,
                State.Cooling(Now), false, false, Now, Now - ventTick, true);
        }
        public override IEnumerable<Gizmo> CompGetGizmosExtra()
        {
            if (Wielder?.IsColonistPlayerControlled != true) yield break;
            if (State.ActiveToken != 0)
                yield return new Command_Action { defaultLabel = "Vent charge", defaultDesc = "Cancel this unfinished charge without firing or starting a cooldown.",
                    icon = TexCommand.Attack, action = VentCharge };
            yield return new Gizmo_FullEnergyStatus(this);
        }
        public override string CompInspectStringExtra() => State.Cooling(Now) ? "Cooling: " + ((State.CooldownUntil - Now) / 60f).ToString("0.0") + " s"
            : State.ActiveToken != 0 ? "Charge: " + ChargeAge + " ticks" : "Ready";
        public override void Notify_Unequipped(Pawn pawn) { Cancel(true); base.Notify_Unequipped(pawn); }
        public override void PostDestroy(DestroyMode mode, Map previousMap) { Cancel(false); base.PostDestroy(mode, previousMap); }
        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref State.Generation, "fullEnergyGeneration"); Scribe_Values.Look(ref State.ActiveToken, "fullEnergyToken");
            Scribe_Values.Look(ref State.EmissionToken, "fullEnergyEmission"); Scribe_Values.Look(ref State.StartedTick, "fullEnergyStarted", -1);
            Scribe_Values.Look(ref State.CooldownUntil, "fullEnergyCooldownUntil");
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                State.AfterLoad(); StopAudio(); owner = null; ownerJob = null; ownerMap = null; target = LocalTargetInfo.Invalid;
                LongEventHandler.ExecuteWhenFinished(() => parent.MapHeld?.GetComponent<FullEnergyMapComponent>().Register(this));
            }
        }
    }
    public sealed class Gizmo_FullEnergyStatus : Gizmo
    {
        private readonly CompFullEnergyCharge comp;
        public Gizmo_FullEnergyStatus(CompFullEnergyCharge comp) { this.comp = comp; Order = -98; }
        public override float GetWidth(float maxWidth) => 170;
        public override GizmoResult GizmoOnGUI(Vector2 topLeft, float maxWidth, GizmoRenderParms parms)
        {
            Rect box = new Rect(topLeft.x, topLeft.y, 170, 75); Widgets.DrawWindowBackground(box);
            GameFont old = Text.Font; Text.Font = GameFont.Tiny;
            try
            {
                Rect inner = box.ContractedBy(6); Widgets.Label(new Rect(inner.x, inner.y, inner.width, 18), comp.parent.LabelCap);
                float progress = comp.State.Cooling(comp.Now) ? 1f - (comp.State.CooldownUntil - comp.Now) / (float)Math.Max(1, comp.Props.cooldownTicks) : comp.ChargeProgress;
                Widgets.FillableBar(new Rect(inner.x, inner.y + 20, inner.width, 16), Mathf.Clamp01(progress));
                Widgets.Label(new Rect(inner.x, inner.y + 40, inner.width, 21), comp.CompInspectStringExtra());
            }
            finally { Text.Font = old; }
            return new GizmoResult(GizmoState.Clear);
        }
    }
    public class Verb_FullEnergyChargeCE : Verb_Shoot
    {
        public CompFullEnergyCharge Charge => EquipmentSource?.TryGetComp<CompFullEnergyCharge>();
        protected override int ShotsPerBurst => 1;
        public override ThingDef Projectile => Charge?.Props.chargedProjectile ?? base.Projectile;
        public override float WarmupTime
        {
            get
            {
                float factor = CasterPawn?.GetStatValue(StatDefOf.AimingDelayFactor) ?? 1;
                return factor > 0 && !float.IsNaN(factor) && !float.IsInfinity(factor)
                    ? (Charge?.NextWaitTicks ?? 180) / (60f * factor) : base.WarmupTime;
            }
        }
        public override bool TryStartCastOn(LocalTargetInfo target, LocalTargetInfo destination, bool surpriseAttack = false,
            bool canHitNonTargetPawns = true, bool preventFriendlyFire = false, bool nonInterruptingSelfCast = false)
        {
            CompFullEnergyCharge c = Charge;
            if (c == null || CasterPawn?.equipment?.Primary != EquipmentSource) return false;
            if (Bursting || WarmingUp)
            {
                if (c.State.ActiveToken != 0 && (!c.ContextValid || target != CurrentTarget)) Reset();
                else return base.TryStartCastOn(target, destination, surpriseAttack, canHitNonTargetPawns, preventFriendlyFire, nonInterruptingSelfCast);
            }
            if (c.State.Cooling(c.Now) ? !c.BindCooldownWait(CasterPawn, target) : !c.Begin(CasterPawn, target)) return false;
            bool accepted;
            try { accepted = base.TryStartCastOn(target, destination, surpriseAttack, canHitNonTargetPawns, preventFriendlyFire, nonInterruptingSelfCast); }
            catch { c.Cancel(false); throw; }
            if (!accepted) c.Cancel(false);
            return accepted;
        }
        public override void WarmupComplete()
        {
            CompFullEnergyCharge c = Charge;
            if (c == null || CasterPawn?.equipment?.Primary != EquipmentSource || !currentTarget.IsValid || currentTarget.ThingDestroyed) { Reset(); return; }
            if (c.HasBoundContext && !c.ContextValid) { Reset(); return; }
            if (c.State.Cooling(c.Now)) { WaitCharge(c.NextWaitTicks); return; }
            if (c.State.ActiveToken == 0 && !c.Begin(CasterPawn, currentTarget)) { Reset(); return; }
            if (!c.ContextValid) { Reset(); return; }
            if (!c.Ready) { WaitCharge(c.NextWaitTicks); return; }
            base.WarmupComplete();
        }
        private void WaitCharge(int ticks) => CasterPawn.stances.SetStance(new Stance_Warmup(Math.Max(1, ticks), currentTarget, this));
        protected override bool TryCastShot()
        {
            CompFullEnergyCharge c = Charge;
            if (c?.Ready != true) return false;
            long token = c.State.ReserveEmission(c.Now, c.Props.minimumTicks, c.Props.releaseTicks, 0);
            if (token == 0) return false;
            EnergyEmissionObservation.Scope previous = EnergyEmissionObservation.Begin(EquipmentSource);
            try { return base.TryCastShot(); }
            finally { c.EndEmission(token, EnergyEmissionObservation.End(previous)); }
        }
        public override void Reset() { Charge?.Cancel(false); base.Reset(); }
        public override void ExposeData() { base.ExposeData(); if (Scribe.mode == LoadSaveMode.PostLoadInit) Reset(); }
    }
    public sealed class FullEnergyFlightExtension : DefModExtension
    {
        public int lifetimeTicks = 90;
        public float maxTravelCells = 65, bodyDiameter = .45f;
        public SoundDef impactSound;
        public bool hotShot;
    }
    public partial class Projectile_FullEnergyCE : Bullet
    {
        [ThreadStatic] internal static bool OwnImpactAudio;
        private int age;
        private float traveled;
        private bool impactCommitted;
        private Vector3 previousPosition;
        public override void Launch(Thing launcher, Vector3 origin, LocalTargetInfo usedTarget, LocalTargetInfo intendedTarget,
            ProjectileHitFlags hitFlags, bool preventFriendlyFire = false, Thing equipment = null, ThingDef targetCoverDef = null)
        {
            base.Launch(launcher, origin, usedTarget, intendedTarget, hitFlags, preventFriendlyFire, equipment, targetCoverDef);
            EnergyEmissionObservation.Launched(equipment);
            previousPosition = ExactPosition;
        }
        protected override void TickInterval(int delta)
        {
            FullEnergyFlightExtension p = def.GetModExtension<FullEnergyFlightExtension>();
            // Native TickInterval checks collision; one tick steps keep the saved distance fence
            // valid even when the engine batches an update. Expiry emits no radial payload.
            for (int i = 0; i < delta && Spawned && !Destroyed; ++i)
            {
                float step = def.projectile.SpeedTilesPerTick;
                if (++age > (p?.lifetimeTicks ?? 90) || traveled + step > (p?.maxTravelCells ?? 65) + .0001f)
                { Destroy(DestroyMode.Vanish); return; }
                previousPosition = ExactPosition;
                base.TickInterval(1); SampleQuasar();
                if (!Destroyed) traveled += (ExactPosition - previousPosition).Yto0().magnitude;
            }
        }
        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            if (impactCommitted) return;
            impactCommitted = true;
            Map map = Map; Vector3 center = ExactPosition;
            bool previous = OwnImpactAudio; OwnImpactAudio = true;
            try { base.Impact(hitThing, blockedByShield); }
            finally { OwnImpactAudio = previous; }
            if (map == null) return;
            PlasmaRadialExtension p = def.GetModExtension<PlasmaRadialExtension>();
            if (!blockedByShield && p != null) FullEnergyRadial.Apply(map, center, launcher, def, p, hitThing);
            DrawEnergyImpact(map, center, blockedByShield ? .3f : Math.Max(.22f, p?.outerRadius ?? 0), blockedByShield);
            def.GetModExtension<FullEnergyFlightExtension>()?.impactSound?.PlayOneShot(new TargetInfo(center.ToIntVec3(), map));
        }
        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            if (landed || impactCommitted || DrawQuasar()) return;
            float diameter = def.GetModExtension<FullEnergyFlightExtension>()?.bodyDiameter ?? .45f;
            FullEnergyDrawing.Bolt(DrawPos, (destination - origin).Yto0(), diameter);
        }
        public override void ExposeData()
        {
            base.ExposeData(); Scribe_Values.Look(ref age, "fullEnergyAge"); Scribe_Values.Look(ref traveled, "fullEnergyTraveled");
            Scribe_Values.Look(ref impactCommitted, "fullEnergyImpactCommitted"); Scribe_Values.Look(ref previousPosition, "vanillaEnergyPrevious");
        }
    }
    [HarmonyPatch(typeof(SoundStarter), nameof(SoundStarter.PlayOneShot), new[] { typeof(SoundDef), typeof(SoundInfo) })]
    internal static class FullEnergyImpactAudioFence
    {
        private static bool Prefix(SoundDef __0) => !Projectile_FullEnergyCE.OwnImpactAudio || __0 != SoundDefOf.BulletImpact_Ground;
    }
    public static class FullEnergyRadial
    {
        public static void Apply(Map map, Vector3 center, Thing source, ThingDef weapon, PlasmaRadialExtension p, Thing directVictim)
        {
            IntVec3 origin = center.ToIntVec3();
            if (map == null || p.damageDef == null || p.outerRadius <= 0 || p.damage <= 0 || !origin.InBounds(map)) return;
            var hit = new HashSet<Thing>();
            foreach (IntVec3 c in GenRadial.RadialCellsAround(origin, p.outerRadius + 1.5f, true))
            {
                if (!c.InBounds(map)) continue;
                foreach (Thing victim in c.GetThingList(map).ToList())
                {
                    if (victim == null || victim.Destroyed || victim is Projectile || !hit.Add(victim)
                        || !(victim is Pawn) && !victim.def.useHitPoints) continue;
                    float distance = victim == directVictim ? 0 : victim.OccupiedRect().Cells.Min(v => (v.ToVector3Shifted() - center).Yto0().magnitude);
                    float damage = EnergyMath.RadialDamage(distance, p.innerRadius, p.outerRadius, p.damage, p.edgeFraction);
                    if (damage <= 0 || victim != directVictim && !GenSight.LineOfSight(origin, victim.Position, map, true)) continue;
                    float ap = EnergyMath.RadialPenetration(distance, p.innerRadius, p.outerRadius, p.innerAP, p.outerAP);
                    victim.TakeDamage(new DamageInfo(p.damageDef, damage, ap, -1, source, null, weapon, intendedTarget: victim));
                }
            }
        }
    }
}
