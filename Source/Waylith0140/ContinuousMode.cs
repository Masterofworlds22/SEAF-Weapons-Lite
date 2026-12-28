using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace SEAFHD2.CE
{
    public sealed class CompProperties_ContinuousFire : CompProperties
    {
        public CompProperties_ContinuousFire() { compClass = typeof(CompContinuousFire); }
    }

    // Gun-local preference. No global active shooter, order, target table or aim state.
    public sealed class CompContinuousFire : ThingComp
    {
        public const string JobName = "SEAFHD2_ContinuousFire";
        private bool enabled, activeAtSave;
        private int arc = 60;
        public bool Enabled => enabled;
        public int Arc => arc;
        internal Pawn Wielder => (parent.ParentHolder as Pawn_EquipmentTracker)?.pawn;
        internal Verb Primary => parent.GetComp<CompEquippable>()?.PrimaryVerb;
        internal JobDriver_ContinuousFire Session { get; set; }

        internal bool Valid(Pawn p) => p != null && p.Spawned && p.IsColonistPlayerControlled && p.Drafted
            && !p.Dead && !p.Downed && !p.InMentalState && !p.WorkTagIsDisabled(WorkTags.Violent)
            && !parent.Destroyed && p.equipment?.Primary == parent && !p.stances.stunner.Stunned;

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref enabled, "seafContinuousFire");
            Scribe_Values.Look(ref arc, "seafContinuousArc", 60);
            // Verb.ExposeData includes the remaining burst. A save must never turn
            // a held trigger into an unsupervised ordinary burst after load.
            if (Scribe.mode == LoadSaveMode.Saving) activeAtSave = Session?.Casting == true;
            Scribe_Values.Look(ref activeAtSave, "seafContinuousActive");
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (arc != 30 && arc != 60 && arc != 90) arc = 60;
                if (activeAtSave && Primary is Verb held)
                {
                    held.Reset();
                    // The stance can expire before the restored driver's first tick.
                    // Cancel only the warmup owned by this weapon's saved trigger.
                    var who = Wielder ?? held.caster as Pawn;
                    if (who?.stances?.curStance is Stance_Warmup warm && warm.verb == held)
                        who.stances.CancelBusyStanceSoft();
                }
                activeAtSave = false;
                Session = null;
            }
        }

        public void Select(bool value)
        {
            if (enabled == value) return;
            enabled = value;
            if (!enabled) Session?.Cease();
        }

        public void SetArc(int width)
        {
            if (width == arc || (width != 30 && width != 60 && width != 90)) return;
            Session?.Cease();
            arc = width;
        }

        public override void Notify_Unequipped(Pawn pawn)
        {
            Session?.Disarm();
            base.Notify_Unequipped(pawn);
        }

        public override void PostDestroy(DestroyMode mode, Map previousMap)
        {
            Session?.Disarm();
            base.PostDestroy(mode, previousMap);
        }

        internal void Order(Pawn p, Pawn mark)
        {
            if (!enabled || !Valid(p)) return;
            Verb v = Primary;
            if (!FireSector.Intended(p, mark, v))
            {
                Messages.Message("Continuous fire needs a visible, standing hostile in range with a clear line of fire.",
                    p, MessageTypeDefOf.RejectInput, false);
                return;
            }
            if (Session != null && !KeyBindingDefOf.QueueOrder.IsDownEvent && Session.Redirect(mark)) return;
            Job order = JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed(JobName), mark, parent);
            order.verbToUse = v;
            order.playerForced = true;
            order.endIfCantShootInMelee = true;
            p.jobs.TryTakeOrderedJob(order);
        }

        private sealed class Selector : Command_Toggle
        {
            public CompContinuousFire gun;
            public override IEnumerable<FloatMenuOption> RightClickFloatMenuOptions
            {
                get
                {
                    foreach (int span in new [] {30, 60, 90})
                        yield return new FloatMenuOption($"Firing sector   {span}°" + (gun.Arc == span ? "  ✓" : ""),
                            () => gun.SetArc(span));
                }
            }
        }

        internal IEnumerable<Gizmo> Controls()
        {
            Pawn p = Wielder;
            if (!Valid(p) || !NativeFire.Accepts(Primary)) yield break;
            yield return new Selector {
                gun = this, defaultLabel = "Continuous", icon = parent.def.uiIcon ?? TexCommand.Attack,
                defaultDesc = "Enable sustained fire for ordered attacks on hostile pawns. Fire at will still uses the normal mode. " +
                    "Accuracy falls while holding the trigger and turning. Stop with Cease fire or a new order. " +
                    $"Right-click to change the {arc}° sector. Changing the sector ends the current order.",
                isActive = () => Enabled, toggleAction = () => Select(!Enabled),
                groupKey = 140016, Order = -99
            };
            if (!enabled) yield break;
            if (Session != null)
            {
                yield return new Command_Action {
                    defaultLabel = "Cease fire", defaultDesc = "Release this trigger. Keep Continuous selected for the next order.",
                    icon = TexCommand.ClearPrioritizedWork, Order = -98, groupKey = 140017,
                    action = () => Session?.Cease()
                };
            }
            yield return new Command_Target {
                defaultLabel = Session == null ? $"Fire   {arc}°" : "Redirect",
                defaultDesc = "Select a hostile. On a kill, the gunner turns to the nearest bearing inside the marked sector. " +
                    "A new mark inside it keeps the trigger held. A mark outside requires fresh aim. " +
                    "Obstructions or allies across the firing lane stop the order. Stray shots can still hit bystanders.",
                icon = TexCommand.Attack, Order = -97, groupable = false,
                targetingParams = new TargetingParameters {
                    canTargetLocations = false, canTargetSelf = false, canTargetPawns = true,
                    canTargetBuildings = false, neverTargetIncapacitated = true,
                    validator = t => Valid(p) && FireSector.Hostile(p, t.Thing as Pawn)
                },
                action = t => {
                    if (Valid(p) && Enabled && FireSector.Hostile(p, t.Thing as Pawn)) Primary.OrderForceTarget(t);
                },
                onUpdate = t => {
                    if (Valid(p) && Enabled && p.Map == Find.CurrentMap)
                        FireSector.Preview(p, t, Session, Primary.EffectiveRange, arc);
                }
            };
        }
    }

    // 1.7's equipment tracker enumerates CompEquippable, not arbitrary gun
    // components. Forward our controls once on the actual pawn in both backends.
    [HarmonyPatch(typeof(Pawn), nameof(Pawn.GetGizmos))]
    internal static class ContinuousControls
    {
        static void Postfix(Pawn __instance, ref IEnumerable<Gizmo> __result)
        {
            if (__instance.Drafted && __instance.equipment?.Primary?.TryGetComp<CompContinuousFire>() is CompContinuousFire mode)
                __result = Add(__result, mode);
        }

        static IEnumerable<Gizmo> Add(IEnumerable<Gizmo> original, CompContinuousFire mode)
        {
            foreach (Gizmo gizmo in original) yield return gizmo;
            foreach (Gizmo gizmo in mode.Controls()) yield return gizmo;
        }
    }

    // CE performs its own melee check, then calls the same vanilla method.
    // AI, regular attacks, secondary verbs and weapons without this comp are untouched.
    [HarmonyPatch(typeof(Verb), nameof(Verb.OrderForceTarget))]
    internal static class ContinuousTargetOrder
    {
        static bool Prefix(Verb __instance, LocalTargetInfo __0)
        {
            if (!(__0.Thing is Pawn mark) || !(__instance.caster is Pawn p) || !p.Drafted || !p.IsColonistPlayerControlled) return true;
            var gun = p.equipment?.Primary?.TryGetComp<CompContinuousFire>();
            if (gun?.Enabled != true || gun.Primary != __instance || !NativeFire.Accepts(__instance)) return true;
            gun.Order(p, mark);
            return false;
        }
    }
}
