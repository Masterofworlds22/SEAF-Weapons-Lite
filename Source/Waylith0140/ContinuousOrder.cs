using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace SEAFHD2.CE
{
    // One ordinary, non-suspendable pawn job owns a single native warmup and burst.
    // No extra clock fires projectiles. All aim progression uses simulation ticks.
    public sealed class JobDriver_ContinuousFire : JobDriver
    {
        private CompContinuousFire mode;
        private Verb verb;
        private Map field;
        private IntVec3 origin;
        private int orderID, updated, firstShot = -1;
        private float lastYaw;
        private Pawn previous;
        private IntVec3 previousCell;
        private bool restored, released, turningLast;
        internal bool Casting { get; private set; }
        internal bool InShot { get; private set; }
        internal bool Turning { get; private set; }
        internal bool Unlock { get; private set; }
        internal bool NewRange { get; set; }
        internal float Spread { get; private set; }
        internal float Goal { get; private set; }
        public float Yaw { get; private set; }
        public float Center { get; private set; }
        private Pawn Mark => job.targetA.Thing as Pawn;

        internal static JobDriver_ContinuousFire Owner(Verb shot)
        {
            if (shot?.caster is Pawn p && p.jobs?.curDriver is JobDriver_ContinuousFire d
                && d.verb == shot && d.Casting && !d.released) return d;
            return null;
        }

        private bool Bound => !released && !restored && mode?.Session == this && mode.Enabled && mode.Valid(pawn)
            && pawn.CurJob == job && job.loadID == orderID && job.verbToUse == verb
            && mode.Primary == verb && verb.caster == pawn && job.targetB.Thing == mode.parent
            && pawn.Map == field && pawn.Position == origin && !pawn.pather.Moving
            && !pawn.mindState.MeleeThreatStillThreat;

        public override bool TryMakePreToilReservations(bool errorOnFailed) => true;

        public override void ExposeData()
        {
            base.ExposeData();
            // No pawns, shot counters, pending rounds or controller references are
            // reconstituted. Only this specific job is retired on load.
            if (Scribe.mode == LoadSaveMode.LoadingVars) restored = true;
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            AddFinishAction(_ => Disarm());
            var fire = ToilMaker.MakeToil("SEAFHD2_SustainAutomatic");
            fire.defaultCompleteMode = ToilCompleteMode.Never;
            fire.handlingFacing = true;
            fire.activeSkill = () => SkillDefOf.Shooting;
            fire.initAction = Begin;
            fire.tickAction = UpdateOrder;
            yield return fire;
        }

        private void Begin()
        {
            if (restored) { RetireLoaded(); return; }
            mode = job.targetB.Thing?.TryGetComp<CompContinuousFire>();
            verb = job.verbToUse;
            if (mode?.Enabled != true || !job.playerForced || !mode.Valid(pawn) || mode.Primary != verb ||
                !NativeFire.Accepts(verb) || mode.Session != null || !FireSector.Intended(pawn, Mark, verb))
            { EndJobWith(JobCondition.Incompletable); return; }
            pawn.pather.StopDead();
            field = pawn.Map;
            origin = pawn.Position;
            orderID = job.loadID;
            mode.Session = this;
            Center = Yaw = Goal = lastYaw = FireSector.Heading(pawn, Mark);
            updated = GenTicks.TicksGame;
        }

        private void RetireLoaded()
        {
            if (pawn.equipment?.Primary == job.targetB.Thing && job.verbToUse is Verb old &&
                old == pawn.equipment?.Primary?.GetComp<CompEquippable>()?.PrimaryVerb)
            {
                old.Reset();
                if (pawn.stances.curStance is Stance_Warmup warm && warm.verb == old)
                    pawn.stances.CancelBusyStanceSoft();
            }
            EndJobWith(JobCondition.Succeeded);
        }

        private void UpdateOrder()
        {
            if (restored) { RetireLoaded(); return; }
            if (!Bound) { EndJobWith(JobCondition.Incompletable); return; }
            if (!Casting)
            {
                if (pawn.stances.FullBodyBusy || verb.Bursting || verb.WarmingUp) return;
                if (!FireSector.Intended(pawn, Mark, verb) || !FireSector.Inside(Center, FireSector.Heading(pawn, Mark), mode.Arc)
                    || !NativeFire.Ready(verb, pawn) || !verb.Available())
                {
                    if (pawn.CurJob == job) EndJobWith(JobCondition.Incompletable);
                    return;
                }
                Casting = true;
                if (!verb.TryStartCastOn(Mark, canHitNonTargetPawns: true, preventFriendlyFire: true) && pawn.CurJob == job)
                    EndJobWith(JobCondition.Incompletable);
                return;
            }
            if (!verb.Bursting && !verb.WarmingUp) { EndJobWith(JobCondition.Succeeded); return; }
            if (!Track()) { Cease(); return; }
            pawn.rotationTracker.FaceCell((pawn.TrueCenter() + FireSector.Direction(Yaw) * 5f).ToIntVec3());
        }

        private bool Track()
        {
            if (!FireSector.Hostile(pawn, Mark) ||
                !FireSector.Inside(Center, FireSector.Heading(pawn, Mark), mode.Arc) ||
                pawn.Position.DistanceToSquared(Mark.Position) > verb.EffectiveRange * verb.EffectiveRange)
            {
                if (firstShot < 0) return false;
                Pawn next = FireSector.Next(pawn, verb, Center, mode.Arc, Yaw);
                if (next == null) return false;
                job.targetA = next;
            }
            int now = GenTicks.TicksGame;
            Goal = FireSector.Heading(pawn, Mark);
            // 60 degrees / second at 60 ticks / second, including the 359 -> 0 crossing.
            Yaw = Mathf.Repeat(Mathf.MoveTowardsAngle(Yaw, Goal, Mathf.Max(0, now - updated)), 360f);
            updated = now;
            return true;
        }

        internal bool Redirect(Pawn candidate)
        {
            if (!Bound || firstShot < 0 || !verb.Bursting ||
                !FireSector.Inside(Center, FireSector.Heading(pawn, candidate), mode.Arc)) return false;
            // Spend elapsed time on the prior direction, never on an order just issued.
            if (FireSector.Hostile(pawn, Mark)) Track();
            updated = GenTicks.TicksGame;
            job.targetA = candidate;
            return true;
        }

        internal bool Prepare(ref LocalTargetInfo target, ref int remaining)
        {
            if (!Bound || !Track() || !FireSector.Intended(pawn, Mark, verb)) return false;
            int now = GenTicks.TicksGame;
            Turning = Mathf.Abs(Mathf.DeltaAngle(Yaw, Goal)) > .001f;
            float age = firstShot < 0 ? 0f : Mathf.Clamp01((now - firstShot) / 60f);
            Spread = 1.25f + 2f * age + (Turning ? 3.25f : 0f);
            if (!FireSector.Safe(pawn, Mark, verb, lastYaw, Yaw, Spread)) return false;
            NewRange = previous != null && (previous != Mark || previousCell != Mark.Position);
            // A walking pawn's interpolated center moves between cell changes.
            Unlock = NewRange || Turning || turningLast || previous != Mark ||
                Mathf.Abs(Mathf.DeltaAngle(lastYaw, Yaw)) > .001f;
            if (!NativeFire.ArmShot(verb, Mark, ref remaining)) return false;
            target = Mark;
            previous = Mark;
            previousCell = Mark.Position;
            lastYaw = Yaw;
            turningLast = Turning;
            if (firstShot < 0) firstShot = now;
            InShot = true;
            return true;
        }

        internal void CompleteShot()
        {
            InShot = false;
            // An empty belt can synchronously start a CE reload from inside the
            // final shot. Never end the replacement job or touch the new weapon.
            if (released && verb.Bursting) verb.Reset();
        }

        internal void Cease()
        {
            Disarm();
            if (pawn.CurJob == job && pawn.jobs.curDriver == this)
                EndJobWith(JobCondition.InterruptForced);
        }

        internal void Disarm()
        {
            if (released) return;
            released = true;
            if (mode?.Session == this) mode.Session = null;
            if (!Casting || InShot) return;
            bool recovering = verb.Bursting && firstShot >= 0;
            LocalTargetInfo focus = job.targetA;
            verb.Reset();
            if (pawn?.stances?.curStance is Stance_Busy busy && busy.verb == verb)
            {
                if (busy is Stance_Warmup) pawn.stances.CancelBusyStanceSoft();
                else if (recovering && pawn.Spawned && !pawn.Dead && !pawn.Downed && pawn.equipment?.Primary == mode.parent)
                {
                    int cooldown = verb.verbProps.AdjustedCooldownTicks(verb, pawn);
                    if (busy.ticksLeft < cooldown) pawn.stances.SetStance(new Stance_Cooldown(cooldown, focus, verb));
                }
            }
        }
    }

    [HarmonyPatch(typeof(Verb), "TryCastNextBurstShot")]
    internal static class ContinuousShot
    {
        static bool Prefix(Verb __instance, ref LocalTargetInfo ___currentTarget, ref int ___burstShotsLeft,
            out JobDriver_ContinuousFire __state)
        {
            __state = JobDriver_ContinuousFire.Owner(__instance);
            if (__state == null) return true;
            if (__state.Prepare(ref ___currentTarget, ref ___burstShotsLeft)) return true;
            // The next driver tick ends this job outside native warmup/shot code.
            __state.Disarm();
            return false;
        }

        static void Finalizer(JobDriver_ContinuousFire __state) => __state?.CompleteShot();
    }

    [HarmonyPatch(typeof(Verb), nameof(Verb.AimAngleOverride), MethodType.Getter)]
    internal static class ContinuousPose
    {
        static void Postfix(Verb __instance, ref float? __result)
        {
            var order = JobDriver_ContinuousFire.Owner(__instance);
            if (order != null) __result = order.Yaw;
        }
    }
}
