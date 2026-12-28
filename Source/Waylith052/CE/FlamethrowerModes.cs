using System;
using System.Collections.Generic;
using CombatExtended;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace SEAFHD2.CE
{
    public sealed class CompProperties_FlamethrowerMode : CompProperties
    {
        public float halfSweepDegrees = 15f;
        public int stepsPerPass = 12;
        public CompProperties_FlamethrowerMode() { compClass = typeof(CompFlamethrowerMode); }
    }

    /// <summary>One actual CE launch after its native fuel expenditure succeeded.
    /// Origin and Direction come from the projectile, not a second aiming trace.</summary>
    public readonly struct FlamethrowerEmission
    {
        public readonly ThingWithComps Weapon;
        public readonly Pawn Pawn;
        public readonly ProjectileCE Projectile;
        public readonly Vector3 Origin;
        public readonly Vector3 Direction;
        public readonly LocalTargetInfo Target;
        public readonly int Tick;
        public readonly int PhaseStep;
        public readonly float OffsetDegrees;
        public readonly bool Sweep;
        public FlamethrowerEmission(ThingWithComps weapon, Pawn pawn, ProjectileCE projectile,
            LocalTargetInfo target, int tick, int phaseStep, float offsetDegrees, bool sweep)
        {
            Weapon = weapon; Pawn = pawn; Projectile = projectile;
            Origin = projectile.ExactPosition;
            Direction = projectile.velocity.normalized;
            Target = target; Tick = tick; PhaseStep = phaseStep;
            OffsetDegrees = offsetDegrees; Sweep = sweep;
        }
    }

    /// <summary>Mode preference only. CE CompAmmoUser remains the sole fuel owner.
    /// Sweep phase and launch diagnostics are transient and never saved.</summary>
    public sealed class CompFlamethrowerMode : CompRangedGizmoGiver
    {
        private bool sweepEnabled;
        private Pawn contextPawn;
        private Map contextMap;
        private LocalTargetInfo contextTarget = LocalTargetInfo.Invalid;
        private IntVec3 contextCell = IntVec3.Invalid;
        public CompProperties_FlamethrowerMode Props => (CompProperties_FlamethrowerMode)props;
        public bool SweepEnabled => sweepEnabled;
        public float ArcDegrees => Mathf.Clamp(Props.halfSweepDegrees, 0, 45) * 2;
        public int CompletedEmissions { get; private set; }
        public int PhaseStep { get; private set; }
        public float CurrentOffsetDegrees { get; private set; }
        public int LastEmissionTick { get; private set; } = -1;
        public int UncommittedNativeEmissions { get; private set; }
        public string LastStopReason { get; private set; }
        public static event Action<FlamethrowerEmission> EmissionCommitted;

        public static float SweepOffsetForStep(int step, float halfSweepDegrees = 15f, int stepsPerPass = 12)
        {
            int pass = Math.Max(2, Math.Min(60, stepsPerPass));
            int phase = ((step % (pass * 2)) + pass * 2) % (pass * 2);
            float amount = phase < pass ? phase / (float)(pass - 1) : (pass * 2 - 1 - phase) / (float)(pass - 1);
            float half = Mathf.Clamp(halfSweepDegrees, 0, 45);
            return Mathf.Lerp(-half, half, amount);
        }

        internal void Bind(Pawn pawn, Map map, LocalTargetInfo target)
        {
            if (contextPawn != pawn || contextMap != map || contextTarget != target || contextCell != pawn.Position)
                ClearTransient("new-owner-or-target");
            contextPawn = pawn; contextMap = map; contextTarget = target; contextCell = pawn.Position;
        }
        internal bool Matches(Pawn pawn, Map map, LocalTargetInfo target) =>
            contextPawn == pawn && contextMap == map && contextTarget == target && contextCell == pawn.Position;
        internal void Commit(Pawn pawn, ProjectileCE projectile, LocalTargetInfo target, int phase, float offset, bool sweep)
        {
            ++CompletedEmissions;
            if (Matches(pawn, pawn.Map, target) && pawn.equipment?.Primary == parent)
            {
                CurrentOffsetDegrees = offset;
                LastEmissionTick = Find.TickManager.TicksGame;
                if (sweep) PhaseStep = (phase + 1) % (Math.Max(2, Math.Min(60, Props.stepsPerPass)) * 2);
            }
            EmissionCommitted?.Invoke(new FlamethrowerEmission(parent, pawn, projectile, target,
                Find.TickManager.TicksGame, phase, offset, sweep));
        }
        internal void NoteUncommittedNativeEmission() { ++UncommittedNativeEmissions; }
        public void ClearTransient(string reason)
        {
            contextPawn = null; contextMap = null; contextTarget = LocalTargetInfo.Invalid; contextCell = IntVec3.Invalid;
            PhaseStep = 0; CurrentOffsetDegrees = 0; LastEmissionTick = -1; LastStopReason = reason;
        }
        public bool SetSweepEnabled(bool enabled)
        {
            Pawn pawn = (parent.ParentHolder as Pawn_EquipmentTracker)?.pawn;
            if (pawn?.equipment?.Primary != parent || !pawn.IsColonistPlayerControlled) return false;
            if (sweepEnabled == enabled) return true;
            bool ownWarmup = pawn.stances?.curStance is Stance_Warmup warmup && warmup.verb?.EquipmentSource == parent;
            sweepEnabled = enabled;
            foreach (Verb verb in parent.GetComp<CompEquippable>().AllVerbs) verb.Reset();
            // A completed emission's native cooldown is never canceled by this control.
            if (ownWarmup) pawn.stances.CancelBusyStanceSoft();
            ClearTransient("mode-changed");
            return true;
        }
        public override IEnumerable<Gizmo> CompGetGizmosExtra()
        {
            Pawn pawn = (parent.ParentHolder as Pawn_EquipmentTracker)?.pawn;
            if (pawn?.IsColonistPlayerControlled != true || pawn.equipment?.Primary != parent) yield break;
            yield return new Command_Toggle
            {
                defaultLabel = sweepEnabled ? "Sweep" : "Direct",
                defaultDesc = $"Direct concentrates the stream at the aim point. Sweep moves it across a {ArcDegrees:0.#}-degree arc with the same fuel rate, spreading hits across the area. Checked: Sweep. Changing mode cancels the current burst.",
                icon = parent.def.uiIcon ?? TexCommand.Attack,
                Order = -100,
                isActive = () => SweepEnabled,
                toggleAction = () => SetSweepEnabled(!SweepEnabled)
            };
            yield return new Gizmo_FlamethrowerMode(this);
        }
        public override string CompInspectStringExtra() => sweepEnabled
            ? $"Flame mode: Sweep ({ArcDegrees:0.#}-degree arc); same fuel rate, dispersed hits."
            : "Flame mode: Direct; focused stream.";
        public override void Notify_Unequipped(Pawn pawn) { ClearTransient("unequipped"); base.Notify_Unequipped(pawn); }
        public override void Notify_Equipped(Pawn pawn) { ClearTransient("equipped"); base.Notify_Equipped(pawn); }
        public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish) { ClearTransient("despawned"); base.PostDeSpawn(map, mode); }
        public override void PostDestroy(DestroyMode mode, Map previousMap) { ClearTransient("destroyed"); base.PostDestroy(mode, previousMap); }
        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref sweepEnabled, "SEAFHD2_flamethrowerSweep");
            if (Scribe.mode == LoadSaveMode.Saving || Scribe.mode == LoadSaveMode.LoadingVars || Scribe.mode == LoadSaveMode.PostLoadInit)
                ClearTransient("save-or-load");
        }
    }

    public sealed class Gizmo_FlamethrowerMode : Gizmo
    {
        private readonly CompFlamethrowerMode mode;
        public Gizmo_FlamethrowerMode(CompFlamethrowerMode mode) { this.mode = mode; Order = -99; }
        public override float GetWidth(float maxWidth) => 165f;
        public override GizmoResult GizmoOnGUI(Vector2 topLeft, float maxWidth, GizmoRenderParms parms)
        {
            Rect rect = new Rect(topLeft.x, topLeft.y, GetWidth(maxWidth), 75f);
            Widgets.DrawWindowBackground(rect);
            Rect inner = rect.ContractedBy(6);
            GameFont previous = Text.Font; Text.Font = GameFont.Tiny;
            Widgets.Label(new Rect(inner.x, inner.y, inner.width, 20), mode.parent.LabelCap + " MODE");
            Widgets.Label(new Rect(inner.x, inner.y + 20, inner.width, 20), mode.SweepEnabled ? $"Sweep - {mode.ArcDegrees:0.#}-degree arc" : "Direct - focused stream");
            Widgets.Label(new Rect(inner.x, inner.y + 40, inner.width, 20), mode.SweepEnabled ? "Same fuel rate; dispersed hits" : "Same fuel rate; concentrated hits");
            Text.Font = previous;
            TooltipHandler.TipRegion(rect, mode.CompInspectStringExtra());
            return new GizmoResult(GizmoState.Clear);
        }
    }

    /// <summary>Native CE schedules, launches, collides and spends fuel. The only
    /// aiming change is a bounded yaw added after native ShiftTarget finalizes one shot.</summary>
    public sealed class Verb_FlamethrowerModesCE : Verb_ShootCE
    {
        private Pawn owner;
        private Job sessionJob;
        private JobDriver sessionDriver;
        private ThingWithComps weapon;
        private Map sourceMap;
        private IntVec3 sourceCell = IntVec3.Invalid;
        private LocalTargetInfo centerTarget = LocalTargetInfo.Invalid;
        private sealed class EmissionTransaction
        {
            public Pawn Pawn;
            public ThingWithComps Weapon;
            public LocalTargetInfo Target;
            public ProjectileCE Projectile;
            public int NativeLaunchCount;
            public float Offset;
        }
        private EmissionTransaction activeEmission;
        public bool EmissionInProgress => activeEmission != null;
        public CompFlamethrowerMode Mode => EquipmentSource?.TryGetComp<CompFlamethrowerMode>();
        public override float? AimAngleOverride
        {
            get
            {
                CompFlamethrowerMode mode = Mode;
                if (mode?.SweepEnabled == true && Bursting && mode.LastEmissionTick >= 0 && ContextValid())
                {
                    // Verified in the installed 1.6 renderer: this virtual property
                    // controls hand position and DrawEquipmentAiming before CE recoil.
                    // Native launch yaw +15 points an eastward shot northeast; the
                    // renderer's AngleFlat therefore changes from 90 to 75 (minus).
                    return Mathf.Repeat(AimAngle - mode.CurrentOffsetDegrees, 360f);
                }
                return base.AimAngleOverride;
            }
        }

        private bool ContextValid() => owner != null && !owner.Destroyed && !owner.Dead && !owner.Downed
            && owner.Spawned && owner.Map == sourceMap && owner.equipment?.Primary == weapon
            && sessionJob != null && sessionDriver != null && owner.CurJob == sessionJob && owner.jobs?.curDriver == sessionDriver
            && weapon == EquipmentSource && !weapon.Destroyed && owner.Position == sourceCell
            && owner.pather?.Moving != true && centerTarget.IsValid && !centerTarget.ThingDestroyed
            && currentTarget == centerTarget && (!centerTarget.HasThing || centerTarget.Thing.Map == sourceMap)
            && Mode?.Matches(owner, sourceMap, centerTarget) == true;
        public override bool TryStartCastOn(LocalTargetInfo target, LocalTargetInfo destination, bool surpriseAttack = false,
            bool canHitNonTargetPawns = true, bool preventFriendlyFire = false, bool nonInterruptingSelfCast = false)
        {
            Pawn pawn = CasterPawn;
            // A replacement job may recast at the same target before the next verb tick.
            if (owner != null && (owner != pawn || sessionJob != pawn?.CurJob || sessionDriver != pawn?.jobs?.curDriver))
                Abort("new-job-or-driver");
            if (pawn == null || !pawn.Spawned || pawn.equipment?.Primary != EquipmentSource || Mode == null
                || pawn.CurJob == null || pawn.jobs?.curDriver == null)
                return false;
            owner = pawn; weapon = EquipmentSource; sourceMap = pawn.Map; sourceCell = pawn.Position; centerTarget = target;
            sessionJob = pawn.CurJob; sessionDriver = pawn.jobs.curDriver;
            Mode.Bind(pawn, sourceMap, centerTarget);
            bool result = base.TryStartCastOn(target, destination, surpriseAttack, canHitNonTargetPawns, preventFriendlyFire, nonInterruptingSelfCast);
            if (!result) Reset();
            return result;
        }
        public override void WarmupComplete()
        {
            if (!ContextValid()) { Abort("invalid-warmup-context"); return; }
            base.WarmupComplete();
        }
        public override bool TryCastShot()
        {
            CompFlamethrowerMode mode = Mode;
            if (!ContextValid() || projectilePropsCE.pelletCount != 1)
            { Abort("invalid-shot-context"); return false; }
            int beforeShots = numShotsFired;
            int beforeFuel = CompAmmo?.CurMagCount ?? -1;
            int phase = mode.PhaseStep;
            bool sweep = mode.SweepEnabled;
            CompAmmoUser fuel = CompAmmo;
            var emission = new EmissionTransaction
            {
                Pawn = owner, Weapon = weapon, Target = centerTarget,
                Offset = sweep ? CompFlamethrowerMode.SweepOffsetForStep(phase, mode.Props.halfSweepDegrees, mode.Props.stepsPerPass) : 0
            };
            activeEmission = emission;
            bool result;
            try
            {
                // A native mid-burst retarget must not silently move the authored arc
                // to a second target. The current target remains the captured center.
                doRetarget = false;
                result = base.TryCastShot();
            }
            finally { activeEmission = null; }
            bool emitted = numShotsFired > beforeShots && emission.NativeLaunchCount == 1 && emission.Projectile != null;
            bool spent = fuel != null && fuel.HasMagazine && fuel.CurMagCount == beforeFuel - 1;
            if (result && emitted && spent)
                mode.Commit(emission.Pawn, emission.Projectile, emission.Target, phase, emission.Offset, sweep);
            else
            {
                if (emission.NativeLaunchCount > 0) mode.NoteUncommittedNativeEmission();
                Abort("native-shot-not-committed");
            }
            return result && emitted && spent;
        }
        public override void ShiftTarget(ShiftVecReport report, Vector3 v, out float targetHeight,
            bool calculateMechanicalOnly = false, bool isInstant = false)
        {
            base.ShiftTarget(report, v, out targetHeight, calculateMechanicalOnly, isInstant);
            if (activeEmission != null) shotRotation = (shotRotation + activeEmission.Offset) % 360;
        }
        protected override bool KeepBurstOnNoShootLine(bool suppressing, out ShootLine shootLine)
        {
            // Do not let CE's suppressive fallback replace the snapshotted target.
            // Actual launched flame packets still use native collision/ignition.
            shootLine = default;
            return false;
        }
        internal void CaptureNativeLaunch(ProjectileCE projectile)
        {
            if (activeEmission == null || projectile.equipment != activeEmission.Weapon || projectile.launcher != activeEmission.Pawn) return;
            ++activeEmission.NativeLaunchCount; activeEmission.Projectile = projectile;
        }
        private void Abort(string reason)
        {
            Pawn pawn = owner;
            bool ownWarmup = pawn?.stances?.curStance is Stance_Warmup warmup && warmup.verb == this;
            EquipmentSource?.TryGetComp<CompFlamethrowerAudio>()?.Stop(reason);
            Reset();
            if (ownWarmup) pawn.stances.CancelBusyStanceSoft();
            Mode?.ClearTransient(reason);
        }
        public override void VerbTickCE()
        {
            if (owner != null && !ContextValid()) { Abort("owner-job-movement-or-target"); return; }
            base.VerbTickCE();
            if (owner != null && !ContextValid()) Abort("owner-job-movement-or-target");
        }
        public override void Reset()
        {
            Mode?.ClearTransient("verb-reset");
            owner = null; weapon = null; sourceMap = null; sourceCell = IntVec3.Invalid; centerTarget = LocalTargetInfo.Invalid;
            sessionJob = null; sessionDriver = null;
            // Native CE can begin an empty-magazine reload inside OnCastSuccessful.
            // Its synchronous Reset must not erase the launch already being committed.
            // activeEmission belongs to TryCastShot's finally block, not the session.
            base.Reset();
        }
        public override void ExposeData()
        {
            if (Scribe.mode == LoadSaveMode.Saving) Reset();
            base.ExposeData();
            if (Scribe.mode == LoadSaveMode.PostLoadInit) Reset();
        }
    }

    [HarmonyPatch(typeof(ProjectileCE), nameof(ProjectileCE.Launch), new[] { typeof(Thing), typeof(Vector2), typeof(Thing) })]
    public static class FlamethrowerNativeLaunchCapture
    {
        public static void Postfix(ProjectileCE __instance)
        {
            var equipment = __instance.equipment as ThingWithComps;
            if (equipment?.TryGetComp<CompFlamethrowerMode>() == null) return;
            (equipment.TryGetComp<CompEquippable>()?.PrimaryVerb as Verb_FlamethrowerModesCE)?.CaptureNativeLaunch(__instance);
        }
    }
}
