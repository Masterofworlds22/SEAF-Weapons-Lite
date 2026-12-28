using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace SEAFHD2.Core
{
    public class CompProperties_ThermalWeapon : CompProperties
    {
        public float capacity = 100f;
        public float heatPerEvent = 10f;
        public int eventIntervalTicks = 12;
        public float coolingPerSecond = 15f;
        public int coolingDelayTicks = 9;
        public int acquisitionTicks = 36;
        public int sinkSwapTicks = 174;
        public float conserveStopFraction = 0.9f;
        public float conserveResumeFraction = 0.35f;
        public string sinkDefName = "SEAFHD2_Supply_LAS_13_Sink";
        public CompProperties_ThermalWeapon() { compClass = typeof(CompThermalWeapon); }
    }

    public class CompThermalWeapon : ThingComp
    {
        public ThermalState State { get; } = new ThermalState();
        public CompProperties_ThermalWeapon Props => (CompProperties_ThermalWeapon)props;
        public static event Action<Pawn> InventoryChanged;
        public static event Action<Pawn, ThingWithComps, int> DischargeCommitted;
        public Pawn Wielder => (parent.ParentHolder as Pawn_EquipmentTracker)?.pawn;
        public int Now => Find.TickManager?.TicksGame ?? 0;

        public void Advance() => State.Advance(Now, Props.coolingPerSecond, Props.coolingDelayTicks, Props.capacity * Props.conserveResumeFraction);
        public bool AllowSpending(Pawn pawn) => pawn?.TryGetComp<CompThermalPolicy>()?.allowSpending ?? false;
        public bool CanEmit(Pawn pawn)
        {
            Advance();
            return State.CanEmit(AllowSpending(pawn), Props.capacity, Props.heatPerEvent, Props.conserveStopFraction);
        }

        public long ReserveEmission(Pawn pawn)
        {
            Advance();
            return State.ReserveEmission(AllowSpending(pawn), Props.capacity, Props.heatPerEvent, Props.conserveStopFraction);
        }

        public bool CommitEmission(long token, bool emitted, Pawn pawn)
        {
            bool committed = State.CommitEmission(token, emitted, Now, Props.capacity, Props.heatPerEvent);
            if (committed)
                DischargeCommitted?.Invoke(pawn, parent, Now);
            return committed;
        }

        public int TicksUntilResume
        {
            get
            {
                Advance();
                int delay = Math.Max(0, State.LastEmissionTick + Props.coolingDelayTicks - Now);
                return Math.Max(1, delay + (int)Math.Ceiling(Math.Max(0, State.Heat - Props.capacity * Props.conserveResumeFraction) * 60f / Math.Max(0.01f, Props.coolingPerSecond)));
            }
        }

        public Thing FindSpare(Pawn pawn)
        {
            ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail(Props.sinkDefName);
            return def == null ? null : pawn?.inventory?.innerContainer?.FirstOrDefault(t => !t.Destroyed && t.def == def && t.stackCount > 0);
        }

        public bool IsHeldBy(Pawn pawn) => pawn != null && !pawn.Dead && !pawn.Downed && pawn.Spawned && pawn.equipment?.Primary == parent && !parent.Destroyed;

        public bool TryStartReplacement(Pawn pawn)
        {
            if (!IsHeldBy(pawn) || pawn.jobs == null || State.ActiveReplacement != 0 || FindSpare(pawn) is not Thing spare)
                return false;
            JobDef def = DefDatabase<JobDef>.GetNamedSilentFail("SEAFHD2_ReplaceHeatSink");
            if (def == null || pawn.CurJobDef == def)
                return false;
            Job job = JobMaker.MakeJob(def, parent, spare);
            pawn.jobs.StartJob(job, JobCondition.InterruptForced, resumeCurJobAfterwards: true);
            return true;
        }

        public bool CompleteReplacement(Pawn pawn, long token, Thing resource)
        {
            if (!IsHeldBy(pawn) || resource == null || resource.Destroyed || resource.stackCount < 1 || resource.def.defName != Props.sinkDefName || !pawn.inventory.innerContainer.Contains(resource))
                return false;
            bool committed = State.CompleteReplacement(token, Now, () =>
            {
                Thing used = resource.SplitOff(1);
                if (used == null)
                    return false;
                used.Destroy(DestroyMode.Vanish);
                return true;
            });
            if (committed)
                InventoryChanged?.Invoke(pawn);
            return committed;
        }

        public override string CompInspectStringExtra()
        {
            Advance();
            string status = State.ActiveReplacement != 0 ? "Replacing sink" : State.Burned ? "Burned sink — replacement required" : State.CoolingLocked ? "Cooling" : "Ready";
            return $"Heat: {State.Heat:0.0}/{Props.capacity:0} — {status}";
        }

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref State.Heat, "SEAFHD2_heat");
            Scribe_Values.Look(ref State.InstalledSink, "SEAFHD2_installedSink", true);
            Scribe_Values.Look(ref State.Burned, "SEAFHD2_burned");
            Scribe_Values.Look(ref State.CoolingLocked, "SEAFHD2_coolingLock");
            Scribe_Values.Look(ref State.LastUpdateTick, "SEAFHD2_lastUpdate", -1);
            Scribe_Values.Look(ref State.LastEmissionTick, "SEAFHD2_lastEmission", -1);
            Scribe_Values.Look(ref State.Generation, "SEAFHD2_generation");
            Scribe_Values.Look(ref State.ActiveReplacement, "SEAFHD2_replacement");
            Scribe_Values.Look(ref State.CommittedReplacement, "SEAFHD2_committedReplacement");
            Scribe_Values.Look(ref State.ReplacementReadyTick, "SEAFHD2_replacementReady");
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
                State.InvalidateTransientTransactions(); // Interrupted saved jobs safely fail, preserving the old sink and all spare items.
        }
    }

    public class CompProperties_ThermalPolicy : CompProperties
    {
        public CompProperties_ThermalPolicy() { compClass = typeof(CompThermalPolicy); }
    }

    public class CompThermalPolicy : ThingComp
    {
        public bool allowSpending;
        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref allowSpending, "SEAFHD2_allowSpending");
        }
        public override IEnumerable<Gizmo> CompGetGizmosExtra()
        {
            if (parent is not Pawn pawn || !pawn.IsColonistPlayerControlled)
                yield break;
            CompThermalWeapon thermal = pawn.equipment?.Primary?.TryGetComp<CompThermalWeapon>();
            if (thermal == null)
                yield break;
            yield return new Command_Toggle
            {
                defaultLabel = "Spend heat sinks",
                defaultDesc = "Off: stop before 90% heat, cool to 35%, then acquire again. On: fire until the sink burns out and replace it from inventory. Physical spares are required even with CE ammunition disabled.",
                icon = ContentFinder<Texture2D>.Get("UI/Buttons/Reload", false) ?? BaseContent.BadTex,
                isActive = () => allowSpending,
                toggleAction = () => allowSpending = !allowSpending
            };
            yield return new Gizmo_ThermalStatus(thermal);
            var swap = new Command_Action
            {
                defaultLabel = "Replace heat sink",
                defaultDesc = "Discard the current installed sink and consume one carried replacement only after the uninterrupted replacement completes.",
                icon = ContentFinder<Texture2D>.Get("UI/Buttons/Reload", false) ?? BaseContent.BadTex,
                action = () => thermal.TryStartReplacement(pawn)
            };
            if (thermal.FindSpare(pawn) == null)
                swap.Disable("No spare heat sink carried.");
            else if (thermal.State.ActiveReplacement != 0)
                swap.Disable("Replacement in progress.");
            yield return swap;
        }
    }

    public sealed class Gizmo_ThermalStatus : Gizmo
    {
        private readonly CompThermalWeapon thermal;
        public Gizmo_ThermalStatus(CompThermalWeapon thermal) { this.thermal = thermal; Order = -99; }
        public override float GetWidth(float maxWidth) => 165f;
        public override GizmoResult GizmoOnGUI(Vector2 topLeft, float maxWidth, GizmoRenderParms parms)
        {
            thermal.Advance();
            Rect rect = new Rect(topLeft.x, topLeft.y, GetWidth(maxWidth), 75f);
            Widgets.DrawWindowBackground(rect);
            Rect inner = rect.ContractedBy(6f);
            GameFont previous = Text.Font;
            Text.Font = GameFont.Tiny;
            Widgets.Label(new Rect(inner.x, inner.y, inner.width, 20f), thermal.parent.LabelCap + " HEAT");
            float ratio = Mathf.Clamp01(thermal.State.Heat / thermal.Props.capacity);
            Color previousColor = GUI.color;
            try
            {
                GUI.color = previousColor * ThermalHeatBarPalette.At(ratio);
                Widgets.FillableBar(new Rect(inner.x, inner.y + 20f, inner.width, 18f), ratio,
                    BaseContent.WhiteTex, BaseContent.BlackTex, true);
            }
            finally { GUI.color = previousColor; }
            string state = thermal.State.ActiveReplacement != 0 ? "Replacing" : thermal.State.Burned ? "BURNED — needs sink" : thermal.State.CoolingLocked ? $"Cooling to {thermal.Props.conserveResumeFraction:P0}" : "Ready";
            Widgets.Label(new Rect(inner.x, inner.y + 40f, inner.width, 20f), $"{ratio:P0} — {state}");
            Text.Font = previous;
            TooltipHandler.TipRegion(rect, thermal.CompInspectStringExtra());
            return new GizmoResult(GizmoState.Clear);
        }
    }

    public class JobDriver_ReplaceHeatSink : JobDriver
    {
        private long token;
        private CompThermalWeapon Thermal => job.GetTarget(TargetIndex.A).Thing?.TryGetComp<CompThermalWeapon>();
        private Thing Resource => job.GetTarget(TargetIndex.B).Thing;
        public override bool TryMakePreToilReservations(bool errorOnFailed) => true; // Both targets are already the pawn's carried property.
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref token, "SEAFHD2_replacementToken");
        }
        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOn(() => Thermal == null || !Thermal.IsHeldBy(pawn) || Resource == null || Resource.Destroyed || !pawn.inventory.innerContainer.Contains(Resource));
            AddFinishAction(_ => Thermal?.State.CancelReplacement(token));
            yield return Toils_General.Do(() =>
            {
                token = Thermal.State.BeginReplacement(Find.TickManager.TicksGame, Thermal.Props.sinkSwapTicks);
                if (token == 0)
                    EndJobWith(JobCondition.Incompletable);
            });
            Toil wait = Toils_General.Wait(Thermal?.Props.sinkSwapTicks ?? 174);
            wait.WithProgressBarToilDelay(TargetIndex.A);
            wait.FailOn(() => Thermal == null || token == 0 || Thermal.State.ActiveReplacement != token);
            yield return wait;
            yield return Toils_General.Do(() =>
            {
                if (!Thermal.CompleteReplacement(pawn, token, Resource))
                    EndJobWith(JobCondition.Incompletable);
            });
        }
    }
}
