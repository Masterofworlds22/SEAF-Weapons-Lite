using System;
using System.Collections.Generic;
using RimWorld;
using RimWorld.Utility;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.Sound;

namespace SEAFHD2.CE
{
    public sealed class CompProperties_FlamethrowerEmitter : CompProperties
    {
        public CompProperties_FlamethrowerEmitter() { compClass = typeof(CompFlamethrowerEmitter); }
    }

    // Counts real native emissions for the Direct/Sweep transaction. Ordinary
    // vanilla ammunition is unlimited; this component owns no resource or reload.
    public sealed class CompFlamethrowerEmitter : ThingComp
    {
        private int nativeLaunches;
        public int NativeLaunchCount => nativeLaunches;
        public bool UnlimitedAmmunition => true;
        internal bool RegisterNativeEmission()
        {
            if (parent.Destroyed) return false;
            ++nativeLaunches; return true;
        }
        public override string CompInspectStringExtra() => "Ammunition: unlimited";
        public override void PostExposeData()
        {
            base.PostExposeData();
            // RC1's finite-fuel tag is intentionally ignored. ThingWithComps
            // reconstructs current definition components before loading their
            // scalar fields, so no old component instance is retained.
            Scribe_Values.Look(ref nativeLaunches, "seafVanillaFlameLaunches");
        }
    }

    // Keep the saved RC1 driver type resolvable. It now has no reload behavior.
    public sealed class JobDriver_ReloadFlameFuel : JobDriver_RetiredVanillaReload { }

    public sealed class CompProperties_FlamethrowerMode : CompProperties
    {
        public float halfSweepDegrees = 15f;
        public int stepsPerPass = 12;
        public CompProperties_FlamethrowerMode() { compClass = typeof(CompFlamethrowerMode); }
    }
    public sealed class CompFlamethrowerMode : ThingComp
    {
        private bool sweep;
        private int phase;
        internal float PendingOffset;
        public CompProperties_FlamethrowerMode Props => (CompProperties_FlamethrowerMode)props;
        public bool SweepEnabled => sweep;
        public int PhaseStep => phase;
        public float CurrentOffsetDegrees { get; private set; }
        public static float SweepOffsetForStep(int step, float halfSweepDegrees = 15f, int stepsPerPass = 12)
        {
            int pass = Math.Max(2, Math.Min(60, stepsPerPass));
            int p = ((step % (pass * 2)) + pass * 2) % (pass * 2);
            float amount = p < pass ? p / (float)(pass - 1) : (pass * 2 - 1 - p) / (float)(pass - 1);
            return Mathf.Lerp(-Mathf.Clamp(halfSweepDegrees, 0, 45), Mathf.Clamp(halfSweepDegrees, 0, 45), amount);
        }
        internal void Commit()
        {
            CurrentOffsetDegrees = PendingOffset;
            if (sweep) phase = (phase + 1) % (Math.Max(2, Math.Min(60, Props.stepsPerPass)) * 2);
        }
        internal void Clear() { phase = 0; PendingOffset = CurrentOffsetDegrees = 0; }
        public bool SetSweepEnabled(bool enabled)
        {
            Pawn pawn = (parent.ParentHolder as Pawn_EquipmentTracker)?.pawn;
            if (pawn?.IsColonistPlayerControlled != true || pawn.equipment?.Primary != parent) return false;
            if (sweep == enabled) return true;
            sweep = enabled;
            foreach (Verb verb in parent.GetComp<CompEquippable>().AllVerbs) verb.Reset();
            if (pawn.stances?.curStance is Stance_Warmup warmup && warmup.verb?.EquipmentSource == parent)
                pawn.stances.CancelBusyStanceSoft();
            Clear();
            return true;
        }
        public override IEnumerable<Gizmo> CompGetGizmosExtra()
        {
            Pawn pawn = (parent.ParentHolder as Pawn_EquipmentTracker)?.pawn;
            if (pawn?.IsColonistPlayerControlled != true || pawn.equipment?.Primary != parent) yield break;
            yield return new Command_Toggle
            {
                defaultLabel = sweep ? "Sweep" : "Direct", icon = parent.def.uiIcon ?? TexCommand.Attack,
                defaultDesc = "Direct concentrates the flame stream. Sweep distributes the same fuel emissions across a 30-degree arc. Changing mode ends the current burst.",
                isActive = () => sweep, toggleAction = () => SetSweepEnabled(!sweep)
            };
        }
        public override string CompInspectStringExtra() => sweep ? "Flame mode: Sweep" : "Flame mode: Direct";
        public override void Notify_Unequipped(Pawn pawn) { Clear(); base.Notify_Unequipped(pawn); }
        public override void PostExposeData()
        {
            base.PostExposeData(); Scribe_Values.Look(ref sweep, "SEAFHD2_flamethrowerSweep");
            if (Scribe.mode != LoadSaveMode.Inactive) Clear();
        }
    }

