using System;
using CombatExtended;
using HarmonyLib;
using RimWorld;
using SEAFHD2.Core;
using Verse;
using Verse.AI;

namespace SEAFHD2.CE
{
    /// <summary>
    /// A single native CE burst is the sustained session. Its defensive count bound exceeds
    /// the selected weapon's thermal cutoff. CE owns the sole burst scheduler, aiming, native
    /// pulse/pellet traces, obstruction tests and impact metadata.
    /// </summary>
    // CPU_THERMAL_ORDER_LEASE_BEGIN
    internal static class ThermalOrderLeaseContract
    {
        // A pooled Job can retain its object identity while receiving a new loadID.
        // No specific JobDef is privileged: native AI Wait_Combat/Hunt are valid owners.
        internal static bool Matches(bool bound, object owner, object pawn, object job, object currentJob,
            int loadID, int currentLoadID, object map, object currentMap, object weapon, object currentWeapon,
            bool sameOrigin, bool sameIntent)
            => bound && owner != null && job != null && map != null && weapon != null
                &&ReferenceEquals(owner,pawn)&&ReferenceEquals(job,currentJob)&&loadID==currentLoadID
                &&ReferenceEquals(map,currentMap)&&ReferenceEquals(weapon,currentWeapon)&&sameOrigin&&sameIntent;
    }
    // CPU_THERMAL_ORDER_LEASE_END

    public class Verb_ThermalCE : Verb_ShootCE
    {
        // Optional bounded harness telemetry; no subscribers or logging in normal gameplay.
        public static event Action<Verb_ThermalCE, string, int> SessionInterrupted;
        private bool waitingForThermal;
        private bool needsFreshAcquisition;
        private LocalTargetInfo sessionTarget = LocalTargetInfo.Invalid;
        private bool orderBound;
        private Pawn orderPawn;
        private Job orderJob;
        private int orderLoadID;
        private Map orderMap;
        private ThingWithComps orderWeapon;
        private IntVec3 orderOrigin;
        private LocalTargetInfo orderIntent = LocalTargetInfo.Invalid;
        private int lastRecoveryAttempt = -99999;
        public CompThermalWeapon Thermal => EquipmentSource?.TryGetComp<CompThermalWeapon>();

        // The event bound can never become a short repeating burst before a thermal cutoff.
        // Trident retains its original explicit twelve-event bound in the compatibility class.
        public override int ShotsPerBurst
        {
            get
            {
                CompProperties_ThermalWeapon p = Thermal?.Props;
                if (p == null) return 12;
                return EnergyMath.ThermalSessionBound(p.capacity, p.heatPerEvent, p.eventIntervalTicks, p.coolingDelayTicks, p.coolingPerSecond);
            }
        }
        public override float WarmupTime => (Thermal?.Props.acquisitionTicks ?? 36) / 60f;
        public override void RecalculateWarmupTicks() { } // CE faster-repeat reduction must not bypass fresh acquisition.

        private bool OwnsCurrentOrder()
        {
            Pawn pawn = CasterPawn;
            Job current = pawn?.CurJob;
            return ThermalOrderLeaseContract.Matches(orderBound,orderPawn,pawn,orderJob,current,
                orderLoadID,current?.loadID ?? -1,orderMap,pawn?.Map,orderWeapon,EquipmentSource,
                pawn != null && pawn.Position == orderOrigin,currentTarget == orderIntent);
        }
        private void BindOrder(Pawn pawn, LocalTargetInfo intent)
        {
            orderPawn=pawn;orderJob=pawn.CurJob;orderLoadID=orderJob.loadID;
            orderMap=pawn.Map;orderWeapon=EquipmentSource;orderOrigin=pawn.Position;
            orderIntent=intent;orderBound=true;
        }
        private void ClearOrder()
        {
            orderBound=false;orderPawn=null;orderJob=null;orderLoadID=-1;orderMap=null;orderWeapon=null;
            orderOrigin=IntVec3.Invalid;orderIntent=LocalTargetInfo.Invalid;
        }
        private void CancelOldOrder()
        {
            SessionInterrupted?.Invoke(this,"order-context-changed",Find.TickManager.TicksGame);
            AbortWarmup(); // Native Reset ends this burst; it never touches saved heat/resources.
        }
        public override bool TryStartCastOn(LocalTargetInfo target, LocalTargetInfo destination, bool surpriseAttack=false,
            bool canHitNonTargetPawns=true, bool preventFriendlyFire=false, bool nonInterruptingSelfCast=false)
        {
            if((orderBound||Bursting||WarmingUp)&&(!OwnsCurrentOrder()||target!=orderIntent))CancelOldOrder();
            // A repeat query of an active, still-owned native session cannot rebind it.
            if(Bursting||WarmingUp)
                return base.TryStartCastOn(target,destination,surpriseAttack,canHitNonTargetPawns,preventFriendlyFire,nonInterruptingSelfCast);
            Pawn pawn=CasterPawn;
            if(pawn?.CurJob==null||Thermal?.IsHeldBy(pawn)!=true||pawn.pather?.Moving==true)return false;
            BindOrder(pawn,target);
            bool accepted;
            try { accepted=base.TryStartCastOn(target,destination,surpriseAttack,canHitNonTargetPawns,preventFriendlyFire,nonInterruptingSelfCast); }
            catch { ClearOrder();throw; }
            if(!accepted&&!Bursting&&!WarmingUp)ClearOrder();
            return accepted;
        }

