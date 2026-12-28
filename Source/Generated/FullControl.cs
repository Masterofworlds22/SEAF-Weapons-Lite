using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CombatExtended;
using HarmonyLib;
using RimWorld;
using SEAFHD2.Core;
using UnityEngine;
using Verse;

namespace SEAFHD2.CE
{
    public sealed class FullControlReceipt : IExposable
    {
        public FullControlReceiptState State = new FullControlReceiptState();
        public void ExposeData()
        {
            Scribe_Values.Look(ref State.RawApplied, "rawApplied");
            Scribe_Values.Look(ref State.Closed, "closed");
            Scribe_Values.Look(ref State.Attempted, "attempted");
            Scribe_Values.Look(ref State.LegacyContributed, "legacyContributed");
            Scribe_Collections.Look(ref State.Contacts, "contacts", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit) State.Contacts ??= new HashSet<int>();
        }
    }
    public sealed class FullControlVictim : IExposable
    {
        public FullControlState State = new FullControlState();
        public Dictionary<long, FullControlReceipt> Receipts = new Dictionary<long, FullControlReceipt>();
        public HashSet<string> BankIds = new HashSet<string>();
        private List<long> workingKeys;
        private List<FullControlReceipt> workingValues;
        public void ExposeData()
        {
            Scribe_Values.Look(ref State.Buildup, "newBuildup");
            Scribe_Values.Look(ref State.LastHitTick, "lastHitTick", -1);
            Scribe_Values.Look(ref State.LastUpdateTick, "lastUpdateTick", -1);
            Scribe_Values.Look(ref State.RecoveryUntil, "recoveryUntil");
            Scribe_Values.Look(ref State.ObservedNativeStun, "observedNativeStun");
            Scribe_Values.Look(ref State.LastObservedTick, "lastObservedTick", -1);
            Scribe_Values.Look(ref State.LastAcceptedEvent, "lastAcceptedEvent");
            Scribe_Collections.Look(ref BankIds, "registeredBankIds", LookMode.Value);
            Scribe_Collections.Look(ref Receipts, "sourceEvents", LookMode.Value, LookMode.Deep, ref workingKeys, ref workingValues);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            { Receipts ??= new Dictionary<long, FullControlReceipt>(); BankIds ??= new HashSet<string>(); }
        }
    }
    public sealed class FullControlEvent : IExposable
    {
        public long Serial;
        public Thing SourceThing;
        public HashSet<int> ActiveChildren = new HashSet<int>();
        public List<Thing> ChildReferences = new List<Thing>();
        public int LastTouchedTick;
        public int CompletedAtTick = -1;
        public bool ExplicitlyOpen;
        public void ExposeData()
        {
            Scribe_Values.Look(ref Serial, "serial");
            Scribe_References.Look(ref SourceThing, "sourceThing");
            Scribe_Collections.Look(ref ActiveChildren, "activeChildren", LookMode.Value);
            Scribe_Collections.Look(ref ChildReferences, "childReferences", LookMode.Reference);
            Scribe_Values.Look(ref LastTouchedTick, "lastTouchedTick");
            Scribe_Values.Look(ref CompletedAtTick, "completedAtTick", -1);
            Scribe_Values.Look(ref ExplicitlyOpen, "explicitlyOpen");
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            { ActiveChildren ??= new HashSet<int>(); ChildReferences ??= new List<Thing>(); }
        }
    }