    public sealed class Verb_FlamethrowerVanilla : Verb_Shoot
    {
        private Pawn owner;
        private Job sessionJob;
        private JobDriver sessionDriver;
        private Map sourceMap;
        private IntVec3 sourceCell;
        private LocalTargetInfo center = LocalTargetInfo.Invalid;
        private CompFlamethrowerMode Mode => EquipmentSource?.TryGetComp<CompFlamethrowerMode>();
        private CompFlamethrowerEmitter Emitter => EquipmentSource?.TryGetComp<CompFlamethrowerEmitter>();
        private bool Valid => owner != null && owner.Spawned && !owner.Dead && !owner.Downed
            && sessionJob != null && sessionDriver != null && owner.CurJob == sessionJob && owner.jobs?.curDriver == sessionDriver
            && owner.Map == sourceMap && owner.Position == sourceCell && owner.pather?.Moving != true
            && owner.equipment?.Primary == EquipmentSource && center.IsValid && !center.ThingDestroyed
            && (!center.HasThing || center.Thing.Map == sourceMap) && currentTarget == center;
        internal bool OwnsSession(Pawn pawn) => pawn == owner && Valid;
        public override bool Available() => Emitter != null && Mode != null && base.Available();
        public override float? AimAngleOverride => Mode?.SweepEnabled == true && Bursting && Valid
            ? (center.Cell.ToVector3Shifted() - owner.DrawPos).AngleFlat() - Mode.CurrentOffsetDegrees : base.AimAngleOverride;
        public override bool TryStartCastOn(LocalTargetInfo target, LocalTargetInfo destination, bool surpriseAttack = false,
            bool canHitNonTargetPawns = true, bool preventFriendlyFire = false, bool nonInterruptingSelfCast = false)
        {
            Pawn pawn = CasterPawn;
            // Recasting from the same cell at the same target must not inherit a previous job's stream.
            if (owner != null && (owner != pawn || sessionJob != pawn?.CurJob || sessionDriver != pawn?.jobs?.curDriver))
                Reset();
            if (pawn?.Spawned != true || pawn.equipment?.Primary != EquipmentSource || !Available()
                || pawn.CurJob == null || pawn.jobs?.curDriver == null) return false;
            if (owner != pawn || sourceMap != pawn.Map || sourceCell != pawn.Position || center != target) Mode.Clear();
            owner = pawn; sourceMap = pawn.Map; sourceCell = pawn.Position; center = target;
            sessionJob = pawn.CurJob; sessionDriver = pawn.jobs.curDriver;
            bool started = base.TryStartCastOn(target, destination, surpriseAttack, canHitNonTargetPawns, preventFriendlyFire, nonInterruptingSelfCast);
            if (!started) Reset();
            return started;
        }
        public override void WarmupComplete() { if (Valid && Emitter != null) base.WarmupComplete(); else Reset(); }
        public override void BurstingTick() { if (Valid) base.BurstingTick(); else Reset(); }
        protected override bool TryCastShot()
        {
            if (!Valid || Emitter == null || Mode == null) return false;
            int count = Emitter.NativeLaunchCount;
            Mode.PendingOffset = Mode.SweepEnabled ? CompFlamethrowerMode.SweepOffsetForStep(Mode.PhaseStep, Mode.Props.halfSweepDegrees, Mode.Props.stepsPerPass) : 0;
            bool result;
            try { result = base.TryCastShot(); }
            finally { Mode.PendingOffset = 0; }
            return result && Emitter.NativeLaunchCount == count + 1;
        }
        public override void Reset()
        {
            EquipmentSource?.TryGetComp<CompFlamethrowerAudio>()?.Stop();
            Mode?.Clear(); owner = null; sourceMap = null; center = LocalTargetInfo.Invalid;
            sessionJob = null; sessionDriver = null;
            base.Reset();
        }
        public override void ExposeData()
        {
            if (Scribe.mode == LoadSaveMode.Saving)
            { EquipmentSource?.TryGetComp<CompFlamethrowerAudio>()?.Stop(false); Reset(); }
            base.ExposeData();
            if (Scribe.mode == LoadSaveMode.PostLoadInit) Reset();
        }
    }