        private void AbortWarmup()
        {
            Pawn pawn = CasterPawn;
            Reset();
            if (pawn?.stances?.curStance is Stance_Warmup warmup && warmup.verb == this)
                pawn.stances.CancelBusyStanceSoft();
        }

        public override bool Available()
        {
            if (!base.Available())
                return false;
            CompThermalWeapon thermal = Thermal;
            if (thermal == null)
                return false;
            thermal.Advance();
            // A Conserve pause is usable: WarmupComplete waits with hysteresis instead of
            // repeatedly failing attack jobs or switching away. Burnout requires physical supply.
            return thermal.State.InstalledSink && !thermal.State.Burned && thermal.State.ActiveReplacement == 0;
        }

        public override void WarmupComplete()
        {
            if(!OwnsCurrentOrder()){CancelOldOrder();return;}
            CompThermalWeapon thermal = Thermal;
            Pawn pawn = CasterPawn;
            if (thermal == null || !thermal.IsHeldBy(pawn) || !currentTarget.IsValid || currentTarget.ThingDestroyed)
            {
                AbortWarmup();
                return;
            }
            if (!thermal.CanEmit(pawn))
            {
                if (thermal.State.Burned || !thermal.State.InstalledSink || thermal.State.ActiveReplacement != 0)
                {
                    AbortWarmup();
                    return;
                }
                waitingForThermal = needsFreshAcquisition = true;
                pawn.stances.SetStance(new Stance_Warmup(thermal.TicksUntilResume, currentTarget, this));
                return;
            }
            if (waitingForThermal || needsFreshAcquisition)
            {
                waitingForThermal = needsFreshAcquisition = false;
                pawn.stances.SetStance(new Stance_Warmup(thermal.Props.acquisitionTicks, currentTarget, this));
                return;
            }
            sessionTarget = currentTarget;
            // Native CE adds its selected aim-mode time once here. Its second WarmupComplete
            // invocation starts this same session, rather than a second independent scheduler.
            base.WarmupComplete();
        }

        public override bool TryCastShot()
        {
            // Native VerbTick can outlive AttackStatic after a stationary new order.
            // Refuse before reservation, ray emission, heat or a future cooldown acquisition.
            if(!OwnsCurrentOrder()){CancelOldOrder();return false;}
            CompThermalWeapon thermal = Thermal;
            Pawn pawn = CasterPawn;
            if (thermal == null || !thermal.IsHeldBy(pawn) || pawn.pather?.Moving == true || !currentTarget.IsValid || currentTarget.ThingDestroyed)
            {
                EquipmentSource?.TryGetComp<CompSustainedBeam>()?.Stop("owner-movement-or-target");
                SessionInterrupted?.Invoke(this, "owner-movement-or-target", Find.TickManager.TicksGame);
                return false;
            }
            if (numShotsFired > 0 && (currentTarget != sessionTarget || Retarget()))
            {
                needsFreshAcquisition = false; // Ending this native burst ensures a new normal acquisition.
                EquipmentSource?.TryGetComp<CompSustainedBeam>()?.Stop("retarget");
                SessionInterrupted?.Invoke(this, "retarget", Find.TickManager.TicksGame);
                return false;
            }
            long reservation = thermal.ReserveEmission(pawn);
            if (reservation == 0)
            {
                EquipmentSource?.TryGetComp<CompSustainedBeam>()?.Stop("thermal-gate");
                SessionInterrupted?.Invoke(this, "thermal-gate", Find.TickManager.TicksGame);
                return false;
            }
            int before = numShotsFired;
            EquipmentSource.TryGetComp<CompEnergyDischarge>()?.Begin();
            bool result;
            try
            {
                result = base.TryCastShot();
            }
            finally
            {
                // A native late deterioration failure may return false after all six rays emitted.
                // Count the entire native pellet group once, not its individual impacts/hits.
                thermal.CommitEmission(reservation, numShotsFired > before, pawn);
            }
            if (!result)
            {
                EquipmentSource?.TryGetComp<CompSustainedBeam>()?.Stop("native-shot-failed");
                SessionInterrupted?.Invoke(this, numShotsFired > before ? "native-late-false" : "native-no-emission", Find.TickManager.TicksGame);
            }
            return result;
        }

