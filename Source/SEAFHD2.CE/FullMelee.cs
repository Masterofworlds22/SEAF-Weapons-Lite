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
    public sealed class CompProperties_FullMelee : CompProperties
    {
        public float reachCells = 1.42f;
        public bool powered;
        public string style;
        public float controlBuildup;
        public PrimaryInjuryKind controlKind = PrimaryInjuryKind.Sharp;
        public float buildingDamageMultiplier = 1;
        public float treeWorkMultiplier = 1;
        public bool canCutPlants;
        public bool canDig;
        public float earthworkMultiplier = 1;
        public bool canPlantFlag;
        public bool breachingHammer;
        public ThingDef chargeDef;
        public int armTicks = 120;
        public int unloadTicks = 60;
        public DamageDef blastDamageDef;
        public int blastDamage = 80;
        public float blastAP = 32;
        public float blastRadius = 1.5f;
        public float blastArcDegrees = 120;
        public SoundDef motorSound;
        public SoundDef shutdownSound;
        public SoundDef holsterSound;
        public CompProperties_FullMelee() { compClass = typeof(CompFullMelee); }
        public override IEnumerable<string> ConfigErrors(ThingDef parentDef)
        {
            foreach (string error in base.ConfigErrors(parentDef)) yield return error;
            if (reachCells < 1.4f || reachCells > 2.1f) yield return "Full melee reach must remain inside the declared 1.42/2.1-cell contract.";
            if (parentDef.tools?.Count != 1 || parentDef.tools[0] is not ToolCE) yield return "Full melee requires exactly one native CE primary tool.";
            if (breachingHammer && (chargeDef == null || blastDamageDef == null)) yield return "Breaching hammer requires its physical charge and shaped-blast damage definition.";
        }
    }

    public sealed class CompFullMelee : CompRangedGizmoGiver
    {
        public FullMeleeState State = new FullMeleeState();
        private Pawn servicePawn;
        private string serviceJobId;
        private bool committing;
        private Sustainer motor;
        private readonly FullMeleeMotorSession motorSession = new FullMeleeMotorSession();
        private Pawn motorPawn;
        private Game motorGame;
        private Map motorMap;
        private float motorStartedRealTime;
        // Transient audio-only receipt for one real swing and its native recovery.
        // No job, stance, saved combat/resource state or visual eligibility owner.
        private Pawn motorCombatPawn;
        private Game motorCombatGame;
        private Map motorCombatMap;
        private ThingWithComps motorCombatWeapon;
        private Thing motorCombatTarget;
        private Verb_FullMeleeCE motorCombatVerb;
        private Job motorCombatJob;
        private int motorCombatJobId = -1;
        private IntVec3 motorCombatOrigin;
        private int motorCombatTick = -99999;
        private long motorCombatStrike;
        private bool motorCombatPending;
        private Stance_Cooldown motorCombatCooldown;
        private int lastActionTick = -99999;
        private int lastWorkPresentation = -99999;
        public CompProperties_FullMelee Props => (CompProperties_FullMelee)props;
        public Pawn Wielder => (parent.ParentHolder as Pawn_EquipmentTracker)?.pawn;
        public bool OwnedBy(Pawn pawn) => pawn != null && pawn.Spawned && !pawn.Dead && !pawn.Downed && pawn.equipment?.Primary == parent && !parent.Destroyed;
        // Read-only visual eligibility. No motor sound, job, damage or saved-state writes.
        public bool DefoliatorCutting
        {
            get
            {
                Pawn pawn = Wielder;
                return Props.style == "CQC_9" && Props.powered && Props.canCutPlants
                    && Scribe.mode == LoadSaveMode.Inactive && OwnedBy(pawn)
                    && pawn.CurJobDef == JobDefOf.CutPlant && pawn.pather?.Moving != true
                    && pawn.CurJob?.targetA.Thing is Plant plant && plant.Spawned && !plant.Destroyed
                    && plant.Map == pawn.Map && pawn.Position.AdjacentTo8WayOrInside(plant.Position);
            }
        }
        public bool DefoliatorPresentationActive
        {
            get
            {
                Pawn pawn = Wielder;
                if (Props.style != "CQC_9" || !Props.powered || Scribe.mode != LoadSaveMode.Inactive
                    || !OwnedBy(pawn)) return false;
                if (DefoliatorCutting) return true;
                int now = Find.TickManager?.TicksGame ?? -1;
                if (now < lastActionTick || now - lastActionTick > 18 || pawn.pather?.Moving == true) return false;
                if (pawn.CurJobDef != JobDefOf.AttackMelee && pawn.CurJobDef?.defName != "SEAFHD2_MeleeReachAttack") return false;
                Thing target = pawn.CurJob?.targetA.Thing;
                return target != null && !target.Destroyed && target.Spawned && target.Map == pawn.Map
                    && pawn.Position.AdjacentTo8WayOrInside(FullMeleeReach.ClosestTargetCell(pawn.Position, target));
            }
        }
        public bool IsServicing => State.ActiveToken != 0 || committing;
        public float InstalledChargeMass => State.ArmedCharge ? Props.chargeDef?.GetStatValueAbstract(StatDefOf.Mass) ?? 0 : 0;
        public float InstalledChargeBulk => State.ArmedCharge ? Props.chargeDef?.GetStatValueAbstract(CE_StatDefOf.Bulk) ?? 0 : 0;
        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref State.ArmedCharge, "seafMeleeArmedCharge");
            Scribe_Values.Look(ref State.UseCharge, "seafMeleeUseCharge");
            Scribe_Values.Look(ref State.Generation, "seafMeleeGeneration");
            Scribe_Values.Look(ref State.ActiveToken, "seafMeleeServiceToken");
            Scribe_Values.Look(ref State.ActiveAction, "seafMeleeServiceAction");
            Scribe_Values.Look(ref State.LastCommittedService, "seafMeleeLastService");
            Scribe_Values.Look(ref State.LastChargedStrike, "seafMeleeLastChargedStrike");
            Scribe_References.Look(ref servicePawn, "seafMeleeServicePawn");
            Scribe_Values.Look(ref serviceJobId, "seafMeleeServiceJob");
            if (Scribe.mode == LoadSaveMode.PostLoadInit) { committing = false; StopMotor(); }
        }
        public override void Notify_Unequipped(Pawn pawn)
        {
            State.Cancel(); servicePawn = null; serviceJobId = null; EndMotorSessionOnUnequip(pawn);
            base.Notify_Unequipped(pawn);
        }
        public void NotifyHolstered(Pawn pawn)
        {
            if (Scribe.mode != LoadSaveMode.Inactive || pawn?.Spawned != true || pawn.Dead || pawn.Downed
                || parent.Destroyed || parent.ParentHolder != pawn.inventory) return;
            Props.holsterSound?.PlayOneShot(new TargetInfo(pawn.Position, pawn.Map));
        }
        public override void PostDestroy(DestroyMode mode, Map previousMap)
        {
            StopMotor(); State.ArmedCharge = false; State.UseCharge = false; State.Cancel();
            base.PostDestroy(mode, previousMap);
        }
        private void Refresh(Pawn pawn)
        {
            StatDefOf.Mass.Worker.ClearCacheForThing(parent);
            CE_StatDefOf.Bulk.Worker.ClearCacheForThing(parent);
            pawn?.TryGetComp<CompInventory>()?.UpdateInventory();
        }
        private Thing CarriedCharge(Pawn pawn) => pawn?.inventory?.innerContainer.FirstOrDefault(thing => thing.def == Props.chargeDef && !thing.Destroyed && thing.stackCount > 0);
        private bool HasServiceJob(Pawn pawn, MeleeServiceAction action) =>
            (action == MeleeServiceAction.Arm || action == MeleeServiceAction.Unload) && pawn?.CurJob?.targetA.Thing == parent &&
            pawn.CurJobDef?.defName == (action == MeleeServiceAction.Arm ? "SEAFHD2_MeleeArm" : "SEAFHD2_MeleeUnload");
        public bool BeginService(Pawn pawn, MeleeServiceAction action, out long token)
        {
            token = 0;
            if (!OwnedBy(pawn) || committing || !Props.breachingHammer || !HasServiceJob(pawn, action) ||
                action == MeleeServiceAction.Arm && CarriedCharge(pawn) == null) return false;
            token = State.Begin(action);
            if (token == 0) return false;
            servicePawn = pawn; serviceJobId = pawn.CurJob?.GetUniqueLoadID();
            return true;
        }
        public bool CurrentService(Pawn pawn, long token, MeleeServiceAction action) => !committing && OwnedBy(pawn) &&
            HasServiceJob(pawn, action) && State.IsCurrent(token, action) && servicePawn == pawn && serviceJobId == pawn.CurJob?.GetUniqueLoadID();
        public bool CompleteService(Pawn pawn, long token, MeleeServiceAction action)
        {
            if (!CurrentService(pawn, token, action)) return false;
            Thing charge = action == MeleeServiceAction.Arm ? CarriedCharge(pawn) : null;
            if (action == MeleeServiceAction.Arm && charge == null || action == MeleeServiceAction.Unload && !State.ArmedCharge) return false;
            committing = true;
            Thing returned = null;
            try
            {
                if (action == MeleeServiceAction.Arm)
                {
                    Thing paid = charge.SplitOff(1);
                    if (paid == null) return false;
                    paid.Destroy(DestroyMode.Vanish);
                }
                else if (action == MeleeServiceAction.Unload)
                {
                    returned = ThingMaker.MakeThing(Props.chargeDef);
                    if (!pawn.inventory.innerContainer.TryAdd(returned, false))
                    { returned.Destroy(DestroyMode.Vanish); return false; }
                }
                bool success = State.CommitService(token, action);
                if (!success) throw new InvalidOperationException("Validated full-melee service token changed during its atomic resource commit.");
                servicePawn = null; serviceJobId = null;
                Refresh(pawn);
                return true;
            }
            finally { committing = false; }
        }
        public void CancelService(long token)
        {
            State.Cancel(token);
            if (State.ActiveToken == 0) { servicePawn = null; serviceJobId = null; }
        }
        private void StartService(Pawn pawn, bool unload)
        {
            if (!OwnedBy(pawn) || IsServicing || unload && !State.ArmedCharge || !unload && (State.ArmedCharge || CarriedCharge(pawn) == null)) return;
            pawn.jobs.TryTakeOrderedJob(JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed(unload ? "SEAFHD2_MeleeUnload" : "SEAFHD2_MeleeArm"), parent));
        }
        public void NotifySwing(Pawn pawn, Thing target)
        {
            lastActionTick = Find.TickManager.TicksGame;
            pawn?.Map?.GetComponent<FullMeleePresentationMapComponent>()?.RecordSwing(pawn, target, Props.style, false);
        }
        public void NotifyRealContact(Pawn pawn, Thing target, Map map, IntVec3 cell, long strikeSerial)
        {
            if (parent.Destroyed || map == null || !cell.InBounds(map)) return;
            lastActionTick = Find.TickManager.TicksGame;
            map.GetComponent<FullMeleePresentationMapComponent>().RecordSwing(pawn, target, Props.style, true, cell);
            if (!Props.breachingHammer || committing || !State.CommitChargedContact(strikeSerial)) return;
            // Clear the saved charge/receipt before explosion callbacks can re-enter.
            Refresh(pawn);
            Vector3 forward = (cell.ToVector3Shifted() - pawn.Position.ToVector3Shifted()).Yto0().normalized;
            Explosion_FullHammerCE.Emit(map, cell, forward, pawn, parent.def, Props);
        }
        private void ClearMotorCombat()
        {
            motorCombatPawn = null; motorCombatGame = null; motorCombatMap = null;
            motorCombatWeapon = null; motorCombatTarget = null; motorCombatVerb = null;
            motorCombatJob = null; motorCombatJobId = -1; motorCombatOrigin = IntVec3.Invalid;
            motorCombatTick = -99999; motorCombatStrike = 0; motorCombatPending = false;
            motorCombatCooldown = null;
        }
        internal long ObserveCombatSwing(Pawn pawn, Thing target, Verb_FullMeleeCE verb, long strike)
        {
            // Called only after the real NotifySwing, before the unchanged native
            // attempt. Its return bool describes hit/miss, not swing acceptance.
            if (Props.style != "CQC_9" || !Props.powered) return 0;
            try
            {
                int now = Find.TickManager?.TicksGame ?? -1;
                Job job = pawn?.CurJob;
                if (strike <= 0 || strike == motorCombatStrike || !MotorContext(pawn)
                    || Find.TickManager.Paused || IsServicing || Props.motorSound == null
                    || lastActionTick != now || !DefoliatorPresentationActive
                    || pawn.stances == null || pawn.stances.FullBodyBusy
                    || job == null || job.loadID < 0 || !ReferenceEquals(job.targetA.Thing, target)
                    || target == null || target.Destroyed || !target.Spawned || target.Map != pawn.Map
                    || verb == null || !ReferenceEquals(verb.EquipmentSource, parent)
                    || !ReferenceEquals(verb.CasterPawn, pawn) || !ReferenceEquals(verb.CurrentTarget.Thing, target)) return 0;
                ClearMotorCombat();
                motorCombatPawn = pawn; motorCombatGame = Current.Game; motorCombatMap = pawn.Map;
                motorCombatWeapon = parent; motorCombatTarget = target; motorCombatVerb = verb;
                motorCombatJob = job; motorCombatJobId = job.loadID; motorCombatOrigin = pawn.Position;
                motorCombatTick = now; motorCombatStrike = strike; motorCombatPending = true;
                UpdateMotorSession(pawn);
                return strike;
            }
            catch (Exception)
            {
                // Optional audio cannot prevent or change the real native attempt.
                try { StopMotor(); } catch (Exception) { ClearMotorCombat(); }
                return 0;
            }
        }
        internal void CompleteMotorCombatSwing(Verb_FullMeleeCE verb, long strike, bool returnedNormally)
        {
            if (strike <= 0 || strike != motorCombatStrike || !ReferenceEquals(verb, motorCombatVerb)) return;
            try
            {
                if (!returnedNormally || !motorCombatPending || !MotorContext(motorCombatPawn)
                    || !ReferenceEquals(motorCombatWeapon, parent) || Current.Game != motorCombatGame
                    || motorCombatPawn.Map != motorCombatMap)
                { StopMotor(); return; }
                // The original target may have died/despawned from this strike.
                // The captured identity remains, and only this verb's real native
                // cooldown can subsequently sustain the bounded recovery receipt.
                motorCombatPending = false;
            }
            catch (Exception)
            {
                try { StopMotor(); } catch (Exception) { ClearMotorCombat(); }
            }
        }
        private bool MotorCombatActive(Pawn pawn)
        {
            if (motorCombatStrike <= 0) return false;
            int now = Find.TickManager?.TicksGame ?? -1;
            if (!MotorContext(pawn) || !ReferenceEquals(pawn, motorCombatPawn)
                || !ReferenceEquals(parent, motorCombatWeapon) || Current.Game != motorCombatGame
                || pawn.Map != motorCombatMap || pawn.Position != motorCombatOrigin || pawn.pather?.Moving == true
                || now < motorCombatTick || now - motorCombatTick > 18
                || motorCombatVerb == null || !ReferenceEquals(motorCombatVerb.EquipmentSource, parent)
                || !ReferenceEquals(motorCombatVerb.CasterPawn, pawn))
            { ClearMotorCombat(); return false; }
            if (motorCombatPending)
            {
                bool sameCall = now == motorCombatTick && ReferenceEquals(pawn.CurJob, motorCombatJob)
                    && pawn.CurJob?.loadID == motorCombatJobId && ReferenceEquals(pawn.CurJob?.targetA.Thing, motorCombatTarget);
                if (!sameCall) ClearMotorCombat();
                return sameCall;
            }
            if (!(pawn.stances?.curStance is Stance_Cooldown cooldown) || cooldown.ticksLeft <= 0
                || !ReferenceEquals(cooldown.verb, motorCombatVerb)
                || !ReferenceEquals(cooldown.focusTarg.Thing, motorCombatTarget)
                || motorCombatCooldown != null && !ReferenceEquals(cooldown, motorCombatCooldown))
            { ClearMotorCombat(); return false; }
            motorCombatCooldown = cooldown;
            return true;
        }
        private bool StoredMotorContext(Pawn pawn) => Props.style == "CQC_9" && Props.powered
            && Scribe.mode == LoadSaveMode.Inactive && Current.ProgramState == ProgramState.Playing
            && UnityData.IsInMainThread && Current.Game != null && pawn != null && pawn == motorPawn
            && motorGame == Current.Game && motorMap != null && pawn.Map == motorMap && motorMap == Find.CurrentMap
            && pawn.Spawned && !pawn.Dead && !pawn.Downed && !parent.Destroyed;
        private bool MotorContext(Pawn pawn) => Props.style == "CQC_9" && Props.powered
            && Scribe.mode == LoadSaveMode.Inactive && Current.ProgramState == ProgramState.Playing
            && UnityData.IsInMainThread && Current.Game != null && OwnedBy(pawn) && pawn == Wielder
            && pawn.Map == Find.CurrentMap && (motorPawn == null || StoredMotorContext(pawn));
        private void EndMotorHandle()
        {
            if (motor != null && !motor.Ended) motor.End();
            motor = null;
        }
        public void StopMotor()
        {
            ClearMotorCombat();
            EndMotorHandle(); motorSession.Reset(); motorPawn = null; motorGame = null; motorMap = null;
        }
        private void SuspendMotor()
        {
            motorSession.Observe(true, true, false);
            EndMotorHandle();
        }
        private void PlayMotorShutdown(Pawn pawn)
            => Props.shutdownSound?.PlayOneShot(new TargetInfo(pawn.Position, pawn.Map));
        private void EndMotorSessionOnUnequip(Pawn pawn)
        {
            // The native callback may run after equipment ownership changes.
            // Only the exact stored prior live owner can claim this authored end.
            bool shutdown = StoredMotorContext(pawn) && !Find.TickManager.Paused && motorSession.Finish();
            StopMotor();
            if (shutdown) PlayMotorShutdown(pawn);
        }
        private void UpdateMotorVolume()
        {
            if (motor == null || motor.Ended) return;
            // Native Sample.Volume multiplies the current public SoundInfo factor.
            // Native sustainAttack uses sqrt and is deliberately left disabled.
            motor.info.volumeFactor = FullMeleeMotorSession.StartVolume(Time.realtimeSinceStartup - motorStartedRealTime);
        }
        public bool UpdateMotorFrame(Map ownerMap)
        {
            if (ownerMap != motorMap || !MotorContext(motorPawn)) { StopMotor(); return false; }
            if (Find.TickManager.Paused) { SuspendMotor(); return true; }
            UpdateMotorVolume();
            return motorSession.Active;
        }
        private void UpdateMotorSession(Pawn pawn)
        {
            if (!MotorContext(pawn)) { StopMotor(); return; }
            if (Find.TickManager.Paused) { SuspendMotor(); return; }
            bool combatActive = MotorCombatActive(pawn);
            bool active = DefoliatorPresentationActive || combatActive;
            bool shutdown = motorSession.Observe(true, false, active);
            if (active && Props.motorSound != null)
            {
                motorPawn = pawn; motorGame = Current.Game; motorMap = pawn.Map;
                if (motor == null || motor.Ended)
                {
                    SoundInfo info = SoundInfo.InMap(pawn, MaintenanceType.PerTick);
                    info.volumeFactor = 0;
                    motor = Props.motorSound.TrySpawnSustainer(info);
                    motorStartedRealTime = Time.realtimeSinceStartup;
                    if (motor != null && !motor.Ended) motorSession.MarkStarted();
                }
                UpdateMotorVolume(); motor?.Maintain();
                pawn.Map.GetComponent<FullMeleePresentationMapComponent>().TrackMotor(this);
            }
            else EndMotorHandle();
            if (shutdown) PlayMotorShutdown(pawn);
        }
        public void PresentationTick(Pawn pawn)
        {
            // Preserve the preexisting work/contact observation path for every
            // tool. Only the optional CQC9 audio owner uses its narrow context.
            if (!OwnedBy(pawn) || Find.TickManager.Paused) { UpdateMotorSession(pawn); return; }
            bool cutting = Props.canCutPlants && pawn.CurJobDef == JobDefOf.CutPlant &&
                pawn.CurJob?.targetA.Thing is Plant plant && !plant.Destroyed &&
                pawn.Position.AdjacentTo8WayOrInside(plant.Position) && pawn.pather?.Moving != true;
            UpdateMotorSession(pawn);
            if (cutting && Find.TickManager.TicksGame - lastWorkPresentation >= 12)
            {
                lastWorkPresentation = Find.TickManager.TicksGame;
                pawn.Map.GetComponent<FullMeleePresentationMapComponent>().RecordSwing(pawn, pawn.CurJob.targetA.Thing, Props.style, true);
            }
        }
        private Command_Action Action(string label, string description, Action action) => new FullMeleeAction
            { defaultLabel = label, defaultDesc = description, icon = TexCommand.Attack, action = action };
        public IEnumerable<Gizmo> Controls()
        {
            Pawn pawn = Wielder;
            if (!OwnedBy(pawn) || !pawn.IsColonistPlayerControlled) yield break;
            if (Props.reachCells > 1.5f)
                yield return Action("Reach attack", "Approach and attack through the native CE melee verb at up to " + Props.reachCells + " cells. Walls and intervening actors block the reach segment.",
                    () => Find.Targeter.BeginTargeting(new TargetingParameters { canTargetPawns = true, canTargetBuildings = true, canTargetLocations = false },
                        target => pawn.jobs.TryTakeOrderedJob(JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed("SEAFHD2_MeleeReachAttack"), target, parent))));
            if (Props.canCutPlants)
                yield return Action("Cut plant with tool", "Use the native CutPlant job and normal yields. The equipped tool multiplies actual cutting work by " + Props.treeWorkMultiplier + ".",
                    () => Find.Targeter.BeginTargeting(new TargetingParameters { canTargetPlants = true, canTargetLocations = false },
                        target => { if (target.Thing is Plant) pawn.jobs.TryTakeOrderedJob(JobMaker.MakeJob(JobDefOf.CutPlant, target)); }));
            if (Props.canDig)
            {
                yield return Action("Dig breastwork", "Mining 2 required. Dig one low-cover breastwork in clear soil, rich soil, gravel or sand. No terrain mutation or resource yield. At most 128 per map.",
                    () => SelectEarthwork(pawn, 0));
                yield return Action("Remove breastwork", "Remove one adjacent-work breastwork without resources or refunds.", () => SelectEarthwork(pawn, 1));
                yield return Action("Repair breastwork", "Repair one breastwork through adjacent shovel work. No automatic repair pulse.", () => SelectEarthwork(pawn, 2));
            }
            if (Props.canPlantFlag)
                yield return Action("Plant flag", "Plant this original quality/condition item in a clear tile. It grants no aura. Recovering returns the same item once; destruction loses it.",
                    () => Find.Targeter.BeginTargeting(new TargetingParameters { canTargetLocations = true, canTargetPawns = false, canTargetBuildings = false },
                        target => { if (FullMeleeWork.ClearPlacement(target.Cell, pawn.Map)) pawn.jobs.TryTakeOrderedJob(JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed("SEAFHD2_MeleePlantFlag"), target.Cell, parent)); }));
            if (Props.breachingHammer)
            {
                yield return Action("Arm charge", "Load one carried physical hammer charge in two seconds. Interrupted work consumes nothing; CE ammo-off still requires the item.", () => StartService(pawn, false));
                if (State.ArmedCharge)
                {
                    yield return new FullMeleeToggle
                    {
                        defaultLabel = "Use charged strike", defaultDesc = "Enable the paid head charge for the next real contact. Misses, dodges and parries retain it. Forward blast can hit allies.",
                        icon = TexCommand.Attack, isActive = () => State.UseCharge, toggleAction = () => State.UseCharge = !State.UseCharge
                    };
                    yield return Action("Unload charge", "Safely return this exact paid charge after one second. Interruption grants nothing.", () => StartService(pawn, true));
                    if (State.UseCharge)
                        yield return Action("Strike ground", "Strike a clear adjacent ground tile with the armed head. One physical contact emits one forward shaped charge; terrain itself yields no resources.",
                            () => Find.Targeter.BeginTargeting(new TargetingParameters { canTargetLocations = true, canTargetPawns = false, canTargetBuildings = false }, target =>
                            { if (pawn.Position.AdjacentTo8WayOrInside(target.Cell) && target.Cell != pawn.Position && target.Cell.Standable(pawn.Map))
                                pawn.jobs.TryTakeOrderedJob(JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed("SEAFHD2_MeleeGroundStrike"), target.Cell, parent)); }));
                }
            }
        }
        private void SelectEarthwork(Pawn pawn, int operation)
        {
            Find.Targeter.BeginTargeting(new TargetingParameters { canTargetLocations = true, canTargetBuildings = true, canTargetPawns = false }, target =>
            {
                if (!FullMeleeWork.ValidEarthwork(pawn, this, target.Cell, operation)) return;
                Job work = JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed("SEAFHD2_MeleeEarthwork"), target.Cell, parent);
                work.count = operation; pawn.jobs.TryTakeOrderedJob(work);
            });
        }
        public override IEnumerable<Gizmo> CompGetGizmosExtra()
        {
            foreach (Gizmo original in base.CompGetGizmosExtra()) yield return original;
            foreach (Gizmo control in Controls()) yield return control;
        }
        public override string CompInspectStringExtra() => Props.breachingHammer
            ? "Head charge: " + (State.ArmedCharge ? State.UseCharge ? "armed, enabled" : "loaded, safe" : "unloaded")
            : Props.reachCells > 1.5f ? "Melee reach: " + Props.reachCells + " cells" : null;
    }

    public sealed class FullMeleeAction : Command_Action { }
    public sealed class FullMeleeToggle : Command_Toggle { }

    public static class FullMeleeReach
    {
        public static IntVec3 ClosestTargetCell(IntVec3 origin, Thing target) => target.OccupiedRect().OrderBy(cell => cell.DistanceToSquared(origin)).First();
        public static bool Clear(Pawn pawn, IntVec3 from, Thing target, float reach)
        {
            if (pawn == null || !pawn.Spawned || target == null || target.Destroyed || !target.Spawned || target.Map != pawn.Map) return false;
            IntVec3 end = ClosestTargetCell(from, target);
            if (!FullMeleeGeometry.CanReach(from.DistanceTo(end), reach)) return false;
            CellRect targetRect = target.OccupiedRect();
            return GenSight.LineOfSight(from, end, pawn.Map, CellRect.SingleCell(from), targetRect,
                cell => cell == from || targetRect.Contains(cell) || !cell.GetThingList(pawn.Map).Any(thing => thing is Pawn && thing != pawn && thing != target));
        }
        public static Verb_FullMeleeCE VerbFor(Pawn pawn, ThingWithComps weapon, Thing target) => pawn?.meleeVerbs?
            .GetUpdatedAvailableVerbsList(false).Select(entry => entry.verb).OfType<Verb_FullMeleeCE>()
            .FirstOrDefault(verb => verb.EquipmentSource == weapon && verb.IsUsableOn(target));
    }

    public sealed class Verb_FullMeleeCE : Verb_MeleeAttackCE
    {
        private long strikeSerial;
        private bool striking;
        private CompFullMelee Melee => EquipmentSource?.TryGetComp<CompFullMelee>();
        public override bool CanHitTargetFrom(IntVec3 root, LocalTargetInfo target) => Melee != null &&
            FullMeleeReach.Clear(CasterPawn, root, target.Thing, Melee.Props.reachCells);
        public override bool IsUsableOn(Thing target) => Melee != null && !Melee.IsServicing && base.IsUsableOn(target);
        public override void OrderForceTarget(LocalTargetInfo target)
        {
            if (Melee?.Props.reachCells > 1.5f && CasterPawn != null && target.HasThing)
                CasterPawn.jobs.TryTakeOrderedJob(JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed("SEAFHD2_MeleeReachAttack"), target, EquipmentSource));
            else base.OrderForceTarget(target);
        }
        public override bool TryCastShot()
        {
            if (Melee == null || !Melee.OwnedBy(CasterPawn) || Melee.IsServicing ||
                !FullMeleeReach.Clear(CasterPawn, CasterPawn.Position, currentTarget.Thing, Melee.Props.reachCells)) return false;
            strikeSerial = FullControl.NextSerial(); striking = true;
            FullControl.OpenEvent(strikeSerial);
            Melee.NotifySwing(CasterPawn, currentTarget.Thing);
            CompFullMelee motorOwner = Melee;
            long motorStrike = motorOwner.ObserveCombatSwing(CasterPawn, currentTarget.Thing, this, strikeSerial);
            bool motorReturned = false;
            try
            {
                bool result = base.TryCastShot();
                motorReturned = true;
                return result;
            }
            finally
            {
                try { motorOwner.CompleteMotorCombatSwing(this, motorStrike, motorReturned); }
                finally { FullControl.CompleteEvent(strikeSerial); striking = false; }
            }
        }
        protected override IEnumerable<DamageInfo> DamageInfosToApply(LocalTargetInfo target, bool critical = false)
        {
            bool primary = true;
            foreach (DamageInfo original in base.DamageInfosToApply(target, critical))
            {
                DamageInfo packet = original;
                if (packet.Def == DamageDefOf.Stun && target.Thing is Pawn pawn)
                {
                    FullControl.ApplyNativeStunDamage(pawn, packet, strikeSerial);
                    continue;
                }
                if (primary && target.Thing is Building && Melee != null && Melee.Props.buildingDamageMultiplier != 1)
                    packet.SetAmount(packet.Amount * Melee.Props.buildingDamageMultiplier);
                primary = false;
                yield return packet;
            }
        }
        public override DamageWorker.DamageResult ApplyMeleeDamageToTarget(LocalTargetInfo target)
        {
            CompFullMelee melee = Melee;
            if (melee == null || !melee.OwnedBy(CasterPawn) || target.Thing == null)
                return new DamageWorker.DamageResult();
            if (!striking) strikeSerial = FullControl.NextSerial();
            Map map = target.Thing.Map;
            IntVec3 contact = FullMeleeReach.ClosestTargetCell(CasterPawn.Position, target.Thing);
            using (FullControl.BeginPrimaryObservation(target.Thing, verbProps.meleeDamageDef, EquipmentSource.def,
                strikeSerial, CasterPawn, melee.Props.controlBuildup, melee.Props.controlBuildup, 1, melee.Props.controlKind))
            {
                DamageWorker.DamageResult result = base.ApplyMeleeDamageToTarget(target);
                // This native method is reached only for a real un-parried hit,
                // even when armor fully stops injury. Miss/parry keeps the charge.
                melee.NotifyRealContact(CasterPawn, target.Thing, map, contact, strikeSerial);
                return result;
            }
        }
    }

    public sealed class JobDriver_FullReachMelee : JobDriver
    {
        private int lastPathAttempt = -99999;
        private CompFullMelee Melee => job.targetB.Thing?.TryGetComp<CompFullMelee>();
        public override bool TryMakePreToilReservations(bool errorOnFailed) => true;
        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedOrNull(TargetIndex.A);
            this.FailOn(() => Melee == null || !Melee.OwnedBy(pawn) || job.targetA.Thing is Pawn victim && victim.Dead);
            Toil fight = ToilMaker.MakeToil("SEAFHD2_ReachMelee");
            fight.defaultCompleteMode = ToilCompleteMode.Never;
            fight.tickAction = () =>
            {
                Thing target = job.targetA.Thing;
                if (FullMeleeReach.Clear(pawn, pawn.Position, target, Melee.Props.reachCells))
                {
                    pawn.pather.StopDead(); pawn.rotationTracker.FaceTarget(job.targetA);
                    if (pawn.stances.FullBodyBusy) return;
                    Verb_FullMeleeCE verb = FullMeleeReach.VerbFor(pawn, Melee.parent, target);
                    if (verb == null) { EndJobWith(JobCondition.Incompletable); return; }
                    verb.TryStartCastOn(job.targetA, job.targetA);
                    return;
                }
                if (Find.TickManager.TicksGame - lastPathAttempt < 30 && pawn.pather.Moving) return;
                lastPathAttempt = Find.TickManager.TicksGame;
                IntVec3 spot = GenRadial.RadialCellsAround(target.Position, Melee.Props.reachCells + 1, true)
                    .Where(cell => cell.InBounds(pawn.Map) && cell.Standable(pawn.Map) && !cell.GetThingList(pawn.Map).OfType<Pawn>().Any(other => other != pawn) &&
                        FullMeleeReach.Clear(pawn, cell, target, Melee.Props.reachCells) && pawn.CanReach(cell, PathEndMode.OnCell, Danger.Deadly))
                    .OrderBy(cell => cell.DistanceToSquared(pawn.Position)).ThenBy(cell => cell.x).ThenBy(cell => cell.z).DefaultIfEmpty(IntVec3.Invalid).First();
                if (!spot.IsValid) { EndJobWith(JobCondition.Incompletable); return; }
                pawn.pather.StartPath(spot, PathEndMode.OnCell);
            };
            yield return fight;
        }
    }

    public static class FullMeleeWork
    {
        private static readonly HashSet<string> naturalGround = new HashSet<string> { "Soil", "SoilRich", "Gravel", "Sand" };
        public static bool ClearPlacement(IntVec3 cell, Map map) => cell.InBounds(map) && cell.Standable(map) &&
            !cell.GetThingList(map).Any(thing => thing is Building || thing is Blueprint || thing is Pawn || thing is Plant || thing.def.category == ThingCategory.Item);
        public static bool ValidEarthwork(Pawn pawn, CompFullMelee tool, IntVec3 cell, int operation)
        {
            if (tool == null || !tool.Props.canDig || !tool.OwnedBy(pawn) || !cell.InBounds(pawn.Map) ||
                pawn.skills?.GetSkill(SkillDefOf.Mining).TotallyDisabled != false || pawn.skills.GetSkill(SkillDefOf.Mining).Level < 2) return false;
            ThingDef definition = DefDatabase<ThingDef>.GetNamed("SEAFHD2_EarthenBreastwork");
            Thing existing = cell.GetThingList(pawn.Map).FirstOrDefault(thing => thing.def == definition);
            if (operation == 1 || operation == 2) return existing != null && !existing.Destroyed &&
                (existing.Faction == null || existing.Faction == pawn.Faction) && (operation != 2 || existing.HitPoints < existing.MaxHitPoints);
            if (operation != 0 || !ClearPlacement(cell, pawn.Map) || !naturalGround.Contains(cell.GetTerrain(pawn.Map).defName)) return false;
            return pawn.Map.listerThings.ThingsOfDef(definition).Count < 128;
        }
        public static bool Adjacent(Pawn pawn, IntVec3 cell) => pawn != null && pawn.Spawned && pawn.Position != cell && pawn.Position.AdjacentTo8WayOrInside(cell);
    }

    public sealed class Building_FullPlantedFlag : Building, IThingHolder
    {
        private ThingOwner<Thing> contents;
        public ThingOwner Contents => contents;
        public ThingWithComps Original => contents?.FirstOrDefault() as ThingWithComps;
        public Building_FullPlantedFlag() { contents = new ThingOwner<Thing>(this); }
        public ThingOwner GetDirectlyHeldThings() => contents;
        public void GetChildHolders(List<IThingHolder> outChildren) => ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, contents);
        public bool AcceptOriginal(ThingWithComps flag) => flag != null && contents.Count == 0 && contents.TryAdd(flag, false);
        public override void ExposeData() { base.ExposeData(); Scribe_Deep.Look(ref contents, "originalFlag", this); }
        public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
        {
            contents.ClearAndDestroyContents();
            base.Destroy(mode);
        }
        public override IEnumerable<FloatMenuOption> GetFloatMenuOptions(Pawn pawn)
        {
            foreach (FloatMenuOption option in base.GetFloatMenuOptions(pawn)) yield return option;
            if (Original == null || pawn.Faction != Faction || !pawn.CanReach(this, PathEndMode.Touch, Danger.Deadly)) yield break;
            yield return new FloatMenuOption("Recover One True Flag", () => pawn.jobs.TryTakeOrderedJob(
                JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed("SEAFHD2_MeleeRecoverFlag"), this, Original)));
        }
        public override string GetInspectString() => base.GetInspectString() + (Original == null ? "\nOriginal flag missing" : "\nOriginal: " + Original.LabelCap + ", " + Original.HitPoints + "/" + Original.MaxHitPoints + " HP");
    }

    public sealed class JobDriver_FullFlagWork : JobDriver
    {
        private int workTicks;
        private bool committed;
        private ThingWithComps original;
        private bool Recover => job.def.defName == "SEAFHD2_MeleeRecoverFlag";
        public override bool TryMakePreToilReservations(bool errorOnFailed) => pawn.Reserve(job.targetA, job, 1, -1, null, errorOnFailed);
        public override void ExposeData()
        {
            base.ExposeData(); Scribe_Values.Look(ref workTicks, "flagWorkTicks"); Scribe_Values.Look(ref committed, "flagCommitted");
            Scribe_References.Look(ref original, "flagOriginal");
        }
        private bool Valid()
        {
            if (committed || pawn.Dead || pawn.Downed || !pawn.Spawned || !FullMeleeWork.Adjacent(pawn, job.targetA.Cell)) return false;
            if (Recover)
                return job.targetA.Thing is Building_FullPlantedFlag flag && !flag.Destroyed && flag.Spawned && flag.Map == pawn.Map &&
                    flag.Faction == pawn.Faction && flag.Original != null && (original == null || flag.Original == original);
            CompFullMelee comp = job.targetB.Thing?.TryGetComp<CompFullMelee>();
            return comp?.Props.canPlantFlag == true && comp.OwnedBy(pawn) && FullMeleeWork.ClearPlacement(job.targetA.Cell, pawn.Map);
        }
        protected override IEnumerable<Toil> MakeNewToils()
        {
            yield return Toils_Goto.GotoCell(TargetIndex.A, PathEndMode.Touch);
            Toil work = ToilMaker.MakeToil("SEAFHD2_OriginalFlagTransfer"); work.defaultCompleteMode = ToilCompleteMode.Never;
            work.tickAction = () =>
            {
                if (!Valid()) { EndJobWith(JobCondition.Incompletable); return; }
                pawn.rotationTracker.FaceTarget(job.targetA);
                if (++workTicks < 90) return;
                if (!Valid()) { EndJobWith(JobCondition.Incompletable); return; }
                committed = true;
                if (Recover)
                {
                    var flag = (Building_FullPlantedFlag)job.targetA.Thing;
                    original = flag.Original;
                    flag.Contents.Remove(original);
                    if (pawn.equipment.Primary == null) pawn.equipment.AddEquipment(original);
                    else if (!pawn.inventory.innerContainer.TryAdd(original, false))
                    {
                        flag.AcceptOriginal(original);
                        EndJobWith(JobCondition.Incompletable); return;
                    }
                    flag.Destroy(DestroyMode.Vanish);
                }
                else
                {
                    original = pawn.equipment.Primary;
                    var flag = (Building_FullPlantedFlag)ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed("SEAFHD2_PlantedOneTrueFlag"));
                    flag.SetFaction(pawn.Faction);
                    pawn.equipment.Remove(original);
                    if (!flag.AcceptOriginal(original))
                    { pawn.equipment.AddEquipment(original); flag.Destroy(DestroyMode.Vanish); EndJobWith(JobCondition.Incompletable); return; }
                    GenSpawn.Spawn(flag, job.targetA.Cell, pawn.Map);
                }
                pawn.TryGetComp<CompInventory>()?.UpdateInventory();
                ReadyForNextToil();
            };
            work.WithProgressBar(TargetIndex.A, () => Math.Min(1, workTicks / 90f));
            yield return work;
        }
    }

    /// <summary>
    /// Native CE blast ownership with an actual forward-cell mask. The pinned CE
    /// explosion getter ignores overrideCells/affectedAngle, so a real subclass
    /// narrows its native sight-qualified cells instead of relying on those fields.
    /// </summary>
    public sealed class Explosion_FullHammerCE : ExplosionCE
    {
        private Vector3 forward;
        private float coneDegrees = 120;
        public override IEnumerable<IntVec3> ExplosionCellsToHit => base.ExplosionCellsToHit.Where(cell =>
            FullMeleeGeometry.InForwardCone(cell.x - Position.x, cell.z - Position.z, forward.x, forward.z, coneDegrees));
        public override void ExposeData()
        { base.ExposeData(); Scribe_Values.Look(ref forward, "hammerForward"); Scribe_Values.Look(ref coneDegrees, "hammerCone", 120); }
        public static void Emit(Map map, IntVec3 cell, Vector3 direction, Pawn source, ThingDef weapon, CompProperties_FullMelee props)
        {
            if (map == null || !cell.InBounds(map) || direction.sqrMagnitude < 1e-8f) return;
            var explosion = (Explosion_FullHammerCE)GenSpawn.Spawn(DefDatabase<ThingDef>.GetNamed("SEAFHD2_HammerConeExplosion"), cell, map);
            explosion.forward = direction.normalized; explosion.coneDegrees = props.blastArcDegrees;
            explosion.radius = props.blastRadius; explosion.damType = props.blastDamageDef;
            explosion.damAmount = props.blastDamage; explosion.armorPenetration = props.blastAP;
            explosion.instigator = source; explosion.weapon = weapon; explosion.damageFalloff = true;
            explosion.doVisualEffects = false; explosion.doSoundEffects = true; explosion.screenShakeFactor = .05f;
            explosion.applyDamageToExplosionCellsNeighbors = false; explosion.propagationSpeed = 1;
            explosion.FalloffCurve = new SimpleCurve { new CurvePoint(0, 1), new CurvePoint(props.blastRadius, .2f) };
            map.GetComponent<FullMeleePresentationMapComponent>().RecordBlast(cell, direction, explosion.ExplosionCellsToHit.ToList(), props.blastRadius);
            explosion.StartExplosionCE(props.blastDamageDef.soundExplosion, null);
        }
    }

    public sealed class FullMeleeCue
    {
        public int SourceId;
        public Vector3 Origin, Contact;
        public string Style;
        public int Tick;
        public bool Hit;
    }
    public sealed class FullMeleeBlastCue
    {
        public IntVec3 Center;
        public Vector3 Forward;
        public List<IntVec3> Cells;
        public int Tick;
    }
    /// <summary>Bounded final flat contact effects; rendering never adds damage, resources or randomness.</summary>
    public sealed class FullMeleePresentationMapComponent : MapComponent, IDisposable
    {
        private readonly List<FullMeleeCue> contacts = new List<FullMeleeCue>();
        private readonly List<FullMeleeBlastCue> blasts = new List<FullMeleeBlastCue>();
        private readonly HashSet<CompFullMelee> motors = new HashSet<CompFullMelee>();
        public FullMeleePresentationMapComponent(Map map) : base(map) { }
        public void TrackMotor(CompFullMelee melee) { motors.Add(melee); }
        public void RecordSwing(Pawn source, Thing target, string style, bool hit, IntVec3? cell = null)
        {
            if (source == null || !source.Spawned || source.Map != map) return;
            int tick = Find.TickManager.TicksGame;
            Vector3 position = cell?.ToVector3Shifted() ?? target?.DrawPos ?? source.DrawPos;
            FullMeleeCue existing = contacts.LastOrDefault(record => record.SourceId == source.thingIDNumber && record.Tick == tick && record.Style == style);
            if (existing != null) { existing.Hit |= hit; existing.Contact = position; return; }
            if (contacts.Count >= 64) contacts.RemoveAt(0);
            contacts.Add(new FullMeleeCue { SourceId = source.thingIDNumber, Origin = source.DrawPos, Contact = position, Style = style, Tick = tick, Hit = hit });
        }
        public void RecordWork(Pawn source, IntVec3 target) => RecordSwing(source, null, "earthwork", true, target);
        public void RecordBlast(IntVec3 center, Vector3 forward, List<IntVec3> cells, float radius)
        {
            if (blasts.Count >= 16) blasts.RemoveAt(0);
            blasts.Add(new FullMeleeBlastCue { Center = center, Forward = forward, Cells = cells, Tick = Find.TickManager.TicksGame });
        }
        public override void MapComponentTick()
        {
            int tick = Find.TickManager.TicksGame;
            contacts.RemoveAll(record => tick - record.Tick >= 12);
            blasts.RemoveAll(record => tick - record.Tick >= 24);
        }
        public override void MapComponentUpdate()
        {
            foreach (CompFullMelee melee in motors.ToList())
                if (!melee.UpdateMotorFrame(map)) motors.Remove(melee);
        }
        private static void Segment(Vector3 a, Vector3 b, float width, Color color)
        {
            Vector3 delta = (b - a).Yto0(); if (delta.sqrMagnitude < 1e-8f) return;
            Vector3 center = (a + b) * .5f; center.y = AltitudeLayer.MetaOverlays.AltitudeFor();
            FlightPreviewDrawing.Draw(FlightPreviewDrawing.Bolt, center, Quaternion.LookRotation(delta), new Vector3(width, 1, delta.magnitude), color);
        }
        public override void MapComponentDraw()
        {
            if (Find.CurrentMap != map) return;
            int tick = Find.TickManager.TicksGame;
            foreach (FullMeleeCue cue in contacts)
            {
                float age = (tick - cue.Tick) / 12f;
                if (age < 0 || age >= 1 || !cue.Hit) continue;
                Vector3 at = cue.Contact.WithY(AltitudeLayer.MetaOverlays.AltitudeFor());
                Vector3 forward = (cue.Contact - cue.Origin).Yto0().normalized;
                if (forward.sqrMagnitude < 1e-8f) forward = Vector3.forward;
                Vector3 side = new Vector3(-forward.z, 0, forward.x);
                if (cue.Style == "CQC_19" || cue.Style == "CQC_30")
                {
                    float fade = 1 - age;
                    // Short, irregular electrode contact branches localized to the
                    // real melee contact; there is no target-to-muzzle damage beam.
                    for (int i = 0; i < 3; ++i)
                    {
                        float sign = (i & 1) == 0 ? -1 : 1;
                        Vector3 start = at - forward * .11f;
                        Vector3 joint = at + side * sign * (.09f + i * .025f) + forward * .015f;
                        Vector3 end = at + side * sign * .05f + forward * (.12f + i * .025f);
                        Color blue = new Color(.42f, .74f, 1, .72f * fade);
                        Segment(start, joint, .024f, blue); Segment(joint, end, .018f, new Color(.86f, .96f, 1, .85f * fade));
                    }
                    FlightPreviewDrawing.Draw(FlightPreviewDrawing.Disc, at, Quaternion.identity,
                        new Vector3(.20f, 1, .20f), new Color(.42f, .74f, 1, .16f * fade));
                }
                else if (cue.Style == "CQC_9" || cue.Style == "earthwork")
                {
                    bool dirt = cue.Style == "earthwork";
                    for (int i = 0; i < 5; ++i)
                    {
                        float variation = ((cue.SourceId * 17 + cue.Tick * 3 + i * 19) & 31) / 31f;
                        Vector3 ray = Quaternion.AngleAxis(i * 67 + variation * 19, Vector3.up) * -forward;
                        Vector3 center = at + ray * (.05f + age * (.13f + variation * .19f));
                        Color color = dirt ? new Color(.43f, .31f, .18f, .66f * (1 - age)) : new Color(1, .76f, .35f, .8f * (1 - age));
                        FlightPreviewDrawing.Draw(FlightPreviewDrawing.Bolt, center, Quaternion.LookRotation(ray),
                            new Vector3(dirt ? .055f : .022f, 1, dirt ? .075f : .10f), color);
                    }
                }
                // Ordinary blades and the mechanical hammer reuse CE's finished
                // melee contact effects; no extra synthetic slash or hit is drawn.
            }
            foreach (FullMeleeBlastCue blast in blasts)
            {
                float age = (tick - blast.Tick) / 24f;
                if (age < 0 || age >= 1) continue;
                foreach (IntVec3 cell in blast.Cells)
                {
                    float identity = ((cell.x * 13 + cell.z * 31) & 15) / 15f;
                    Vector3 at = cell.ToVector3Shifted().WithY(AltitudeLayer.MetaOverlays.AltitudeFor());
                    at += blast.Forward * age * .08f;
                    if (age < .22f)
                    {
                        float flash = 1 - age / .22f;
                        FlightPreviewDrawing.Draw(FlightPreviewDrawing.Disc, at, Quaternion.identity,
                            new Vector3(.38f + .14f * identity, 1, .38f + .14f * identity), new Color(1, .70f, .34f, .58f * flash));
                        FlightPreviewDrawing.Draw(FlightPreviewDrawing.Disc, at.WithY(at.y + .002f), Quaternion.identity,
                            new Vector3(.16f, 1, .16f), new Color(1, .95f, .73f, .85f * flash));
                    }
                    float puff = .24f + age * (.30f + identity * .12f);
                    FlightPreviewDrawing.Draw(FlightPreviewDrawing.Disc, at, Quaternion.identity,
                        new Vector3(puff, 1, puff), new Color(.38f, .31f, .25f, .30f * (1 - age)));
                    if (age < .45f)
                    {
                        Vector3 ray = (cell - blast.Center).ToVector3().Yto0().normalized;
                        if (ray.sqrMagnitude < 1e-8f) ray = blast.Forward;
                        Segment(at, at + ray * .12f * (1 - age), .022f, new Color(1, .66f, .24f, .7f * (1 - age / .45f)));
                    }
                }
            }
        }
        public override void ExposeData() { if (Scribe.mode == LoadSaveMode.LoadingVars) Clear(); }
        public override void MapRemoved() { Clear(); base.MapRemoved(); }
        public void Dispose() => Clear();
        private void Clear() { foreach (CompFullMelee melee in motors) melee.StopMotor(); motors.Clear(); contacts.Clear(); blasts.Clear(); }
        public static void DrawEquipped(Thing equipment, Vector3 drawLocation, float aimAngle)
        {
            CompFullMelee melee = equipment?.TryGetComp<CompFullMelee>();
            if (melee?.Wielder == null || !melee.OwnedBy(melee.Wielder)) return;
            Vector3 forward = Quaternion.AngleAxis(aimAngle, Vector3.up) * Vector3.forward;
            Vector3 head = (drawLocation + forward * .38f).WithY(drawLocation.y + .006f);
            if (melee.State.ArmedCharge)
            {
                Color color = melee.State.UseCharge ? new Color(1, .35f, .10f, .95f) : new Color(.84f, .66f, .24f, .85f);
                FlightPreviewDrawing.Draw(FlightPreviewDrawing.Quad, head, Quaternion.LookRotation(forward), new Vector3(.12f, 1, .055f), color);
            }
            if (melee.Props.style == "CQC_19" || melee.Props.style == "CQC_30")
                for (int i = 0; i < 2; ++i)
                    FlightPreviewDrawing.Draw(FlightPreviewDrawing.Disc, head + forward * (i * .06f), Quaternion.identity,
                        new Vector3(.035f, 1, .035f), new Color(.40f, .67f, .86f, .65f));
        }
    }
    [HarmonyPatch(typeof(Pawn), nameof(Pawn.GetGizmos))]
    public static class FullMeleePawnControls
    {
        public static IEnumerable<Gizmo> Postfix(IEnumerable<Gizmo> __result, Pawn __instance)
        {
            List<Gizmo> originals = __result.ToList();
            foreach (Gizmo gizmo in originals) yield return gizmo;
            // CE forwards CompRangedGizmoGiver for many equipment paths. Add only
            // when it has not already forwarded these specific melee commands.
            if (originals.Any(gizmo => gizmo is FullMeleeAction || gizmo is FullMeleeToggle)) yield break;
            CompFullMelee melee = __instance.equipment?.Primary?.TryGetComp<CompFullMelee>();
            if (melee != null) foreach (Gizmo gizmo in melee.Controls()) yield return gizmo;
        }
    }
    [HarmonyPatch(typeof(Pawn_EquipmentTracker), nameof(Pawn_EquipmentTracker.TryTransferEquipmentToContainer))]
    public static class FullMeleeHolsterTransfer
    {
        private static void Prefix(Pawn_EquipmentTracker __instance, ThingWithComps __0, ThingOwner __1, out bool __state)
        {
            Pawn pawn = __instance.pawn;
            __state = Scribe.mode == LoadSaveMode.Inactive && pawn?.Spawned == true && !pawn.Dead && !pawn.Downed
                && __instance.Primary == __0 && __0?.ParentHolder == __instance && ReferenceEquals(__1, pawn.inventory?.innerContainer);
        }
        private static void Postfix(Pawn_EquipmentTracker __instance, ThingWithComps __0, bool __result, bool __state)
        {
            if (__state && __result) __0?.TryGetComp<CompFullMelee>()?.NotifyHolstered(__instance.pawn);
        }
    }
    [HarmonyPatch(typeof(Pawn_EquipmentTracker), "EquipmentTrackerTick")]
    public static class FullMeleeEquippedTick
    {
        public static void Postfix(Pawn_EquipmentTracker __instance) => __instance.Primary?.TryGetComp<CompFullMelee>()?.PresentationTick(__instance.pawn);
    }
}