    public sealed class FlameProjectileProperties : DefModExtension
    {
        public float safeDistance = 2f, maxRange = 14f, fireSize = .2f;
        public int refreshTicks = 30;
        public string fuelDefName = "Filth_Fuel";
    }

    /// <summary>Native Bullet owns collision and Flame damage. The ground path
    /// follows only traveled segments, with a shared bounded per-cell throttle.</summary>
    public sealed class Projectile_FlameVanilla : Bullet
    {
        private Vector3 previous;
        private bool launched, impacted;
        private readonly HashSet<IntVec3> visited = new HashSet<IntVec3>();
        private List<IntVec3> visitedSave;
        private static readonly FlameProjectileProperties Defaults = new FlameProjectileProperties();
        public FlameProjectileProperties Flame => def.GetModExtension<FlameProjectileProperties>() ?? Defaults;
        public Vector3 NativeOrigin => origin;
        public Thing Weapon => equipment;
        public override int UpdateRateTicks => 1;
        public override void Launch(Thing launcher, Vector3 origin, LocalTargetInfo usedTarget,
            LocalTargetInfo intendedTarget, ProjectileHitFlags hitFlags, bool preventFriendlyFire = false,
            Thing equipment = null, ThingDef targetCoverDef = null)
        {
            CompFlamethrowerEmitter emitter = equipment?.TryGetComp<CompFlamethrowerEmitter>();
            if (emitter == null) { Destroy(DestroyMode.Vanish); return; }
            base.Launch(launcher, origin, usedTarget, intendedTarget, hitFlags, preventFriendlyFire, equipment, targetCoverDef);
            CompFlamethrowerMode mode = equipment.TryGetComp<CompFlamethrowerMode>();
            Vector3 direction = (destination - origin).Yto0().normalized;
            direction = Quaternion.AngleAxis(-(mode?.PendingOffset ?? 0), Vector3.up) * direction;
            destination = origin.Yto0() + direction * Mathf.Clamp(Flame.maxRange, .1f, 14f);
            ticksToImpact = Math.Max(1, Mathf.CeilToInt(StartingTicksToImpact));
            lifetime = ticksToImpact;
            launched = true; previous = ExactPosition;
            emitter.RegisterNativeEmission(); mode?.Commit();
            (equipment as ThingWithComps)?.TryGetComp<CompFlamethrowerAudio>()?.Emission(launcher as Pawn);
            this.TryGetComp<CompFlamePlumePresentation>()?.Launched();
        }
        protected override void TickInterval(int delta)
        {
            base.TickInterval(delta);
            if (!Destroyed && launched) { PaintPath(); this.TryGetComp<CompFlamePlumePresentation>()?.Sample(); }
        }
        private void PaintPath()
        {
            if (!launched || !Spawned || impacted) return;
            Vector3 end = ExactPosition;
            if (!FlightPreviewDrawing.Finite(previous) || !FlightPreviewDrawing.Finite(end) || (end - previous).Yto0().sqrMagnitude > 16) return;
            FlameGroundMapComponent manager = Map.GetComponent<FlameGroundMapComponent>();
            foreach (IntVec3 cell in GenSight.BresenhamCellsBetween(previous.ToIntVec3(), end.ToIntVec3()))
            {
                if (!cell.InBounds(Map)) break;
                Thing wall = cell.GetEdifice(Map);
                if (wall != null && wall.def.Fillage == FillCategory.Full && (!(wall is Building_Door door) || !door.Open)) break;
                if (!visited.Add(cell) || visited.Count > 128) continue;
                float nearX = Math.Max(0, Math.Max(cell.x - origin.x, origin.x - cell.x - 1));
                float nearZ = Math.Max(0, Math.Max(cell.z - origin.z, origin.z - cell.z - 1));
                float farX = Math.Max(Math.Abs(cell.x - origin.x), Math.Abs(cell.x + 1 - origin.x));
                float farZ = Math.Max(Math.Abs(cell.z - origin.z), Math.Abs(cell.z + 1 - origin.z));
                float safe = Mathf.Clamp(Flame.safeDistance, 0, 14), range = Mathf.Clamp(Flame.maxRange, .1f, 14);
                if (nearX * nearX + nearZ * nearZ < safe * safe || farX * farX + farZ * farZ > range * range) continue;
                manager.Ignite(cell, Flame, launcher);
            }
            previous = end;
        }
        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            if (impacted || Destroyed) return;
            if (!blockedByShield) PaintPath();
            impacted = true;
            this.TryGetComp<CompFlamePlumePresentation>()?.Impact();
            base.Impact(hitThing, blockedByShield);
        }
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref previous, "seafFlamePrevious");
            Scribe_Values.Look(ref launched, "seafFlameLaunched");
            Scribe_Values.Look(ref impacted, "seafFlameImpacted");
            if (Scribe.mode == LoadSaveMode.Saving) visitedSave = new List<IntVec3>(visited);
            Scribe_Collections.Look(ref visitedSave, "seafFlameVisited", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            { visited.Clear(); if (visitedSave != null) foreach (IntVec3 cell in visitedSave) visited.Add(cell); visitedSave = null; }
        }
    }

    public sealed class FlameGroundMapComponent : MapComponent
    {
        private readonly Dictionary<IntVec3, int> next = new Dictionary<IntVec3, int>();
        private readonly List<IntVec3> expired = new List<IntVec3>();
        public int FuelDeposits { get; private set; }
        public int FiresStarted { get; private set; }
        public FlameGroundMapComponent(Map map) : base(map) { }
        public void Ignite(IntVec3 cell, FlameProjectileProperties props, Thing instigator)
        {
            int tick = Find.TickManager.TicksGame;
            if (next.TryGetValue(cell, out int after) && after > tick || next.Count >= 4096) return;
            next[cell] = tick + Mathf.Clamp(props.refreshTicks, 1, 600);
            foreach (Thing thing in cell.GetThingList(map)) if (thing is Fire || thing is LiquidFuel) return;
            ThingDef fuel = DefDatabase<ThingDef>.GetNamedSilentFail(props.fuelDefName);
            if (fuel == null || !typeof(LiquidFuel).IsAssignableFrom(fuel.thingClass)) return;
            if (!FilthMaker.TryMakeFilth(cell, map, fuel, 1, FilthSourceFlags.None, false)) return;
            ++FuelDeposits;
            if (FireUtility.TryStartFireIn(cell, map, Mathf.Clamp(props.fireSize, .1f, 1.75f), instigator)) ++FiresStarted;
        }
        public override void MapComponentTick()
        {
            if (Find.TickManager.TicksGame % 120 != 0) return;
            expired.Clear();
            foreach (KeyValuePair<IntVec3, int> pair in next) if (pair.Value <= Find.TickManager.TicksGame) expired.Add(pair.Key);
            foreach (IntVec3 cell in expired) next.Remove(cell);
        }
        public override void ExposeData() { if (Scribe.mode == LoadSaveMode.LoadingVars) next.Clear(); }
        public override void MapRemoved() { next.Clear(); expired.Clear(); base.MapRemoved(); }
    }

    public sealed class CompProperties_FlamethrowerAudio : CompProperties
    {
        public SoundDef startSound, sustainSound, stopSound;
        public int maxEmissionGapTicks = 5;
        public CompProperties_FlamethrowerAudio() { compClass = typeof(CompFlamethrowerAudio); }
    }
    public sealed class CompFlamethrowerAudio : ThingComp
    {
        private Pawn owner;
        private IntVec3 cell;
        private LocalTargetInfo target;
        private int lastEmission = -1;
        private Sustainer loop;
        private bool started;
        public CompProperties_FlamethrowerAudio Props => (CompProperties_FlamethrowerAudio)props;
        public bool HasSession => owner != null;
        public bool HasLiveAudio => loop != null && !loop.Ended;
        internal void Emission(Pawn pawn)
        {
            if (pawn?.Spawned != true || pawn.equipment?.Primary != parent) return;
            Verb verb = parent.TryGetComp<CompEquippable>()?.PrimaryVerb;
            if (!(verb is Verb_FlamethrowerVanilla flame) || !flame.OwnsSession(pawn)) return;
            if (owner != pawn || cell != pawn.Position || target != verb.CurrentTarget) Stop(false);
            owner = pawn; cell = pawn.Position; target = verb.CurrentTarget;
            lastEmission = Find.TickManager.TicksGame;
            pawn.Map.GetComponent<FlameAudioMapComponent>().Register(this);
        }
        internal bool UpdateAudio()
        {
            Verb verb = parent.TryGetComp<CompEquippable>()?.PrimaryVerb;
            if (parent.Destroyed || owner?.Spawned != true || owner.Dead || owner.Downed || owner.equipment?.Primary != parent
                || !(verb is Verb_FlamethrowerVanilla flame) || !flame.OwnsSession(owner)
                || owner.Position != cell || !verb.Bursting || verb.CurrentTarget != target
                || Find.TickManager.TicksGame - lastEmission > Mathf.Clamp(Props.maxEmissionGapTicks, 4, 12))
            { Stop(); return false; }
            if (Find.CurrentMap != owner.Map || Find.TickManager.Paused) { loop?.End(); loop = null; return true; }
            if (!started) { Props.startSound?.PlayOneShot(SoundInfo.InMap(owner)); started = true; }
            if (loop == null || loop.Ended) loop = Props.sustainSound?.TrySpawnSustainer(SoundInfo.InMap(owner, MaintenanceType.PerFrame));
            loop?.Maintain();
            return true;
        }
        public void Stop(bool playTail = true)
        {
            loop?.End(); loop = null;
            if (playTail && started && owner?.Spawned == true && Find.CurrentMap == owner.Map && !Find.TickManager.Paused)
                Props.stopSound?.PlayOneShot(SoundInfo.InMap(owner));
            owner = null; started = false; lastEmission = -1;
        }
        public override void Notify_Unequipped(Pawn pawn) { Stop(); base.Notify_Unequipped(pawn); }
        public override void PostDestroy(DestroyMode mode, Map previousMap) { Stop(false); base.PostDestroy(mode, previousMap); }
        public override void PostExposeData() { base.PostExposeData(); if (Scribe.mode != LoadSaveMode.Inactive) Stop(false); }
    }
    public sealed class FlameAudioMapComponent : MapComponent
    {
        private readonly List<CompFlamethrowerAudio> sessions = new List<CompFlamethrowerAudio>();
        public FlameAudioMapComponent(Map map) : base(map) { }
        public void Register(CompFlamethrowerAudio audio) { if (!sessions.Contains(audio)) sessions.Add(audio); }
        public override void MapComponentUpdate()
        { for (int i = sessions.Count - 1; i >= 0; --i) if (!sessions[i].UpdateAudio()) sessions.RemoveAt(i); }
        public override void MapRemoved() { foreach (CompFlamethrowerAudio audio in sessions) audio.Stop(false); sessions.Clear(); base.MapRemoved(); }
    }
}
