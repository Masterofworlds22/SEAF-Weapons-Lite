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
    // CPU_FULL_ENERGY_WARMUP_MATH_BEGIN
    internal static class FullEnergyWarmupMath
    {
        internal static bool ValidFactor(float factor)
            => !float.IsNaN(factor) && !float.IsInfinity(factor) && factor > 0;

        // Match the installed native SecondsToTicks -> Mathf.RoundToInt path.
        private static bool TryNativeTicks(float seconds,out int ticks)
        {
            ticks=0;
            float raw=60f*seconds;
            if(float.IsNaN(raw)||float.IsInfinity(raw)||raw<0)return false;
            double rounded=Math.Round((double)raw);
            if(rounded>int.MaxValue)return false;
            ticks=(int)rounded;return true;
        }
        internal static bool TryNormalizeWait(int ticks,float factor,out float seconds)
        {
            seconds=0;
            if(ticks<1||!ValidFactor(factor))return false;
            float normalized=(ticks/60f)/factor;
            if(float.IsNaN(normalized)||float.IsInfinity(normalized)||normalized<=0)return false;
            if(!TryNativeTicks(normalized*factor,out int restored)||restored!=ticks)return false;
            seconds=normalized;return true;
        }
        internal static bool TrySchedule(int now,int baseAcquisition,int aimTicks,int releaseTicks,
            bool includesAcquisition,bool rapid,float factor,out int acquisitionReady)
        {
            acquisitionReady=0;
            if(now<0||baseAcquisition<0||aimTicks<0||releaseTicks<0||!ValidFactor(factor))return false;
            int acquisition=baseAcquisition;
            if(!includesAcquisition&&!TryNativeTicks((baseAcquisition/60f)*factor,out acquisition))return false;
            acquisition=Math.Max(acquisition,aimTicks);
            long delay=(long)acquisition+(includesAcquisition||rapid?0:releaseTicks);
            if(delay>int.MaxValue||now+delay>int.MaxValue)return false;
            // Included charge ages from now; additive charge starts after acquisition.
            long firstWait=Math.Max(delay,rapid?0:releaseTicks);
            if(firstWait>int.MaxValue||now+firstWait>int.MaxValue
                ||!TryNormalizeWait((int)Math.Max(1,firstWait),factor,out _))return false;
            acquisitionReady=now+(int)delay;return true;
        }
    }
    // CPU_FULL_ENERGY_WARMUP_MATH_END

    public sealed class FullEnergyPacket
    {
        public float damage, ap, radialDamage, innerRadius, outerRadius, innerAP, outerAP;
        public FullEnergyPacket Copy() => (FullEnergyPacket)MemberwiseClone();
        public static FullEnergyPacket Lerp(FullEnergyPacket a, FullEnergyPacket b, float f)
        {
            f = Mathf.Clamp01(f);
            return new FullEnergyPacket { damage = Mathf.Lerp(a.damage, b.damage, f), ap = Mathf.Lerp(a.ap, b.ap, f),
                radialDamage = Mathf.Lerp(a.radialDamage, b.radialDamage, f), innerRadius = Mathf.Lerp(a.innerRadius, b.innerRadius, f),
                outerRadius = Mathf.Lerp(a.outerRadius, b.outerRadius, f), innerAP = Mathf.Lerp(a.innerAP, b.innerAP, f), outerAP = Mathf.Lerp(a.outerAP, b.outerAP, f) };
        }
    }

    public sealed class CompProperties_FullEnergyCharge : CompProperties
    {
        public string model = "quasar";
        public ThingDef rapidProjectile, chargedProjectile;
        public FullEnergyPacket earlyPacket, fullPacket;
        public int acquisitionTicks = 180, minimumTicks = 180, releaseTicks = 180, catastrophicTicks, cooldownTicks = 900;
        public bool chargeIncludesAcquisition = true;
        public SoundDef chargeStartSound, chargeLoopSound, warningSound, ventSound, cooldownSound, ruptureSound;
        public SoundDef readySound;
        public CompProperties_FullEnergyCharge() { compClass = typeof(CompFullEnergyCharge); }
        public override IEnumerable<string> ConfigErrors(ThingDef parentDef)
        {
            foreach (string error in base.ConfigErrors(parentDef)) yield return error;
            if (model != "quasar" && model != "loyalist" && model != "epoch") yield return "Unknown FullEnergyCharge model.";
            if (rapidProjectile == null || chargedProjectile == null) yield return "Both FullEnergy projectiles must resolve (Quasar may use the same definition twice).";
            if (minimumTicks < 0 || releaseTicks < minimumTicks || catastrophicTicks > 0 && catastrophicTicks <= releaseTicks)
                yield return "Invalid FullEnergy charge thresholds.";
            if (model == "epoch" && (earlyPacket == null || fullPacket == null)) yield return "Epoch requires both accepted interpolation endpoints.";
            if (model == "quasar" && parentDef.comps.OfType<CompProperties_AmmoUser>().Any()) yield return "Quasar cannot have a parallel ammo/sink requirement.";
        }
    }

    public sealed class CompFullEnergyCharge : CompRangedGizmoGiver
    {
        public readonly FullEnergyChargeState State = new FullEnergyChargeState();
        public int mode; // Loyalist only:0 Rapid,1 Charged. Epoch never has a Safe mode.
        private int castMode;
        private Pawn owner;
        private Job ownerJob;
        private LocalTargetInfo target = LocalTargetInfo.Invalid;
        private int acquisitionReady;
        private Sustainer chargingAudio;
        private bool chargeAudioStarted;
        private readonly FullLifecycleCueState lifecycleCues = new FullLifecycleCueState();
        private bool holdRequested;
        private int lastWarning = -1;
        private int cooldownStart;
        private int ventTick = -1000;
        public CompProperties_FullEnergyCharge Props => (CompProperties_FullEnergyCharge)props;
        public int Now => GenTicks.TicksGame;
        public bool IsEpoch => Props.model == "epoch";
        public bool IsQuasar => Props.model == "quasar";
        public bool IsRapid => Props.model == "loyalist" && castMode == 0;
        public Pawn Wielder => (parent.ParentHolder as Pawn_EquipmentTracker)?.pawn;
        public Verb_FullEnergyChargeCE Verb => parent.TryGetComp<CompEquippable>()?.PrimaryVerb as Verb_FullEnergyChargeCE;
        public int ChargeAge => State.Age(Now);
        public float ChargeProgress => IsRapid ? 0 : Mathf.Clamp01(ChargeAge / (float)Math.Max(1, Props.releaseTicks));
        public int Minimum => IsRapid ? 0 : Props.minimumTicks;
        public int Automatic => IsRapid ? 0 : Props.releaseTicks;
        public bool HasResource => IsQuasar || (parent.TryGetComp<CompAmmoUser>() is CompAmmoUser ammo && (!ammo.UseAmmo || ammo.CurMagCount > 0));
        public bool ContextValid => owner != null && owner.Spawned && !owner.Dead && !owner.Downed && !parent.Destroyed
            && owner.equipment?.Primary == parent && owner.CurJob == ownerJob && owner.pather?.Moving != true
            && owner.stances?.stunner?.Stunned != true
            && target.IsValid && !target.ThingDestroyed && (!target.HasThing || target.Thing.Map == owner.Map)
            && Verb?.CurrentTarget == target;
        public bool PresentationActive => State.ActiveToken != 0 || State.Cooling(Now) || Now - ventTick < 15;
        public ThingDef SelectedProjectile => IsRapid ? Props.rapidProjectile : Props.chargedProjectile;
        public FullEnergyPacket SnapshotPacket() => IsEpoch
            ? FullEnergyPacket.Lerp(Props.earlyPacket, Props.fullPacket, FullEnergyChargeState.EpochFraction(ChargeAge)) : null;

        public bool Begin(Pawn pawn, LocalTargetInfo requested, int aimTicks)
        {
            if (pawn == null || !pawn.Spawned || pawn.equipment?.Primary != parent || !HasResource || State.CatastropheCommitted) return false;
            float factor=pawn.GetStatValue(StatDefOf.AimingDelayFactor);
            bool rapid=Props.model=="loyalist"&&mode==0;
            if(!FullEnergyWarmupMath.TrySchedule(Now,Props.acquisitionTicks,aimTicks,Props.releaseTicks,
                Props.chargeIncludesAcquisition,rapid,factor,out int ready))
            { Cancel(false); return false; }
            if (State.ActiveToken != 0) Cancel(false);
            if (State.Cooling(Now)) return false;
            owner = pawn; ownerJob = pawn.CurJob; target = requested; castMode = mode;
            if (State.Begin(Now) == 0) return false;
            State.Holding = IsEpoch && holdRequested;
            // Aiming runs once during the included charge/acquisition. Loyalist adds its fixed
            // charge after acquisition, preserving its explicit nonincluded charge contract.
            acquisitionReady = ready;
            if (!IsRapid && !Props.chargeIncludesAcquisition)
                State.StartedTick = acquisitionReady - Props.releaseTicks;
            owner.Map.GetComponent<FullEnergyMapComponent>().Register(this);
            chargeAudioStarted = false; lastWarning = -1;
            return true;
        }
        public bool Ready => State.ActiveToken != 0 && ContextValid && Now >= acquisitionReady
            && State.CanRelease(Now, Minimum, Automatic);
        public int NextWaitTicks
        {
            get
            {
                if (State.Cooling(Now)) return Math.Max(1, State.CooldownUntil - Now);
                if (IsEpoch && (State.Holding || State.ReleaseRequested)) return 1;
                return Math.Max(1, Math.Max(acquisitionReady - Now, State.StartedTick + Automatic - Now));
            }
        }
        public void Cancel(bool vent)
        {
            bool wasCharging = State.ActiveToken != 0;
            var before = QuasarOwnerEvent.Read(this, State.ActiveToken, false);
            State.Cancel(); StopAudio();
            before.Cancelled();
            if (vent && wasCharging && owner?.Spawned == true)
            { ventTick = Now; if (!IsQuasar) Props.ventSound?.PlayOneShot(SoundInfo.InMap(owner)); owner.Map.GetComponent<FullEnergyMapComponent>().Register(this); }
            owner = null; ownerJob = null; target = LocalTargetInfo.Invalid;
        }
        public void EndEmission(long token, bool emitted)
        {
            var before = emitted ? QuasarOwnerEvent.Read(this, token, true) : default;
            if (!State.CompleteEmission(token, emitted, Now, Props.cooldownTicks)) return;
            before.AcceptedEmission();
            StopAudio();
            cooldownStart = Now;
            if (IsQuasar && owner?.Spawned == true)
            {
                Props.cooldownSound?.PlayOneShot(SoundInfo.InMap(owner));
                owner.Map.GetComponent<FullEnergyMapComponent>().Register(this);
            }
            owner = null; ownerJob = null; target = LocalTargetInfo.Invalid;
        }
        public void UpdateSession()
        {
            if (State.ActiveToken == 0) { StopAudio(); return; }
            bool ownStance = owner?.stances?.curStance is Stance_Busy busy && busy.verb == Verb;
            if (!ContextValid || !HasResource || !ownStance && Verb?.Bursting != true) { Cancel(true); return; }
            if (IsEpoch && State.Dangerous(Now, Props.catastrophicTicks)) { Catastrophe(); return; }
            if (Now < State.StartedTick || IsRapid) return;
            if (!chargeAudioStarted)
            {
                chargeAudioStarted = true;
                Props.chargeStartSound?.PlayOneShot(SoundInfo.InMap(owner));
                chargingAudio = FullQuasarChargeRiseAudio.Spawn(this, Props.chargeLoopSound, SoundInfo.InMap(owner, MaintenanceType.PerTick));
            }
            chargingAudio?.Maintain();
            PresentReady();
            if (IsEpoch && ChargeAge >= Props.releaseTicks && (lastWarning < 0 || Now - lastWarning >= (ChargeAge >= 180 ? 12 : 24)))
            { lastWarning = Now; Props.warningSound?.PlayOneShot(SoundInfo.InMap(owner)); }
            if (IsEpoch && (State.ReleaseRequested || (!State.Holding && ChargeAge >= Props.releaseTicks))) Verb?.AdvanceReadyCharge();
        }
        private void StopAudio() { FullQuasarChargeRiseAudio.Forget(chargingAudio); chargingAudio?.End(); chargingAudio = null; chargeAudioStarted = false; }
        public void VentCharge()
        {
            if (!IsQuasar) { Cancel(true); return; }
            Pawn pawn = owner; Map map = pawn?.Map; Game game = Current.Game;
            bool ownStance = pawn?.stances?.curStance is Stance_Busy busy && busy.verb == Verb;
            bool audibleAbort = game != null && map != null && game.Maps.Contains(map) && State.ActiveToken != 0 && State.EmissionToken == 0
                && chargeAudioStarted && ContextValid && HasResource && (ownStance || Verb?.Bursting == true);
            Cancel(true); // State cancellation precedes the one authored manual-abort cue.
            if (audibleAbort && ReferenceEquals(game, Current.Game) && game.Maps.Contains(map) && pawn?.Spawned == true
                && !pawn.Dead && !pawn.Downed && !parent.Destroyed && pawn.equipment?.Primary == parent
                && ReferenceEquals(map, pawn.Map)) Props.ventSound?.PlayOneShot(SoundInfo.InMap(pawn));
        }
        public void FinishChargeRise(Sustainer completed, long token)
        {
            if (ReferenceEquals(chargingAudio, completed) && State.ActiveToken == token) chargingAudio = null;
            completed?.End(); // Native sample lifetime ends audio only; keep chargeAudioStarted latched.
        }
        public void PresentReady()
        {
            if (IsRapid || !ContextValid || !HasResource) return;
            if (lifecycleCues.ClaimReady(State.ActiveToken, State.ActiveToken != 0, ChargeAge, Props.releaseTicks))
                Props.readySound?.PlayOneShot(SoundInfo.InMap(owner));
        }
        private void Catastrophe()
        {
            Pawn pawn = owner;
            Map map = pawn?.Map;
            if (map == null || !State.ClaimCatastrophe(Now, Props.catastrophicTicks, HasResource)) return;
            StopAudio();
            CompAmmoUser ammo = parent.TryGetComp<CompAmmoUser>();
            if (ammo?.UseAmmo == true) ammo.Notify_ShotFired();
            // Latch and cost precede injury callbacks; one local radial packet, no emitted shot.
            FullEnergyRadial.Apply(map, pawn.DrawPos, pawn, Props.chargedProjectile,
                new FullEnergyPacket { radialDamage = 60, innerRadius = .5f, outerRadius = 2, innerAP = 36, outerAP = 18 });
            map.GetComponent<FullEnergyMapComponent>().Impact(pawn.DrawPos, 2, true);
            Props.ruptureSound?.PlayOneShot(SoundInfo.InMap(pawn));
            if (!parent.Destroyed) parent.Destroy(DestroyMode.Vanish);
            pawn.TryGetComp<CompInventory>()?.UpdateInventory();
            pawn.TryGetComp<CompInventory>()?.SwitchToNextViableWeapon();
        }
        private void InterruptOrder()
        {
            Pawn pawn = Wielder;
            foreach (Verb verb in parent.TryGetComp<CompEquippable>()?.AllVerbs ?? Enumerable.Empty<Verb>()) verb.Reset();
            if (pawn?.stances?.curStance is Stance_Busy stance && stance.verb?.EquipmentSource == parent) pawn.stances.CancelBusyStanceSoft();
        }
        public override IEnumerable<Gizmo> CompGetGizmosExtra()
        {
            Pawn pawn = Wielder;
            if (pawn?.IsColonistPlayerControlled != true) yield break;
            if (Props.model == "loyalist")
                yield return new Command_Toggle
                {
                    defaultLabel = mode == 0 ? "Rapid fire" : "Charged fire", defaultDesc = "Charged fire adds one second after acquisition. Each accepted shot spends one installed charge. Switching cancels uncommitted progress.",
                    icon = parent.def.uiIcon, isActive = () => mode == 1,
                    toggleAction = () => { Cancel(true); mode = 1 - mode; InterruptOrder(); }
                };
            if (IsEpoch)
            {
                yield return new Command_Toggle
                {
                    defaultLabel = holdRequested ? "Hold — unsafe" : "Auto release", defaultDesc = "Hold the current or next Epoch charge beyond the normal 150-tick release. Holding never disables rupture at 195 ticks. There is no Safe mode.",
                    icon = parent.def.uiIcon, isActive = () => holdRequested,
                    toggleAction = () => { holdRequested = !holdRequested; if (State.ActiveToken != 0) State.Holding = holdRequested; }
                };
                yield return new Command_Action
                {
                    defaultLabel = "Release charge", defaultDesc = "Release at current charge from 90 ticks; releasing earlier vents without firing. Damage is capped at 150 ticks.",
                    icon = TexCommand.Attack, action = () =>
                    {
                        if (State.ActiveToken == 0) return;
                        if (ChargeAge < Props.minimumTicks) { Cancel(true); InterruptOrder(); }
                        else { State.ReleaseRequested = true; State.Holding = holdRequested = false; Verb?.AdvanceReadyCharge(); }
                    }
                };
            }
            if (State.ActiveToken != 0)
                yield return new Command_Action { defaultLabel = "Vent charge", defaultDesc = "Discard unfinished charging without spending ammunition or resetting a paid cooldown.",
                    icon = ContentFinder<Texture2D>.Get("UI/Commands/Halt", false) ?? TexCommand.Attack,
                    action = () => { VentCharge(); InterruptOrder(); } };
            yield return new Gizmo_FullEnergyStatus(this);
        }
        public override string CompInspectStringExtra() => State.CatastropheCommitted ? "Ruptured"
            : State.Cooling(Now) ? "Cooling: " + (State.CooldownUntil - Now) / 60f + " s"
            : State.ActiveToken != 0 ? "Charge: " + ChargeAge + " ticks" + (IsEpoch && ChargeAge >= 150 ? " — UNSAFE" : "")
            : Props.model == "loyalist" ? mode == 0 ? "Rapid fire" : "Charged fire" : "Ready";
        public override void Notify_Unequipped(Pawn pawn) { Cancel(true); base.Notify_Unequipped(pawn); }
        public override void PostDestroy(DestroyMode mode, Map previousMap) { Cancel(false); base.PostDestroy(mode, previousMap); }
        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref mode, "fullEnergyMode");
            Scribe_Values.Look(ref State.Generation, "fullEnergyGeneration");
            Scribe_Values.Look(ref State.ActiveToken, "fullEnergyToken");
            Scribe_Values.Look(ref State.EmissionToken, "fullEnergyEmission");
            Scribe_Values.Look(ref State.StartedTick, "fullEnergyStarted", -1);
            Scribe_Values.Look(ref State.CooldownUntil, "fullEnergyCooldownUntil");
            Scribe_Values.Look(ref State.CatastropheCommitted, "fullEnergyCatastrophe");
            Scribe_Values.Look(ref cooldownStart, "fullEnergyCooldownStart");
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                mode = Mathf.Clamp(mode, 0, 1); holdRequested = false; State.AfterLoad(); StopAudio();
                if (State.CatastropheCommitted) LongEventHandler.ExecuteWhenFinished(() => { if (!parent.Destroyed) parent.Destroy(DestroyMode.Vanish); });
                else LongEventHandler.ExecuteWhenFinished(() => parent.MapHeld?.GetComponent<FullEnergyMapComponent>().Register(this));
            }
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
            FullEnergyDrawing.Charge(muzzle, heading, ChargeProgress, State.ActiveToken != 0 && !IsRapid,
                State.Cooling(Now), IsEpoch && ChargeAge >= 150, IsEpoch && ChargeAge >= 180,
                Now, Now - ventTick, IsQuasar);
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
            GameFont previous = Text.Font; Text.Font = GameFont.Tiny;
            Rect inner = box.ContractedBy(6);
            Widgets.Label(new Rect(inner.x, inner.y, inner.width, 18), comp.parent.LabelCap);
            float progress = comp.State.Cooling(comp.Now) ? 1f - (comp.State.CooldownUntil - comp.Now) / (float)Math.Max(1, comp.Props.cooldownTicks) : comp.ChargeProgress;
            Widgets.FillableBar(new Rect(inner.x, inner.y + 20, inner.width, 16), Mathf.Clamp01(progress));
            Widgets.Label(new Rect(inner.x, inner.y + 40, inner.width, 21), comp.CompInspectStringExtra()); Text.Font = previous;
            return new GizmoResult(GizmoState.Clear);
        }
    }

    public class Verb_FullEnergyChargeCE : Verb_FiniteCellEnergyCE
    {
        private static readonly System.Reflection.FieldInfo aimingField = AccessTools.Field(typeof(Verb_ShootCE), "_isAiming");
        public CompFullEnergyCharge Charge => EquipmentSource?.TryGetComp<CompFullEnergyCharge>();
        public override int ShotsPerBurst => 1;
        private bool TryAimingFactor(out float factor)
        {
            factor=0;
            Pawn pawn=CasterPawn;
            if(pawn?.Spawned!=true||pawn.equipment?.Primary!=EquipmentSource)return false;
            factor=pawn.GetStatValue(StatDefOf.AimingDelayFactor);
            return FullEnergyWarmupMath.ValidFactor(factor);
        }
        public override float WarmupTime
        {
            get
            {
                CompFullEnergyCharge charge=Charge;
                if(charge==null)return base.WarmupTime;
                return TryAimingFactor(out float factor)
                    &&FullEnergyWarmupMath.TryNormalizeWait(charge.NextWaitTicks,factor,out float seconds)?seconds:0f;
            }
        }
        public override ThingDef Projectile => Charge?.SelectedProjectile ?? base.Projectile;
        public override void RecalculateWarmupTicks() { }
        private int AimTicks(LocalTargetInfo target) => ShouldAim ? (int)Mathf.Lerp(30, 240, (target.Cell - caster.Position).LengthHorizontal / 100f) : 0;
        public override bool TryStartCastOn(LocalTargetInfo target, LocalTargetInfo destination, bool surpriseAttack = false,
            bool canHitNonTargetPawns = true, bool preventFriendlyFire = false, bool nonInterruptingSelfCast = false)
        {
            CompFullEnergyCharge c = Charge;
            if (c == null || !c.HasResource || c.State.CatastropheCommitted) return false;
            // Cooling skips Begin, so guard its native-start path independently.
            if(!TryAimingFactor(out float factor)) { c.Cancel(false); return false; }
            if (!c.State.Cooling(c.Now) && !c.Begin(CasterPawn, target, AimTicks(target))) return false;
            if(!FullEnergyWarmupMath.TryNormalizeWait(c.NextWaitTicks,factor,out _))
            { c.Cancel(false); return false; }
            bool accepted = base.TryStartCastOn(target, destination, surpriseAttack, canHitNonTargetPawns, preventFriendlyFire, nonInterruptingSelfCast);
            if (!accepted) c.Cancel(false);
            return accepted;
        }
        public override void WarmupComplete()
        {
            CompFullEnergyCharge c = Charge;
            if (c == null || CasterPawn?.equipment?.Primary != EquipmentSource || !currentTarget.IsValid || currentTarget.ThingDestroyed)
            { Reset(); return; }
            if (c.State.Cooling(c.Now)) { WaitCharge(c.NextWaitTicks); return; }
            if (c.State.ActiveToken == 0 && !c.Begin(CasterPawn, currentTarget, AimTicks(currentTarget))) { Reset(); return; }
            if (!c.ContextValid || !c.HasResource) { Reset(); return; }
            if (c.State.Dangerous(c.Now, c.Props.catastrophicTicks)) { c.UpdateSession(); return; }
            if (!c.Ready) { WaitCharge(c.NextWaitTicks); return; }
            if (!TryFindCEShootLineFromTo(caster.Position, currentTarget, out _, out _))
            {
                if (c.IsEpoch) { WaitCharge(1); return; }
                Reset(); return;
            }
            // Native aim accuracy/mode is retained, while the one selected aim timer was already
            // included above. Do not append a second CE aim timer to the accepted charge schedule.
            aimingField.SetValue(this, true);
            base.WarmupComplete();
        }
        private void WaitCharge(int ticks) => CasterPawn.stances.SetStance(new Stance_Warmup(Math.Max(1, ticks), currentTarget, this));
        public void AdvanceReadyCharge()
        {
            if (Charge?.Ready != true || Bursting) return;
            if (CasterPawn.stances.curStance is Stance_Busy stance && stance.verb == this) CasterPawn.stances.CancelBusyStanceSoft();
            WarmupComplete();
        }
        public override bool TryCastShot()
        {
            CompFullEnergyCharge c = Charge;
            if (c == null || !c.Ready || !c.HasResource) return false;
            c.PresentReady();
            long token = c.State.ReserveEmission(c.Now, c.Minimum, c.Automatic, c.Props.catastrophicTicks);
            if (token == 0) return false;
            int before = numShotsFired;
            bool emitted = false;
            try { emitted = base.TryCastShot(); return emitted; }
            finally { c.EndEmission(token, emitted || NativeEmissionObserved || numShotsFired != before); }
        }
        protected override ProjectileCE SpawnProjectile()
        {
            ProjectileCE projectile = base.SpawnProjectile();
            if (projectile is Projectile_FullEnergyCE energy && Charge?.SnapshotPacket() is FullEnergyPacket packet) energy.SetPacket(packet);
            return projectile;
        }
        public override void Reset() { Charge?.Cancel(false); base.Reset(); }
        public override void ExposeData() { base.ExposeData(); if (Scribe.mode == LoadSaveMode.PostLoadInit) Reset(); }
    }

    public sealed class FullEnergyFlightExtension : DefModExtension
    {
        public int lifetimeTicks = 90;
        public float maxTravelCells = 65;
        public float bodyDiameter = .45f;
        public SoundDef impactSound;
        public bool hotShot;
    }

    public partial class Projectile_FullEnergyCE : BulletCE
    {
        [ThreadStatic] internal static bool OwnImpactAudio;
        private FullEnergyPacket packet;
        private bool packetSet, impactCommitted, shieldAbsorbed;
        private int age;
        private float traveled;
        protected int FullEnergyAge => age;
        protected float FullEnergyContactPath => traveled + (ExactPosition - LastPos).magnitude;
        public void SetContinuationBudget(int usedAge, float usedPath) { age = Math.Max(0, usedAge); traveled = Math.Max(0, usedPath); }
        public void SetPacket(FullEnergyPacket snapshot) { packet = snapshot.Copy(); packetSet = true; }
        private FullEnergyPacket Packet
        {
            get
            {
                if (packetSet) return packet;
                PlasmaRadialExtension p = def.GetModExtension<PlasmaRadialExtension>();
                return new FullEnergyPacket { damage = base.DamageAmount, ap = base.PenetrationAmount,
                    radialDamage = p?.damage ?? 0, innerRadius = p?.innerRadius ?? 0, outerRadius = p?.outerRadius ?? 0,
                    innerAP = p?.innerAP ?? 0, outerAP = p?.outerAP ?? 0 };
            }
        }
        public override float DamageAmount => packetSet ? packet.damage : base.DamageAmount;
        public override float PenetrationAmount => packetSet ? packet.ap : base.PenetrationAmount;
        public override void Tick()
        {
            FullEnergyFlightExtension p = def.GetModExtension<FullEnergyFlightExtension>();
            if (++age > (p?.lifetimeTicks ?? 90) || traveled > (p?.maxTravelCells ?? 65)) { Destroy(DestroyMode.Vanish); return; }
            base.Tick(); SampleQuasar();
        }
        protected override bool CheckForCollisionBetween()
        {
            Vector3 segment = ExactPosition - LastPos;
            float length = segment.magnitude;
            float remaining = (def.GetModExtension<FullEnergyFlightExtension>()?.maxTravelCells ?? 65) - traveled;
            if (float.IsNaN(length) || float.IsInfinity(length) || remaining <= 0)
            { Destroy(DestroyMode.Vanish); return true; }
            bool boundary = length >= remaining;
            if (boundary && length > .00001f) ExactPosition = LastPos + segment * (remaining / length);
            if (ticksToImpact < 0) ticksToImpact = 0;
            bool hit = base.CheckForCollisionBetween();
            traveled += (ExactPosition - LastPos).magnitude;
            if (hit || Destroyed) return true;
            if (boundary) { Destroy(DestroyMode.Vanish); return true; }
            return false;
        }
        public void MarkShieldAbsorption() { shieldAbsorbed = true; QuasarIntercepted(ExactPosition); }
        public override void InterceptProjectile(object interceptor, Vector3 impactPosition, bool destroyCompletely = false)
        { shieldAbsorbed = true; base.InterceptProjectile(interceptor, impactPosition, destroyCompletely); QuasarIntercepted(impactPosition); }
        public override void Impact(Thing hitThing)
        {
            if (impactCommitted) return;
            impactCommitted = true;
            Map map = Map; Vector3 center = ExactPosition; Thing source = launcher;
            FullEnergyPacket payload = Packet.Copy();
            bool previousAudioScope = OwnImpactAudio;
            OwnImpactAudio = true;
            try { base.Impact(hitThing); }
            finally { OwnImpactAudio = previousAudioScope; }
            if (map == null) return;
            if (!shieldAbsorbed) FullEnergyRadial.Apply(map, center, source, def, payload, hitThing);
            DrawEnergyImpact(map, center, shieldAbsorbed ? .3f : Math.Max(.22f, payload.outerRadius), shieldAbsorbed);
            def.GetModExtension<FullEnergyFlightExtension>()?.impactSound?.PlayOneShot(new TargetInfo(center.ToIntVec3(), map));
        }
        public override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            if (landed || impactCommitted || DrawQuasar()) return;
            float diameter = def.GetModExtension<FullEnergyFlightExtension>()?.bodyDiameter ?? .45f;
            if (packetSet) diameter *= Mathf.Lerp(.74f, 1f, Mathf.Clamp01((packet.damage - 32) / 28f));
            if (def.GetModExtension<FullEnergyFlightExtension>()?.hotShot == true) FullEnergyDrawing.HotShot(DrawPos, velocity, diameter);
            else FullEnergyDrawing.Bolt(DrawPos, (ExactPosition - LastPos).Yto0(), diameter);
        }
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref packetSet, "fullEnergyPacketSet");
            if (Scribe.mode == LoadSaveMode.LoadingVars && packet == null) packet = new FullEnergyPacket();
            if (packetSet)
            {
                Scribe_Values.Look(ref packet.damage, "fullEnergyDirect"); Scribe_Values.Look(ref packet.ap, "fullEnergyDirectAP");
                Scribe_Values.Look(ref packet.radialDamage, "fullEnergyRadial"); Scribe_Values.Look(ref packet.innerRadius, "fullEnergyInnerRadius");
                Scribe_Values.Look(ref packet.outerRadius, "fullEnergyOuterRadius"); Scribe_Values.Look(ref packet.innerAP, "fullEnergyInnerAP"); Scribe_Values.Look(ref packet.outerAP, "fullEnergyOuterAP");
            }
            Scribe_Values.Look(ref impactCommitted, "fullEnergyImpactCommitted"); Scribe_Values.Look(ref age, "fullEnergyAge");
            Scribe_Values.Look(ref traveled, "fullEnergyTraveled"); Scribe_Values.Look(ref shieldAbsorbed, "fullEnergyShieldAbsorbed");
        }
    }

    /// <summary>Stateless trajectory worker. Zero-gravity shots use direct aim and finite metadata;
    /// the projectile's own saved age/path fence remains the actual expiry authority.</summary>
    public sealed class FullEnergyTrajectoryWorker : BallisticsTrajectoryWorker
    {
        public override float ShotAngle(ProjectilePropertiesCE props, Vector3 source, Vector3 targetPos, float? speed = null)
            => Math.Abs(props.GravityPerWidth) < .00001f ? Mathf.Atan2(targetPos.y - source.y, (targetPos - source).Yto0().magnitude)
                : base.ShotAngle(props, source, targetPos, speed);
        public override float GetFlightTime(float angle, float speed, float gravity, float height)
            => Math.Abs(gravity) < .00001f ? 2 : base.GetFlightTime(angle, speed, gravity, height);
        public override float DistanceTraveled(float height, float speed, float angle, float gravity)
            => Math.Abs(gravity) < .00001f ? speed * 2 : base.DistanceTraveled(height, speed, angle, gravity);
        public override bool CanReachPos(ProjectilePropertiesCE props, float speed, Vector3 source, Vector3 target, out int ticks)
        {
            if (Math.Abs(props.GravityPerWidth) >= .00001f) return base.CanReachPos(props, speed, source, target, out ticks);
            ticks = Mathf.CeilToInt((target - source).magnitude / Math.Max(.01f, speed) * 60); return speed > 0;
        }
        protected override void Accelerate(ProjectileCE projectile) { AffectedByGravity(projectile); }
    }

    [HarmonyPatch(typeof(ProjectileCE), "CheckIntercept")]
    internal static class FullEnergyNativeShieldObservation
    {
        private static void Postfix(ProjectileCE __instance, bool __result)
        { if (__result && __instance is Projectile_FullEnergyCE energy) energy.MarkShieldAbsorption(); }
    }

    [HarmonyPatch(typeof(SoundStarter), nameof(SoundStarter.PlayOneShot), new[] { typeof(SoundDef), typeof(SoundInfo) })]
    internal static class FullEnergyImpactAudioFence
    {
        private static bool Prefix(SoundDef __0) => !Projectile_FullEnergyCE.OwnImpactAudio || __0 != SoundDefOf.BulletImpact_Ground;
    }

    public static class FullEnergyRadial
    {
        public static void Apply(Map map, Vector3 center, Thing source, ThingDef weapon, FullEnergyPacket packet, Thing directVictim = null)
        {
            DamageDef damageDef = DefDatabase<DamageDef>.GetNamedSilentFail("SEAFHD2_PlasmaRadialSharp");
            IntVec3 origin = center.ToIntVec3();
            if (map == null || damageDef == null || packet.outerRadius <= 0 || packet.radialDamage <= 0 || !origin.InBounds(map)) return;
            var hit = new HashSet<Thing>();
            foreach (IntVec3 c in GenRadial.RadialCellsAround(origin, packet.outerRadius + 1.5f, true))
            {
                if (!c.InBounds(map)) continue;
                foreach (Thing victim in c.GetThingList(map).ToList())
                {
                    if (victim == null || victim.Destroyed || victim is ProjectileCE || !hit.Add(victim)
                        || !(victim is Pawn) && !victim.def.useHitPoints) continue;
                    float distance = victim == directVictim ? 0 : victim.OccupiedRect().Cells.Min(v => (v.ToVector3Shifted() - center).Yto0().magnitude);
                    float damage = EnergyMath.RadialDamage(distance, packet.innerRadius, packet.outerRadius, packet.radialDamage, .5f);
                    if (damage <= 0 || victim != directVictim && !GenSight.LineOfSight(origin, victim.Position, map, true)) continue;
                    float ap = EnergyMath.RadialPenetration(distance, packet.innerRadius, packet.outerRadius, packet.innerAP, packet.outerAP);
                    victim.TakeDamage(new DamageInfo(damageDef, damage, ap, -1, source, null, weapon, intendedTarget: victim));
                }
            }
        }
    }

    public sealed class FullEnergyMapComponent : MapComponent
    {
        private readonly HashSet<CompFullEnergyCharge> charges = new HashSet<CompFullEnergyCharge>();
        private readonly List<CompFullEnergyCharge> expiredCharges = new List<CompFullEnergyCharge>();
        private readonly List<FullEnergyImpact> impacts = new List<FullEnergyImpact>();
        public int ChargeDraws { get; private set; }
        public int ImpactDraws { get; private set; }
        public FullEnergyMapComponent(Map map) : base(map) { }
        public void Register(CompFullEnergyCharge charge) { if (charge != null) charges.Add(charge); }
        public void Impact(Vector3 center, float radius, bool rupture)
        {
            if (radius <= 0) return;
            if (impacts.Count >= 128) impacts.RemoveAt(0);
            impacts.Add(new FullEnergyImpact { Center = center, Radius = radius, Rupture = rupture, Tick = GenTicks.TicksGame });
        }
        public override void MapComponentTick()
        {
            expiredCharges.Clear();
            foreach (CompFullEnergyCharge charge in charges)
            { charge.UpdateSession(); if (charge.parent.Destroyed || !charge.PresentationActive) expiredCharges.Add(charge); }
            foreach (CompFullEnergyCharge charge in expiredCharges) charges.Remove(charge);
            impacts.RemoveAll(i => GenTicks.TicksGame - i.Tick > 24);
        }
        public override void MapComponentDraw()
        {
            foreach (CompFullEnergyCharge charge in charges) { charge.DrawCharge(); ++ChargeDraws; }
            foreach (FullEnergyImpact impact in impacts) { FullEnergyDrawing.Impact(impact.Center, impact.Radius, GenTicks.TicksGame - impact.Tick, impact.Rupture); ++ImpactDraws; }
        }
        private void Clear()
        {
            foreach (CompFullEnergyCharge charge in charges) charge.Cancel(false);
            charges.Clear(); impacts.Clear();
        }
        public override void MapRemoved() { Clear(); base.MapRemoved(); }
        public override void ExposeData() { if (Scribe.mode == LoadSaveMode.LoadingVars) Clear(); }
    }
    internal sealed class FullEnergyImpact { public Vector3 Center; public float Radius; public bool Rupture; public int Tick; }

    /// <summary>Mechanism-specific procedural glow/charge/vent/rupture geometry. State and collision
    /// endpoints are the only inputs; no debug graphics, global bloom, explosion audio or camera shake.</summary>
    [StaticConstructorOnStartup]
    internal static class FullEnergyDrawing
    {
        private static readonly Material material = new Material(ShaderDatabase.TransparentPostLight)
            { name = "SEAF energy charge and plasma", mainTexture = BaseContent.WhiteTex, color = Color.white };
        private static readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        private static readonly Mesh disc = Polygon(Enumerable.Range(0, 24).Select(i => new Vector3(Mathf.Sin(i * Mathf.PI / 12) * .5f, 0, Mathf.Cos(i * Mathf.PI / 12) * .5f)).ToArray());
        private static readonly Mesh shard = Polygon(new[] { new Vector3(0, 0, -.5f), new Vector3(-.5f, 0, .2f), new Vector3(0, 0, .5f), new Vector3(.5f, 0, .2f) });
        private static readonly Mesh arc = ArcMesh();
        private static Mesh Polygon(Vector3[] vertices)
        {
            var mesh = new Mesh { name = "SEAF finished energy particle", vertices = vertices };
            var indices = new List<int>(); for (int i = 1; i < vertices.Length - 1; i++) { indices.Add(0); indices.Add(i); indices.Add(i + 1); }
            mesh.triangles = indices.ToArray(); mesh.RecalculateBounds(); mesh.RecalculateNormals(); return mesh;
        }
        private static Mesh ArcMesh()
        {
            var points = new List<Vector3>(); var indices = new List<int>();
            for (int i = 0; i <= 14; i++)
            {
                float a = i / 14f * Mathf.PI * 1.35f;
                points.Add(new Vector3(Mathf.Sin(a) * .5f, 0, Mathf.Cos(a) * .5f));
                points.Add(new Vector3(Mathf.Sin(a) * .46f, 0, Mathf.Cos(a) * .46f));
                if (i == 0) continue; int at = i * 2;
                indices.AddRange(new[] { at - 2, at, at - 1, at, at + 1, at - 1 });
            }
            var mesh = new Mesh { name = "SEAF plasma charge segmented arc", vertices = points.ToArray(), triangles = indices.ToArray() };
            mesh.RecalculateBounds(); mesh.RecalculateNormals(); return mesh;
        }
        private static void Draw(Mesh mesh, Vector3 pos, float angle, float width, float length, Color color)
        {
            block.SetColor(ShaderPropertyIDs.Color, color);
            Graphics.DrawMesh(mesh, Matrix4x4.TRS(pos, Quaternion.AngleAxis(angle, Vector3.up), new Vector3(width, 1, length)), material, 0, null, 0, block);
        }
        internal static void Bolt(Vector3 pos, Vector3 motion, float diameter)
        {
            pos.y = AltitudeLayer.MoteOverhead.AltitudeFor();
            float angle = motion.sqrMagnitude > .00001f ? motion.AngleFlat() : 0;
            Draw(shard, pos, angle, diameter * .6f, diameter * 2.7f, new Color(.1f, .52f, 1, .24f));
            Draw(disc, pos, 0, diameter * 1.65f, diameter * 1.65f, new Color(.15f, .55f, 1, .15f));
            pos.y += .002f; Draw(disc, pos, 0, diameter, diameter, new Color(.12f, .57f, 1, .9f));
            pos.y += .002f; Draw(disc, pos, 0, diameter * .36f, diameter * .5f, new Color(.8f, .96f, 1, .98f));
        }
        internal static void HotShot(Vector3 pos, Vector3 motion, float diameter)
        {
            pos.y = AltitudeLayer.MoteOverhead.AltitudeFor();
            float angle = motion.Yto0().sqrMagnitude > .0001f ? motion.Yto0().AngleFlat() : 0;
            Draw(shard, pos, angle, diameter * .9f, diameter * 3.6f, new Color(1, .24f, .08f, .24f));
            pos.y += .002f; Draw(shard, pos, angle, diameter * .36f, diameter * 2.8f, new Color(1, .46f, .16f, .94f));
            pos.y += .002f; Draw(shard, pos, angle, diameter * .10f, diameter * 2.4f, new Color(1, .95f, .78f, 1));
        }
        internal static void Charge(Vector3 muzzle, Vector3 heading, float progress, bool active, bool cooling, bool warning, bool severe, int tick, int ventAge, bool quasar)
        {
            float phase = tick * (severe ? 18 : warning ? 10 : 4);
            if (active)
            {
                Color edge = warning ? new Color(1, .42f, .12f, severe ? .9f : .6f) : new Color(.15f, .66f, 1, .6f);
                float size = (quasar ? .42f : .26f) + progress * (quasar ? .46f : .34f);
                Draw(arc, muzzle, phase, size, size, edge);
                Draw(arc, muzzle + heading * .03f, -phase + 180, size * .65f, size * .65f, new Color(.52f, .86f, 1, .65f));
                Draw(disc, muzzle, 0, size * .30f, size * .30f, new Color(.7f, .93f, 1, .72f));
                for (int i = 0; i < 3; i++)
                {
                    float f = ((tick + i * 7) % 21) / 21f;
                    float a = i * Mathf.PI * 2 / 3 + phase * Mathf.Deg2Rad;
                    Vector3 offset = new Vector3(Mathf.Sin(a), 0, Mathf.Cos(a)) * size * (.75f - f * .5f);
                    Draw(shard, muzzle + offset, -a * Mathf.Rad2Deg, .035f, .10f + progress * .08f, edge);
                }
                if (warning)
                    Draw(arc, muzzle, -phase * .7f, size * (severe ? 1.5f : 1.25f), size * (severe ? 1.5f : 1.25f), new Color(1, .32f, .08f, .28f + .2f * Mathf.Sin(tick * .7f)));
            }
            if (cooling || ventAge >= 0 && ventAge < 15)
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    Vector3 lateral = Vector3.Cross(heading, Vector3.up) * side;
                    float f = cooling ? (tick % 30) / 30f : ventAge / 15f;
                    Vector3 pos = muzzle - heading * .30f + lateral * (.08f + f * .22f);
                    Draw(shard, pos, lateral.AngleFlat(), .09f * (1 - f), .28f + f * .15f, new Color(.52f, .82f, 1, .24f * (1 - f)));
                }
            }
        }
        internal static void Impact(Vector3 pos, float radius, int age, bool rupture)
        {
            if (age < 0 || age > 24) return;
            pos.y = AltitudeLayer.MoteOverhead.AltitudeFor();
            float f = age / 24f, growth = Mathf.Min(1, age / 5f);
            float diameter = radius * 2;
            Draw(disc, pos, 0, diameter * growth, diameter * growth, new Color(.12f, .49f, 1, (rupture ? .28f : .18f) * (1 - f)));
            Draw(arc, pos, age * 3, diameter * growth, diameter * growth, new Color(.3f, .72f, 1, .7f * (1 - f)));
            Draw(arc, pos, age * -3 + 160, diameter * growth * .98f, diameter * growth * .98f, new Color(.3f, .72f, 1, .7f * (1 - f)));
            if (age < 8) Draw(disc, pos, 0, diameter * .3f * (1 - age / 8f), diameter * .3f * (1 - age / 8f), new Color(.78f, .95f, 1, .9f * (1 - age / 8f)));
            for (int i = 0; i < 7; i++)
            {
                float angle = (i * 137.5f + 17) * Mathf.Deg2Rad;
                Vector3 off = new Vector3(Mathf.Sin(angle), 0, Mathf.Cos(angle)) * radius * growth * .75f;
                Draw(shard, pos + off, -angle * Mathf.Rad2Deg, .035f * (1 - f), .18f * (1 - f), new Color(.45f, .83f, 1, .8f * (1 - f)));
            }
        }
    }
}
