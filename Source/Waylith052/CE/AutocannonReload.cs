using System;
using System.Collections.Generic;
using System.Linq;
using CombatExtended;
using HarmonyLib;
using RimWorld;
using SEAFHD2.Core;
using Verse;
using Verse.AI;
using Verse.Sound;

namespace SEAFHD2.CE
{
    public sealed class CompProperties_ACClipReload : CompProperties
    {
        public int clipSize = 5;
        public int firstStageTicks = 156;
        public int nextStageTicks = 84;
        public CompProperties_ACClipReload() { compClass = typeof(CompACClipReload); }
    }

    /// <summary>Owns only reload transactions. CompAmmoUser remains the single magazine owner.</summary>
    public sealed class CompACClipReload : ThingComp
    {
        private int generation;
        private int activeToken;
        private int expectedLoaded;
        private AmmoDef expectedAmmo;
        private AmmoDef loadingAmmo;
        private Pawn stagePawn;
        private ThingWithComps stagePrimary;
        private bool stageUsesAmmo;
        private int lastReloadStartTick = -1;

        public CompProperties_ACClipReload Props => (CompProperties_ACClipReload)props;
        public CompAmmoUser Ammo => parent.TryGetComp<CompAmmoUser>();
        public bool OwnedBy(Pawn pawn) => pawn != null && !pawn.Destroyed && !pawn.Dead
            && (pawn.equipment?.Primary == parent || pawn.inventory?.innerContainer.Contains(parent) == true)
            && Ammo?.Holder == pawn;

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref generation, "acClipGeneration");
            // A saved unfinished stage never commits on reload. Its job safely fails and can be restarted.
            if (Scribe.mode == LoadSaveMode.PostLoadInit) CancelStage(activeToken);
        }

        private int Count(Pawn pawn, AmmoDef def)
        {
            return def == null || pawn?.inventory == null ? 0 : pawn.inventory.innerContainer
                .Where(t => !t.Destroyed && t.def == def).Sum(t => t.stackCount);
        }

        private bool Supported(AmmoDef def)
        {
            return def != null && def.ammoCount == 1 && Ammo.CurAmmoSet?.ammoTypes?.Any(a => a.ammo == def) == true;
        }

        public bool HasCompleteClip
        {
            get
            {
                CompAmmoUser ammo = Ammo;
                Pawn pawn = ammo?.Holder;
                return pawn != null && ammo.CurAmmoSet?.ammoTypes?.Any(a => Supported(a.ammo)
                    && Count(pawn, a.ammo) >= Props.clipSize) == true;
            }
        }

        private AmmoDef ChooseAmmo(Pawn pawn)
        {
            CompAmmoUser ammo = Ammo;
            if (!ammo.UseAmmo) return null;
            // Never silently replace a partially loaded magazine's type.
            if (ammo.CurMagCount > 0) return Supported(ammo.CurrentAmmo) ? ammo.CurrentAmmo : null;
            if (Supported(ammo.SelectedAmmo) && Count(pawn, ammo.SelectedAmmo) >= Props.clipSize) return ammo.SelectedAmmo;
            return ammo.CurAmmoSet.ammoTypes.Select(a => a.ammo)
                .FirstOrDefault(a => Supported(a) && Count(pawn, a) >= Props.clipSize);
        }

        public bool CanReload(Pawn pawn)
        {
            CompAmmoUser ammo = Ammo;
            if (!OwnedBy(pawn) || Props.clipSize != ClipStageContract.ClipSize
                || ammo.MagSize != ClipStageContract.MagazineCapacity) return false;
            if (ammo.UseAmmo && ammo.SelectedAmmo != ammo.CurrentAmmo && ammo.CurMagCount > 0)
                return Supported(ammo.SelectedAmmo) && Count(pawn, ammo.SelectedAmmo) >= Props.clipSize;
            AmmoDef chosen = ChooseAmmo(pawn);
            return ClipStageContract.CanBegin(ammo.CurMagCount, Count(pawn, chosen), ammo.UseAmmo)
                && (!ammo.UseAmmo || chosen != null);
        }

        public Job MakeReloadJob()
        {
            Pawn pawn = Ammo?.Holder;
            if (!CanReload(pawn)) return null;
            JobDef def = DefDatabase<JobDef>.GetNamed("SEAFHD2_ReloadAutocannon");
            return JobMaker.MakeJob(def, pawn, parent);
        }

        public void TryStartReload()
        {
            Pawn pawn = Ammo?.Holder;
            if (pawn?.jobs == null || lastReloadStartTick == GenTicks.TicksGame
                || pawn.CurJob?.def.defName == "SEAFHD2_ReloadAutocannon") return;
            Job job = MakeReloadJob();
            if (job == null)
            {
                // The intercepted native reload normally dispatches out-of-ammo
                // handling here. Four loose rounds cannot form a loading stage.
                if (OwnedBy(pawn) && pawn.equipment?.Primary == parent && Ammo.UseAmmo
                    && Ammo.CurMagCount == 0 && !HasCompleteClip)
                {
                    lastReloadStartTick = GenTicks.TicksGame;
                    Ammo.Notify_PostShotFired();
                }
                return;
            }
            lastReloadStartTick = GenTicks.TicksGame;
            job.playerForced = true;
            pawn.jobs.StartJob(job, JobCondition.InterruptForced, null, pawn.CurJob?.def != job.def, true);
        }

        public bool BeginStage(Pawn pawn, out int token, out int ticks)
        {
            token = 0;
            ticks = 0;
            if (!CanReload(pawn)) return false;
            CompAmmoUser ammo = Ammo;
            if (ammo.UseAmmo && ammo.SelectedAmmo != ammo.CurrentAmmo && ammo.CurMagCount > 0)
            {
                Thing dropped;
                if (!TryUnloadSafely(out dropped, true)) return false;
            }
            AmmoDef chosen = ChooseAmmo(pawn);
            if (!ClipStageContract.CanBegin(ammo.CurMagCount, Count(pawn, chosen), ammo.UseAmmo)
                || (ammo.UseAmmo && chosen == null)) return false;
            CancelStage(activeToken);
            activeToken = ++generation;
            if (activeToken == 0) activeToken = ++generation;
            token = activeToken;
            expectedLoaded = ammo.CurMagCount;
            expectedAmmo = ammo.CurrentAmmo;
            loadingAmmo = chosen;
            if (ammo.UseAmmo) ammo.SelectedAmmo = chosen;
            stagePawn = pawn;
            stagePrimary = pawn.equipment?.Primary;
            stageUsesAmmo = ammo.UseAmmo;
            float reloadFactor = parent.GetStatValue(CE_StatDefOf.CE_RangedWeapon_ReloadFactor);
            // Preserve the weapon reload factor, pawn reload speed and the selected ammunition's multiplier.
            if (ammo.SelectedAmmoProjectile?.projectile is ProjectilePropertiesCE projectile)
                reloadFactor *= projectile.reloadTimeMultiplier;
            ticks = ClipStageContract.DurationTicks(expectedLoaded, Props.firstStageTicks, Props.nextStageTicks,
                pawn.GetStatValue(CE_StatDefOf.ReloadSpeed), reloadFactor);
            return true;
        }

        public bool IsCurrentStage(int token, Pawn pawn)
        {
            CompAmmoUser ammo = Ammo;
            return token != 0 && token == activeToken && stagePawn == pawn && OwnedBy(pawn)
                && pawn.equipment?.Primary == stagePrimary
                && ammo.UseAmmo == stageUsesAmmo && ammo.CurMagCount == expectedLoaded
                && (!stageUsesAmmo || (ammo.CurrentAmmo == expectedAmmo && ammo.SelectedAmmo == loadingAmmo));
        }

        public bool CommitStage(int token, Pawn pawn)
        {
            CompAmmoUser ammo = Ammo;
            bool current = IsCurrentStage(token, pawn);
            int available = stageUsesAmmo ? Count(pawn, loadingAmmo) : 0;
            if (!ClipStageContract.CanCommit(expectedLoaded, ammo.CurMagCount, available, stageUsesAmmo,
                current, OwnedBy(pawn), !stageUsesAmmo || Supported(loadingAmmo))) return false;
            // The simulation is single-threaded. No waits or callbacks occur between revalidation,
            // inventory removal and magazine mutation. Invalidate first to make duplicate callbacks inert.
            activeToken = 0;
            if (stageUsesAmmo)
            {
                int remaining = Props.clipSize;
                List<Thing> stacks = pawn.inventory.innerContainer.Where(t => t.def == loadingAmmo && !t.Destroyed).ToList();
                foreach (Thing stack in stacks)
                {
                    int take = Math.Min(remaining, stack.stackCount);
                    Thing consumed = stack.SplitOff(take);
                    consumed.Destroy(DestroyMode.Vanish);
                    remaining -= take;
                    if (remaining == 0) break;
                }
                ammo.CurrentAmmo = loadingAmmo;
            }
            ammo.CurMagCount = ClipStageContract.LoadedAfterCommit(expectedLoaded);
            ammo.CompInventory?.UpdateInventory();
            if (parent.def.soundInteract != null && pawn.Spawned)
                parent.def.soundInteract.PlayOneShot(new TargetInfo(pawn.Position, pawn.Map));
            stagePawn = null;
            stagePrimary = null;
            return true;
        }

        public void CancelStage(int token)
        {
            if (token != activeToken) return;
            activeToken = 0;
            stagePawn = null;
            stagePrimary = null;
            expectedAmmo = null;
            loadingAmmo = null;
            ++generation;
        }

        /// <summary>CE-compatible refund, scoped to this five-round gun; avoids CE's null turret drop branch.</summary>
        public bool TryUnloadSafely(out Thing dropped, bool forceUnload)
        {
            dropped = null;
            CompAmmoUser ammo = Ammo;
            Pawn pawn = ammo?.Holder;
            if (pawn?.inventory == null || !ammo.HasMagazine) return false;
            if (!ammo.UseAmmo || ammo.CurMagCount == 0) return true;
            if (!forceUnload && ammo.SelectedAmmo == ammo.CurrentAmmo) return true;
            if (!Supported(ammo.CurrentAmmo)) return false;
            Thing refund = ThingMaker.MakeThing(ammo.CurrentAmmo);
            refund.stackCount = ammo.CurMagCount;
            int requested = refund.stackCount;
            // CE's inventory ThingOwner accepts the refund, including when the resulting load is over capacity.
            // That is safer than destroying rounds when the pawn is standing somewhere without a valid drop cell.
            int accepted = pawn.inventory.innerContainer.TryAdd(refund, refund.stackCount);
            ammo.CurMagCount -= accepted;
            if (accepted > 0) ammo.CompInventory?.UpdateInventory();
            if (accepted == requested) return true;
            if (refund.Destroyed || refund.stackCount == 0) return ammo.CurMagCount == 0;
            if (pawn.Spawned && GenDrop.TryDropSpawn(refund, pawn.Position, pawn.Map, ThingPlaceMode.Near, out dropped))
            {
                ammo.CurMagCount = 0;
                return true;
            }
            // Nothing accepted can be duplicated: any unreturned rounds remain in the CE magazine.
            refund.Destroy(DestroyMode.Vanish);
            return false;
        }
    }

    public sealed class JobDriver_ReloadAutocannon : JobDriver
    {
        private int stageToken;
        private int remainingTicks;
        private int stageDuration;
        private CompACClipReload Reload => job.GetTarget(TargetIndex.B).Thing?.TryGetComp<CompACClipReload>();
        public override bool TryMakePreToilReservations(bool errorOnFailed) => true;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref stageToken, "acStageToken");
            Scribe_Values.Look(ref remainingTicks, "acStageRemaining");
            Scribe_Values.Look(ref stageDuration, "acStageDuration");
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedOrNull(TargetIndex.A);
            this.FailOnMentalState(TargetIndex.A);
            this.FailOn(() => Reload == null || !Reload.OwnedBy(pawn));
            AddFinishAction(condition => Reload?.CancelStage(stageToken));
            Toil load = ToilMaker.MakeToil("SEAFHD2_LoadAutocannonClip");
            load.defaultCompleteMode = ToilCompleteMode.Never;
            load.initAction = () =>
            {
                pawn.pather.StopDead();
                if (!Reload.BeginStage(pawn, out stageToken, out stageDuration))
                    EndJobWith(JobCondition.Incompletable);
                remainingTicks = stageDuration;
            };
            load.tickAction = () =>
            {
                CompACClipReload reload = Reload;
                if (!reload.IsCurrentStage(stageToken, pawn))
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                pawn.rotationTracker.FaceTarget(job.GetTarget(TargetIndex.B));
                if (--remainingTicks > 0) return;
                if (!reload.CommitStage(stageToken, pawn))
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                // Continue only while another complete five-round stage can fit and is supplied.
                if (reload.BeginStage(pawn, out stageToken, out stageDuration)) remainingTicks = stageDuration;
                else ReadyForNextToil();
            };
            load.WithProgressBar(TargetIndex.B,
                () => stageDuration > 0 ? 1f - remainingTicks / (float)stageDuration : 0f);
            yield return load;
        }
    }

    [HarmonyPatch(typeof(CompAmmoUser), nameof(CompAmmoUser.TryStartReload))]
    internal static class AutocannonStartReloadPatch
    {
        private static bool Prefix(CompAmmoUser __instance)
        {
            CompACClipReload reload = __instance.parent.TryGetComp<CompACClipReload>();
            if (reload == null) return true;
            reload.TryStartReload();
            return false;
        }
    }

    [HarmonyPatch(typeof(CompAmmoUser), nameof(CompAmmoUser.HasAmmo), MethodType.Getter)]
    internal static class AutocannonHasAmmoPatch
    {
        private static void Postfix(CompAmmoUser __instance, ref bool __result)
        {
            CompACClipReload reload = __instance.parent.TryGetComp<CompACClipReload>();
            if (reload != null) __result = !__instance.UseAmmo || reload.HasCompleteClip;
        }
    }

    [HarmonyPatch(typeof(CompAmmoUser), nameof(CompAmmoUser.TryMakeReloadJob))]
    internal static class AutocannonMakeReloadJobPatch
    {
        private static bool Prefix(CompAmmoUser __instance, ref Job __result)
        {
            CompACClipReload reload = __instance.parent.TryGetComp<CompACClipReload>();
            if (reload == null) return true;
            __result = reload.MakeReloadJob();
            return false;
        }
    }

    [HarmonyPatch(typeof(CompAmmoUser), nameof(CompAmmoUser.TryUnload), new Type[] { typeof(Thing), typeof(bool) },
        new ArgumentType[] { ArgumentType.Out, ArgumentType.Normal })]
    internal static class AutocannonUnloadPatch
    {
        private static bool Prefix(CompAmmoUser __instance, ref Thing droppedAmmo, bool forceUnload, ref bool __result)
        {
            CompACClipReload reload = __instance.parent.TryGetComp<CompACClipReload>();
            if (reload == null) return true;
            __result = reload.TryUnloadSafely(out droppedAmmo, forceUnload);
            return false;
        }
    }
}