        protected override ProjectileCE SpawnProjectile()
        {
            ProjectileCE shot = base.SpawnProjectile();
            if (shot is EnergyBeamCE beam)
                beam.sourceDischarge = EquipmentSource?.TryGetComp<CompEnergyDischarge>();
            return shot;
        }

        public override void VerbTickCE()
        {
            if(orderBound&&!OwnsCurrentOrder()){CancelOldOrder();return;}
            base.VerbTickCE();
            CompThermalWeapon thermal = Thermal;
            Pawn pawn = CasterPawn;
            if (thermal == null || !thermal.IsHeldBy(pawn))
                return;
            thermal.Advance();
            // A policy change may release a long cooling wait. Restart acquisition at this
            // safe boundary rather than retaining the old full cooling timer.
            if (waitingForThermal && thermal.CanEmit(pawn))
                WarmupComplete();
            if ((!thermal.State.Burned && thermal.State.InstalledSink) || Bursting || thermal.State.ActiveReplacement != 0)
                return;
            // A manual movement/work order cancels combat recovery. Do not interrupt it every
            // thirty ticks merely because an equipped weapon happens to have a burned sink.
            if (pawn.CurJobDef != JobDefOf.AttackStatic && pawn.CurJobDef != JobDefOf.Wait_Combat && pawn.CurJobDef != JobDefOf.Hunt)
                return;
            int tick = Find.TickManager.TicksGame;
            if (tick - lastRecoveryAttempt < 30 || pawn.CurJobDef == DefDatabase<JobDef>.GetNamedSilentFail("SEAFHD2_ReplaceHeatSink"))
                return;
            lastRecoveryAttempt = tick;
            if (thermal.TryStartReplacement(pawn))
                return;
            // Match CE's ordinary no-ammo fallback: same selector/restrictions and inventory job.
            // The narrow selector postfix excludes burned thermal guns without injecting an
            // unsafe rejecting predicate into CE's native expression.
            CompInventory inventory = pawn.TryGetComp<CompInventory>();
            if (inventory != null && pawn.CurJobDef != JobDefOf.Hunt && inventory.TryFindViableWeapon(out ThingWithComps alternate, useAOE: !pawn.IsColonist))
                pawn.jobs.StartJob(JobMaker.MakeJob(CE_JobDefOf.EquipFromInventory, alternate), JobCondition.InterruptForced, resumeCurJobAfterwards: true);
        }

        public override void Reset()
        {
            EquipmentSource?.TryGetComp<CompSustainedBeam>()?.Stop("verb-reset");
            if (Bursting)
                SessionInterrupted?.Invoke(this, "native-reset-while-bursting", Find.TickManager.TicksGame);
            base.Reset();
            waitingForThermal = needsFreshAcquisition = false;
            sessionTarget = LocalTargetInfo.Invalid;
            ClearOrder();
        }

        public override void ExposeData()
        {
            base.ExposeData();
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
                Reset(); // A loaded attack must acquire afresh; saved weapon heat/burnout are untouched.
        }
    }

    [HarmonyPatch(typeof(Verb), nameof(Verb.VerbTick))]
    public static class TridentEmissionTickPatch
    {
        public static bool Prefix(Verb __instance)
        {
            // Pawn stance warmup completes before EquipmentTracker.VerbsTick on this game
            // version. It emits the first discharge immediately, then native VerbTick would
            // decrement the freshly initialized twelve-tick timer during that same tick.
            // Keep CE's single scheduler, but never advance it on a tick that already emitted.
            // Later ticks still execute native VerbTick normally; no synthetic shot is returned.
            if (__instance is Verb_ThermalCE trident && trident.Bursting
                && trident.Thermal?.State.LastEmissionTick == Find.TickManager.TicksGame)
                return false;
            return true;
        }
    }
}
