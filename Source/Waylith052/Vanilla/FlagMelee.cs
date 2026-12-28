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
    // The names are the public Lite/SD contract. This implementation depends on
    // the native game, Harmony and Core only; it does not load Combat Extended.
    public sealed class CompProperties_FullMelee : CompProperties
    {
        public float reachCells = 2.1f;
        public bool powered, breachingHammer, canCutPlants, canDig;
        public bool canPlantFlag = true;
        public string style = "CQC_1", controlKind = "Sharp";
        public float controlBuildup, buildingDamageMultiplier = 1, treeWorkMultiplier = 1, earthworkMultiplier = 1;
        public ThingDef chargeDef;
        public SoundDef holsterSound;
        public CompProperties_FullMelee() { compClass = typeof(CompFullMelee); }
        public override IEnumerable<string> ConfigErrors(ThingDef parentDef)
        {
            foreach (string error in base.ConfigErrors(parentDef)) yield return error;
            if (parentDef.defName != OneTrueFlagProtection.ItemDefName || parentDef.tools?.Count != 1)
                yield return "Vanilla Flag melee requires the exact One True Flag with one native tool.";
            if (Math.Abs(reachCells - 2.1f) > .0001f || !canPlantFlag || powered || breachingHammer || chargeDef != null || canCutPlants || canDig)
                yield return "Vanilla Flag melee supports only its unpowered 2.1-cell melee and original-item plant/recover contract.";
        }
    }

    public sealed class CompFullMelee : ThingComp
    {
        public FullMeleeState State = new FullMeleeState();
        public CompProperties_FullMelee Props => (CompProperties_FullMelee)props;
        public Pawn Wielder => (parent.ParentHolder as Pawn_EquipmentTracker)?.pawn;
        public bool IsServicing => State.ActiveToken != 0;
        public bool OwnedBy(Pawn pawn) => pawn != null && pawn.Spawned && !pawn.Dead && !pawn.Downed
            && pawn.equipment?.Primary == parent && !parent.Destroyed;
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
        }
        public override void Notify_Unequipped(Pawn pawn) { State.Cancel(); base.Notify_Unequipped(pawn); }
        public override void PostDestroy(DestroyMode mode, Map previousMap)
        { State.ArmedCharge = State.UseCharge = false; State.Cancel(); base.PostDestroy(mode, previousMap); }
        public void NotifyHolstered(Pawn pawn)
        {
            if (Scribe.mode == LoadSaveMode.Inactive && pawn?.Spawned == true && !pawn.Dead && !pawn.Downed
                && !parent.Destroyed && parent.ParentHolder == pawn.inventory)
                Props.holsterSound?.PlayOneShot(new TargetInfo(pawn.Position, pawn.Map));
        }
        public IEnumerable<Gizmo> Controls()
        {
            Pawn pawn = Wielder;
            if (!OwnedBy(pawn) || !pawn.IsColonistPlayerControlled) yield break;
            yield return new FullMeleeAction {
                defaultLabel = "Reach attack", icon = TexCommand.Attack,
                defaultDesc = "Approach and attack with the equipped Flag at up to 2.1 cells. Walls and intervening pawns block the reach segment.",
                action = () => Find.Targeter.BeginTargeting(new TargetingParameters { canTargetPawns = true, canTargetBuildings = true, canTargetLocations = false },
                    target => { if (target.HasThing) pawn.jobs.TryTakeOrderedJob(JobMaker.MakeJob(
                        DefDatabase<JobDef>.GetNamed("SEAFHD2_MeleeReachAttack"), target, parent)); }) };
            yield return new FullMeleeAction {
                defaultLabel = "Plant flag", icon = TexCommand.Attack,
                defaultDesc = "Plant this original Flag to reduce nearby friendly pawns' pain. Recovering returns the same quality and condition item once.",
                action = () => Find.Targeter.BeginTargeting(new TargetingParameters { canTargetLocations = true, canTargetPawns = false, canTargetBuildings = false },
                    target => { if (FullMeleeWork.ClearPlacement(target.Cell, pawn.Map)) pawn.jobs.TryTakeOrderedJob(JobMaker.MakeJob(
                        DefDatabase<JobDef>.GetNamed("SEAFHD2_MeleePlantFlag"), target.Cell, parent)); }) };
        }
        public override string CompInspectStringExtra() => "Melee reach: " + Props.reachCells + " cells";
    }
    public sealed class FullMeleeAction : Command_Action { }

    public static class FullMeleeReach
    {
        public static IntVec3 ClosestTargetCell(IntVec3 origin, Thing target)
            => target.OccupiedRect().OrderBy(cell => cell.DistanceToSquared(origin)).First();
        public static bool Clear(Pawn pawn, IntVec3 from, Thing target, float reach)
        {
            if (pawn == null || !pawn.Spawned || target == null || target.Destroyed || !target.Spawned || target.Map != pawn.Map) return false;
            IntVec3 end = ClosestTargetCell(from, target);
            if (!FullMeleeGeometry.CanReach(from.DistanceTo(end), reach)) return false;
            CellRect rect = target.OccupiedRect();
            return GenSight.LineOfSight(from, end, pawn.Map, CellRect.SingleCell(from), rect,
                cell => cell == from || rect.Contains(cell) || !cell.GetThingList(pawn.Map).Any(thing => thing is Pawn && thing != pawn && thing != target));
        }
        public static Verb_FullMeleeCE VerbFor(Pawn pawn, ThingWithComps weapon, Thing target)
            => pawn?.meleeVerbs?.GetUpdatedAvailableVerbsList(false).Select(entry => entry.verb).OfType<Verb_FullMeleeCE>()
                .FirstOrDefault(verb => verb.EquipmentSource == weapon && verb.IsUsableOn(target));
    }

    // Native hit/miss, dodge, armor, injury, battle log and recovery remain in
    // Verb_MeleeAttackDamage. Only this exact equipped Flag gains the reach gate.
    public sealed class Verb_FullMeleeCE : Verb_MeleeAttackDamage
    {
        private CompFullMelee Melee => EquipmentSource?.TryGetComp<CompFullMelee>();
        public override bool CanHitTargetFrom(IntVec3 root, LocalTargetInfo target)
            => Melee != null && FullMeleeReach.Clear(CasterPawn, root, target.Thing, Melee.Props.reachCells);
        public override bool IsUsableOn(Thing target) => Melee != null && !Melee.IsServicing && base.IsUsableOn(target);
        public override void OrderForceTarget(LocalTargetInfo target)
        {
            if (Melee != null && CasterPawn != null && target.HasThing)
                CasterPawn.jobs.TryTakeOrderedJob(JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed("SEAFHD2_MeleeReachAttack"), target, EquipmentSource));
            else base.OrderForceTarget(target);
        }
        protected override bool TryCastShot()
        {
            if (Melee == null || !Melee.OwnedBy(CasterPawn) || Melee.IsServicing
                || !FullMeleeReach.Clear(CasterPawn, CasterPawn.Position, currentTarget.Thing, Melee.Props.reachCells)) return false;
            CompFlagSwingAudio.PostAccepted(this);
            return base.TryCastShot();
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
            Toil fight = ToilMaker.MakeToil("SEAFHD2_ReachMelee"); fight.defaultCompleteMode = ToilCompleteMode.Never;
            fight.tickAction = () =>
            {
                Thing target = job.targetA.Thing;
                if (FullMeleeReach.Clear(pawn, pawn.Position, target, Melee.Props.reachCells))
                {
                    pawn.pather.StopDead(); pawn.rotationTracker.FaceTarget(job.targetA);
                    if (pawn.stances.FullBodyBusy) return;
                    Verb_FullMeleeCE verb = FullMeleeReach.VerbFor(pawn, Melee.parent, target);
                    if (verb == null) { EndJobWith(JobCondition.Incompletable); return; }
                    verb.TryStartCastOn(job.targetA, job.targetA); return;
                }
                if (Find.TickManager.TicksGame - lastPathAttempt < 30 && pawn.pather.Moving) return;
                lastPathAttempt = Find.TickManager.TicksGame;
                IntVec3 spot = GenRadial.RadialCellsAround(target.Position, Melee.Props.reachCells + 1, true)
                    .Where(cell => cell.InBounds(pawn.Map) && cell.Standable(pawn.Map)
                        && !cell.GetThingList(pawn.Map).OfType<Pawn>().Any(other => other != pawn)
                        && FullMeleeReach.Clear(pawn, cell, target, Melee.Props.reachCells)
                        && pawn.CanReach(cell, PathEndMode.OnCell, Danger.Deadly))
                    .OrderBy(cell => cell.DistanceToSquared(pawn.Position)).ThenBy(cell => cell.x).ThenBy(cell => cell.z)
                    .DefaultIfEmpty(IntVec3.Invalid).First();
                if (!spot.IsValid) { EndJobWith(JobCondition.Incompletable); return; }
                pawn.pather.StartPath(spot, PathEndMode.OnCell);
            };
            yield return fight;
        }
    }
    public static class FullMeleeWork
    {
        public static bool ClearPlacement(IntVec3 cell, Map map) => map != null && cell.InBounds(map) && cell.Standable(map)
            && !cell.GetThingList(map).Any(thing => thing is Building || thing is Blueprint || thing is Pawn || thing is Plant || thing.def.category == ThingCategory.Item);
        public static bool Adjacent(Pawn pawn, IntVec3 cell)
            => pawn != null && pawn.Spawned && pawn.Position != cell && pawn.Position.AdjacentTo8WayOrInside(cell);
    }

    public sealed class Building_FullPlantedFlag : Building, IThingHolder
    {
        private ThingOwner<Thing> contents;
        public ThingOwner Contents => contents;
        public ThingWithComps Original => contents?.FirstOrDefault() as ThingWithComps;
        public Building_FullPlantedFlag() { contents = new ThingOwner<Thing>(this); }
        public ThingOwner GetDirectlyHeldThings() => contents;
        public void GetChildHolders(List<IThingHolder> outChildren) => ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, contents);
        public bool AcceptOriginal(ThingWithComps flag) => flag != null && flag.def.defName == OneTrueFlagProtection.ItemDefName
            && contents.Count == 0 && contents.TryAdd(flag, false);
        public override void ExposeData() { base.ExposeData(); Scribe_Deep.Look(ref contents, "originalFlag", this); }
        public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
        { contents.ClearAndDestroyContents(); base.Destroy(mode); }
        public override IEnumerable<FloatMenuOption> GetFloatMenuOptions(Pawn pawn)
        {
            foreach (FloatMenuOption option in base.GetFloatMenuOptions(pawn)) yield return option;
            if (Original == null || pawn.Faction != Faction || !pawn.CanReach(this, PathEndMode.Touch, Danger.Deadly)) yield break;
            yield return new FloatMenuOption("Recover One True Flag", () => pawn.jobs.TryTakeOrderedJob(
                JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed("SEAFHD2_MeleeRecoverFlag"), this, Original)));
        }
        public override string GetInspectString() => base.GetInspectString()
            + (Original == null ? "\nOriginal flag missing" : "\nOriginal: " + Original.LabelCap + ", " + Original.HitPoints + "/" + Original.MaxHitPoints + " HP");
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
                return job.targetA.Thing is Building_FullPlantedFlag flag && !flag.Destroyed && flag.Spawned && flag.Map == pawn.Map
                    && flag.Faction == pawn.Faction && flag.Original != null && (original == null || flag.Original == original);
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
                    original = flag.Original; flag.Contents.Remove(original);
                    if (pawn.equipment.Primary == null) pawn.equipment.AddEquipment(original);
                    else if (!pawn.inventory.innerContainer.TryAdd(original, false))
                    { flag.AcceptOriginal(original); EndJobWith(JobCondition.Incompletable); return; }
                    flag.Destroy(DestroyMode.Vanish);
                }
                else
                {
                    original = pawn.equipment.Primary;
                    var flag = (Building_FullPlantedFlag)ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed(OneTrueFlagProtection.PlantedDefName));
                    flag.SetFaction(pawn.Faction); pawn.equipment.Remove(original);
                    if (!flag.AcceptOriginal(original))
                    { pawn.equipment.AddEquipment(original); flag.Destroy(DestroyMode.Vanish); EndJobWith(JobCondition.Incompletable); return; }
                    GenSpawn.Spawn(flag, job.targetA.Cell, pawn.Map);
                }
                ReadyForNextToil();
            };
            work.WithProgressBar(TargetIndex.A, () => Math.Min(1, workTicks / 90f));
            yield return work;
        }
    }

    [HarmonyPatch(typeof(Pawn), nameof(Pawn.GetGizmos))]
    public static class FullMeleePawnControls
    {
        public static IEnumerable<Gizmo> Postfix(IEnumerable<Gizmo> __result, Pawn __instance)
        {
            foreach (Gizmo gizmo in __result) yield return gizmo;
            CompFullMelee flag = __instance.equipment?.Primary?.TryGetComp<CompFullMelee>();
            if (flag != null) foreach (Gizmo gizmo in flag.Controls()) yield return gizmo;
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
        { if (__state && __result) __0?.TryGetComp<CompFullMelee>()?.NotifyHolstered(__instance.pawn); }
    }
}