    /// <summary>One saved target-owned gate, shared by new control and retained arc/concussion sources.</summary>
    public sealed class FullControlGameComponent : GameComponent
    {
        private long serial;
        private Dictionary<Pawn, FullControlVictim> victims = new Dictionary<Pawn, FullControlVictim>();
        private Dictionary<long, FullControlEvent> events = new Dictionary<long, FullControlEvent>();
        private List<Pawn> victimKeys;
        private List<FullControlVictim> victimValues;
        private List<long> eventKeys;
        private List<FullControlEvent> eventValues;
        private bool reconcilingLoad;
        public FullControlGameComponent(Game game) { }
        private static int Tick => Find.TickManager.TicksGame;
        public long NextSerial() => ++serial;
        public void ReserveAbove(long previousSerial) { if (previousSerial > serial) serial = previousSerial; }
        public FullControlVictim Record(Pawn pawn)
        {
            if (!victims.TryGetValue(pawn, out FullControlVictim result)) victims[pawn] = result = new FullControlVictim();
            return result;
        }
        public bool TryRecord(Pawn pawn, out FullControlVictim record) => victims.TryGetValue(pawn, out record);
        public FullControlEvent Event(long eventSerial)
        {
            if (eventSerial <= 0) throw new ArgumentOutOfRangeException(nameof(eventSerial));
            ReserveAbove(eventSerial);
            if (!events.TryGetValue(eventSerial, out FullControlEvent result))
                events[eventSerial] = result = new FullControlEvent { Serial = eventSerial, LastTouchedTick = Tick };
            result.LastTouchedTick = Tick;
            return result;
        }
        public long EventForThing(Thing source)
        {
            if (source == null) return NextSerial();
            FullControlEvent existing = events.Values.FirstOrDefault(value => value.SourceThing == source);
            if (existing != null) { existing.LastTouchedTick = Tick; return existing.Serial; }
            long result = NextSerial();
            Event(result).SourceThing = source;
            return result;
        }
        public void OpenEvent(long eventSerial) { Event(eventSerial).ExplicitlyOpen = true; }
        public void RegisterChild(long eventSerial, Thing child)
        {
            if (child == null || eventSerial <= 0) return;
            FullControlEvent record = Event(eventSerial);
            if (record.ActiveChildren.Add(child.thingIDNumber)) record.ChildReferences.Add(child);
            record.CompletedAtTick = -1;
        }
        public void EndChild(long eventSerial, int childId)
        {
            if (eventSerial <= 0 || !events.TryGetValue(eventSerial, out FullControlEvent record)) return;
            record.ActiveChildren.Remove(childId);
            record.ChildReferences.RemoveAll(thing => thing == null || thing.thingIDNumber == childId);
            if (record.ActiveChildren.Count == 0 && !record.ExplicitlyOpen) record.CompletedAtTick = Tick;
        }
        public void CompleteEvent(long eventSerial)
        {
            if (eventSerial <= 0) return;
            FullControlEvent record = Event(eventSerial);
            record.ExplicitlyOpen = false;
            if (record.ActiveChildren.Count == 0) record.CompletedAtTick = Tick;
        }
        private void ClearBanks(Pawn target, FullControlVictim record)
        {
            record.State.ClearBank(Tick);
            Current.Game.GetComponent<EnergyControlGameComponent>()?.ClearLegacyBank(target);
        }
        public void ObserveNative(Pawn target)
        {
            if (target == null || target.Destroyed || target.Dead || target.stances?.stunner == null) return;
            bool active = target.stances.stunner.Stunned;
            if (!active && !victims.ContainsKey(target)) return;
            FullControlVictim record = Record(target);
            if (record.State.ObserveNative(Tick, active)) ClearBanks(target, record);
        }
        public bool GateOpen(Pawn target, bool allowDowned = false)
        {
            if (target == null || target.Destroyed || target.Dead || (!allowDowned && target.Downed) || target.stances?.stunner == null) return false;
            ObserveNative(target);
            return Record(target).State.GateOpen(Tick, target.stances.stunner.Stunned);
        }
        private FullControlReceipt Receipt(Pawn target, long eventSerial)
        {
            Event(eventSerial);
            FullControlVictim record = Record(target);
            if (!record.Receipts.TryGetValue(eventSerial, out FullControlReceipt receipt))
                record.Receipts[eventSerial] = receipt = new FullControlReceipt();
            return receipt;
        }
        public bool Contribute(Pawn target, Thing source, long eventSerial, int contactId, float rawContribution, float rawCap)
        {
            if (eventSerial <= 0 || target == null || target.Destroyed || target.Dead || target.Downed || target.stances?.stunner == null) return false;
            FullControlVictim victim = Record(target);
            victim.BankIds.Add("new-shared");
            FullControlReceipt receipt = Receipt(target, eventSerial);
            float delta = receipt.State.Claim(contactId, rawContribution, rawCap, GateOpen(target));
            if (delta <= 0) return false;
            if (!victim.State.Contribute(Tick, delta, target.BodySize, target.stances.stunner.Stunned)) return false;
            receipt.State.Closed = true;
            int duration = target.RaceProps.IsMechanoid ? 60 : 120;
            return TryStun(target, source, eventSerial, duration);
        }
        public bool ClaimLegacy(Pawn target, long eventSerial)
        {
            if (eventSerial <= 0 || target == null || target.Destroyed || target.Dead || target.Downed || target.stances?.stunner == null) return false;
            FullControlVictim record = Record(target);
            record.BankIds.Add("legacy-arc");
            FullControlReceipt receipt = Receipt(target, eventSerial);
            if (receipt.State.LegacyContributed || receipt.State.Closed) return false;
            receipt.State.LegacyContributed = true;
            if (!GateOpen(target)) { receipt.State.Closed = true; return false; }
            return true;
        }
        public bool TryStun(Pawn target, Thing source, long eventSerial, int requestedTicks, bool allowDowned = false)
        {
            if (eventSerial <= 0 || target == null || target.Destroyed || target.Dead || target.stances?.stunner == null) return false;
            FullControlReceipt receipt = Receipt(target, eventSerial);
            if (receipt.State.Attempted) return false;
            // Commit the attempt before entering native callbacks, including a refused attempt.
            receipt.State.Attempted = receipt.State.Closed = true;
            if (requestedTicks <= 0 || !GateOpen(target, allowDowned)) return false;
            target.stances.stunner.StunFor(requestedTicks, source, addBattleLog: false, showMote: true);
            if (!target.stances.stunner.Stunned) return false;
            FullControlVictim record = Record(target);
            record.State.AcceptNativeStun(Tick, eventSerial);
            ClearBanks(target, record);
            return true;
        }
        public DamageWorker.DamageResult ApplyNativeStunDamage(Pawn target, DamageInfo packet, long eventSerial)
        {
            var empty = new DamageWorker.DamageResult();
            if (eventSerial <= 0 || target == null || target.Destroyed || target.Dead || target.stances?.stunner == null) return empty;
            FullControlReceipt receipt = Receipt(target, eventSerial);
            if (receipt.State.Attempted) return empty;
            receipt.State.Attempted = receipt.State.Closed = true;
            if (!GateOpen(target)) return empty;
            // Preserve CE's actual native critical-stun packet and its eligibility,
            // duration and resistance. Only its entry is gated; no guessed timing.
            DamageWorker.DamageResult result = target.TakeDamage(packet);
            if (target.stances.stunner.Stunned)
            {
                FullControlVictim record = Record(target);
                record.State.AcceptNativeStun(Tick, eventSerial);
                ClearBanks(target, record);
            }
            return result;
        }
        public void Forget(Pawn target)
        {
            if (target != null) victims.Remove(target);
        }
        public override void ExposeData()
        {
            Scribe_Values.Look(ref serial, "SEAFHD2_fullControlSerial");
            ControlRecords.Look(ref victims, "SEAFHD2_fullControlVictims", ref victimKeys, ref victimValues);
            Scribe_Collections.Look(ref events, "SEAFHD2_fullControlEvents", LookMode.Value, LookMode.Deep, ref eventKeys, ref eventValues);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                victims ??= new Dictionary<Pawn, FullControlVictim>();
                events ??= new Dictionary<long, FullControlEvent>();
                reconcilingLoad = true;
            }
        }
        public override void GameComponentTick()
        {
            // Reconciliation happens after native load initialization. Existing
            // recovery deadlines are left untouched; active stun is never replayed.
            if (reconcilingLoad)
            {
                reconcilingLoad = false;
                foreach (Pawn target in victims.Keys.Where(pawn => pawn != null && !pawn.Destroyed && !pawn.Dead).ToList()) ObserveNative(target);
            }
            if (Tick % 60 != 0) return;
            foreach (Pawn target in victims.Keys.ToList())
            {
                if (target == null || target.Destroyed || target.Dead) { victims.Remove(target); continue; }
                ObserveNative(target);
                victims[target].State.Advance(Tick);
            }
            foreach (FullControlEvent record in events.Values)
            {
                record.ChildReferences.RemoveAll(thing => thing == null || thing.Destroyed);
                record.ActiveChildren = new HashSet<int>(record.ChildReferences.Select(thing => thing.thingIDNumber));
                if (record.SourceThing?.Destroyed == true) record.SourceThing = null;
                // Every accepted control source is bounded to <=720 ticks. An
                // abandoned explicitly-open transaction cannot leak forever.
                if (record.ExplicitlyOpen && record.ActiveChildren.Count == 0 && Tick - record.LastTouchedTick > 3600)
                    record.ExplicitlyOpen = false;
                if (record.ActiveChildren.Count == 0 && !record.ExplicitlyOpen && record.CompletedAtTick < 0)
                    record.CompletedAtTick = record.LastTouchedTick;
            }
            // Retain completed receipts for ten seconds beyond the final child.
            // Active registered children protect receipt state across long flight/save.
            List<long> expired = events.Where(pair => pair.Value.ActiveChildren.Count == 0 && !pair.Value.ExplicitlyOpen &&
                Tick - Math.Max(pair.Value.CompletedAtTick, pair.Value.LastTouchedTick) > 600).Select(pair => pair.Key).ToList();
            foreach (long eventSerial in expired)
            {
                events.Remove(eventSerial);
                foreach (FullControlVictim victim in victims.Values) victim.Receipts.Remove(eventSerial);
            }
        }
    }

    public sealed class PrimaryDamageFrame
    {
        public PrimaryInjuryObservation Observation;
        public bool IsClaimedPrimary;
        public bool SawSharpPenetration;
        public float LastSharpPenetration;
        public readonly Dictionary<BodyPartRecord, bool> QualifiedArmorParts = new Dictionary<BodyPartRecord, bool>();
    }
    public sealed class PrimaryInjuryObservation : IDisposable
    {
        internal readonly Thing Victim;
        internal readonly DamageDef ExpectedDamage;
        internal readonly ThingDef ExpectedWeapon;
        internal readonly long Serial;
        internal readonly Thing Source;
        internal readonly float RawContribution;
        internal readonly float RawCap;
        internal readonly int ContactId;
        internal readonly PrimaryInjuryKind Kind;
        internal PrimaryDamageFrame ClaimedFrame;
        internal bool Faulted;
        private bool disposed;
        public bool PositivePrimarySharpInjury { get; internal set; }
        public bool PositivePrimaryBluntInjury { get; internal set; }
        public bool ShieldAbsorbed { get; internal set; }
        public float PostArmorDamage { get; internal set; }
        public float ResidualSharpAP { get; internal set; }
        public bool ResidualSharpAPObserved { get; internal set; }
        public bool Qualified => Kind == PrimaryInjuryKind.Sharp ? PositivePrimarySharpInjury : PositivePrimaryBluntInjury;
        public bool StunAccepted { get; private set; }
        internal PrimaryInjuryObservation(Thing victim, DamageDef damage, ThingDef weapon, long serial, Thing source,
            float rawContribution, float rawCap, int contactId, PrimaryInjuryKind kind)
        {
            Victim = victim; ExpectedDamage = damage; ExpectedWeapon = weapon; Serial = serial; Source = source;
            RawContribution = rawContribution; RawCap = rawCap; ContactId = contactId; Kind = kind;
        }
        internal bool Matches(Thing victim, DamageInfo dinfo) => victim == Victim && dinfo.Def == ExpectedDamage &&
            dinfo.Weapon == ExpectedWeapon && (Source == null || dinfo.Instigator == Source);
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            FullControl.PopObservation(this);
            if (!Faulted && Qualified && RawContribution > 0 && Victim is Pawn pawn)
                StunAccepted = FullControl.Component?.Contribute(pawn, Source, Serial, ContactId, RawContribution, RawCap) ?? false;
        }
    }

    public static class FullControl
    {
        [ThreadStatic] private static Stack<PrimaryInjuryObservation> observations;
        [ThreadStatic] private static Stack<PrimaryDamageFrame> frames;
        [ThreadStatic] private static Stack<long> sourceEvents;
        public static FullControlGameComponent Component => Current.Game?.GetComponent<FullControlGameComponent>();
        public static long NextSerial() => Component?.NextSerial() ?? 0;
        public static long CurrentSourceEvent => sourceEvents?.Count > 0 ? sourceEvents.Peek() : 0;
        public static bool HasPrimaryObservation(Thing victim, DamageInfo dinfo) =>
            observations?.Count > 0 && observations.Peek().Matches(victim, dinfo);
        public static PrimaryInjuryObservation BeginPrimaryObservation(Thing victim, DamageDef damageDef, ThingDef projectileDef,
            long serial, Thing source, float rawContribution = 0, float rawVictimEventCap = 1, int contactId = 0,
            PrimaryInjuryKind injuryKind = PrimaryInjuryKind.Sharp)
        {
            if (serial <= 0) serial = CurrentSourceEvent > 0 ? CurrentSourceEvent : NextSerial();
            var result = new PrimaryInjuryObservation(victim, damageDef, projectileDef, serial, source,
                rawContribution, rawVictimEventCap, contactId, injuryKind);
            (observations ??= new Stack<PrimaryInjuryObservation>()).Push(result);
            return result;
        }
        internal static void PopObservation(PrimaryInjuryObservation observation)
        {
            if (observations?.Count > 0 && observations.Peek() == observation) observations.Pop();
            else Log.ErrorOnce("[SEAF HD2] Primary-injury observation nesting was invalid; rejecting this control event.", 0x51AF3201);
        }
        internal static PrimaryDamageFrame EnterPrimary(DamageInfo info, Thing victim)
        {
            if (observations == null || observations.Count == 0) return null;
            PrimaryInjuryObservation observation = observations.Peek();
            var frame = new PrimaryDamageFrame { Observation = observation };
            if (observation.ClaimedFrame == null && observation.Matches(victim, info))
            { observation.ClaimedFrame = frame; frame.IsClaimedPrimary = true; }
            (frames ??= new Stack<PrimaryDamageFrame>()).Push(frame);
            return frame;
        }
        internal static void ExitPrimary(PrimaryDamageFrame frame, Exception exception)
        {
            if (frame == null) return;
            if (exception != null) frame.Observation.Faulted = true;
            if (frames?.Count > 0 && frames.Peek() == frame) frames.Pop();
        }
        internal static void ObserveArmor(DamageInfo original, Pawn victim, DamageInfo after, bool shieldAbsorbed)
        {
            if (frames?.Count <= 0 || frames == null) return;
            PrimaryDamageFrame frame = frames.Peek();
            if (!frame.IsClaimedPrimary || !frame.Observation.Matches(victim, original)) return;
            if (shieldAbsorbed) frame.Observation.ShieldAbsorbed = true;
            if (after.HitPart == null) return;
            DamageArmorCategoryDef expected = frame.Observation.Kind == PrimaryInjuryKind.Sharp
                ? DamageArmorCategoryDefOf.Sharp : DamageDefOf.Blunt.armorCategory;
            bool qualified = !shieldAbsorbed && after.Amount > 0 &&
                after.Def == original.Def && original.Def.armorCategory == expected && after.Def.armorCategory == expected;
            frame.QualifiedArmorParts[after.HitPart] = qualified;
            if (qualified)
            {
                frame.Observation.PostArmorDamage = after.Amount;
                if (expected == DamageArmorCategoryDefOf.Sharp && frame.SawSharpPenetration)
                {
                    frame.Observation.ResidualSharpAPObserved = true;
                    frame.Observation.ResidualSharpAP = Math.Max(0, frame.LastSharpPenetration);
                }
            }
        }
        internal static void BeginArmor(DamageInfo original, Pawn victim)
        {
            if (frames == null || frames.Count == 0) return;
            PrimaryDamageFrame frame = frames.Peek();
            if (!frame.IsClaimedPrimary || !frame.Observation.Matches(victim, original)) return;
            frame.SawSharpPenetration = false;
            frame.LastSharpPenetration = 0;
        }
        internal static void ObservePenetration(DamageDef damage, float remainingAP)
        {
            if (frames == null || frames.Count == 0) return;
            PrimaryDamageFrame frame = frames.Peek();
            if (!frame.IsClaimedPrimary || frame.Observation.Kind != PrimaryInjuryKind.Sharp ||
                damage != frame.Observation.ExpectedDamage || damage?.armorCategory != DamageArmorCategoryDefOf.Sharp) return;
            frame.SawSharpPenetration = true;
            frame.LastSharpPenetration = float.IsNaN(remainingAP) || float.IsInfinity(remainingAP) ? 0 : remainingAP;
        }
        internal static void ObserveFinalInjury(Pawn pawn, DamageInfo info, float actualInjury)
        {
            if (frames == null || frames.Count == 0 || actualInjury <= 0 || float.IsNaN(actualInjury) || float.IsInfinity(actualInjury)) return;
            PrimaryDamageFrame frame = frames.Peek();
            PrimaryInjuryObservation observation = frame.Observation;
            if (!frame.IsClaimedPrimary || !observation.Matches(pawn, info) || info.HitPart == null ||
                !frame.QualifiedArmorParts.TryGetValue(info.HitPart, out bool passed) || !passed) return;
            if (observation.Kind == PrimaryInjuryKind.Sharp && info.Def.armorCategory == DamageArmorCategoryDefOf.Sharp)
                observation.PositivePrimarySharpInjury = true;
            if (observation.Kind == PrimaryInjuryKind.Blunt && info.Def.armorCategory == DamageDefOf.Blunt.armorCategory)
                observation.PositivePrimaryBluntInjury = true;
        }
        public static void OpenEvent(long serial) => Component?.OpenEvent(serial);
        public static void CompleteEvent(long serial) => Component?.CompleteEvent(serial);
        public static void RegisterEventProjectile(long serial, Thing projectile) => Component?.RegisterChild(serial, projectile);
        public static void EndEventProjectile(long serial, int projectileId) => Component?.EndChild(serial, projectileId);
        public static bool GateOpen(Pawn target) => Component?.GateOpen(target) ?? false;
        public static bool Contribute(Pawn target, Thing source, long serial, int contactId, float rawContribution, float rawVictimEventCap = 1)
            => Component?.Contribute(target, source, serial, contactId, rawContribution, rawVictimEventCap) ?? false;
        public static bool TryLegacyStun(Pawn target, Thing source, long serial, int requestedTicks)
            => Component?.TryStun(target, source, serial, requestedTicks) ?? false;
        public static bool TryDirectLegacyStun(Pawn target, Thing source, long serial, int requestedTicks)
            => Component?.TryStun(target, source, serial, requestedTicks, allowDowned: true) ?? false;
        public static DamageWorker.DamageResult ApplyNativeStunDamage(Pawn target, DamageInfo packet, long serial)
            => Component?.ApplyNativeStunDamage(target, packet, serial) ?? new DamageWorker.DamageResult();
        public static IDisposable BeginSourceEvent(long serial)
        {
            (sourceEvents ??= new Stack<long>()).Push(serial);
            return new SourceEventScope(serial);
        }
        private sealed class SourceEventScope : IDisposable
        {
            private readonly long serial;
            private bool disposed;
            public SourceEventScope(long value) { serial = value; }
            public void Dispose()
            {
                if (disposed) return; disposed = true;
                if (sourceEvents?.Count > 0 && sourceEvents.Peek() == serial) sourceEvents.Pop();
            }
        }
    }

    /// <summary>Observe the real primary injury call, excluding nested deflection/secondary damage.</summary>
    [HarmonyPatch(typeof(DamageWorker_AddInjury), nameof(DamageWorker_AddInjury.Apply))]
    public static class FullControlPrimaryCallObservation
    {
        public static void Prefix(DamageInfo __0, Thing __1, out PrimaryDamageFrame __state) =>
            __state = FullControl.EnterPrimary(__0, __1);
        public static Exception Finalizer(Exception __exception, PrimaryDamageFrame __state)
        { FullControl.ExitPrimary(__state, __exception); return __exception; }
    }
    [HarmonyPatch(typeof(ArmorUtilityCE), nameof(ArmorUtilityCE.GetAfterArmorDamage))]
    public static class FullControlArmorObservation
    {
        public static void Prefix(DamageInfo originalDinfo, Pawn pawn) => FullControl.BeginArmor(originalDinfo, pawn);
        public static void Postfix(DamageInfo originalDinfo, Pawn pawn, bool shieldAbsorbed, DamageInfo __result) =>
            FullControl.ObserveArmor(originalDinfo, pawn, __result, shieldAbsorbed);
    }
    [HarmonyPatch(typeof(ArmorUtilityCE), "TryPenetrateArmor")]
    public static class FullControlResidualPenetrationObservation
    {
        // Native CE leaves DamageInfo.ArmorPenetrationInt unchanged. The actual
        // outgoing penetration is its private ref penAmount after each real layer.
        public static void Postfix(DamageDef __0, float __2) => FullControl.ObservePenetration(__0, __2);
    }
    [HarmonyPatch(typeof(DamageWorker_AddInjury), "FinalizeAndAddInjury", new Type[]
        { typeof(Pawn), typeof(float), typeof(DamageInfo), typeof(DamageWorker.DamageResult) })]
    public static class FullControlActualInjuryObservation
    {
        public static void Postfix(Pawn __0, DamageInfo __2, float __result) => FullControl.ObserveFinalInjury(__0, __2, __result);
    }
    [HarmonyPatch]
    public static class FullControlNativeStunObservation
    {
        private static readonly AccessTools.FieldRef<StunHandler, Pawn> owner = AccessTools.FieldRefAccess<StunHandler, Pawn>("parentPawn");
        public static IEnumerable<MethodBase> TargetMethods() => AccessTools.GetDeclaredMethods(typeof(StunHandler))
            .Where(method => method.Name == nameof(StunHandler.StunFor) || method.Name == "StunHandlerTick" || method.Name == "StopStun");
        public static void Postfix(StunHandler __instance) => FullControl.Component?.ObserveNative(owner(__instance));
    }
}
