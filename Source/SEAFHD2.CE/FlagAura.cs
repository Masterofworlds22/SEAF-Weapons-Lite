using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;

namespace SEAFHD2.CE
{
    /// <summary>Marker on the planted holder only; carried flags grant no aura.</summary>
    public sealed class CompProperties_OneTrueFlagAura : CompProperties
    {
        public CompProperties_OneTrueFlagAura() { compClass = typeof(CompOneTrueFlagAura); }
    }

    public sealed class CompOneTrueFlagAura : ThingComp
    {
        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);
            // During loading, original-item/faction references may not yet have
            // resolved. The game LoadedGame owner reconciles them together.
            if (!respawningAfterLoad) parent.Map?.GetComponent<OneTrueFlagAuraMapComponent>()?.ReconcileNow();
        }

        public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish)
        {
            base.PostDeSpawn(map, mode);
            map?.GetComponent<OneTrueFlagAuraMapComponent>()?.ReconcileNow();
        }

        public override void PostDestroy(DestroyMode mode, Map previousMap)
        {
            base.PostDestroy(mode, previousMap);
            previousMap?.GetComponent<OneTrueFlagAuraMapComponent>()?.ReconcileNow();
        }
    }

    public static class OneTrueFlagAura
    {
        public const string HediffName = "SEAFHD2_OneTrueFlagAura";
        public const string FlagName = "SEAFHD2_Melee_CQC_1_Def";
        public const string HolderName = "SEAFHD2_PlantedOneTrueFlag";
        public const float Radius = 12f;
        public const float SuppressabilityFactor = 0f;
        public const float PainFactor = .7f;
        public const int RefreshIntervalTicks = 30;

        public static HediffDef AuraDef => DefDatabase<HediffDef>.GetNamedSilentFail(HediffName);

        public static bool EligiblePawn(Pawn pawn) => pawn != null && !pawn.Destroyed && !pawn.Dead
            && pawn.Spawned && pawn.Map != null && pawn.Faction != null && pawn.health?.hediffSet != null;

        public static bool ValidSource(Thing source)
        {
            if (source == null || source.Destroyed || !source.Spawned || source.Faction == null
                || source.def.defName != HolderName || source.TryGetComp<CompOneTrueFlagAura>() == null)
                return false;
            var holder = source as Building_FullPlantedFlag;
            ThingWithComps original = holder?.Original;
            return original != null && !original.Destroyed && original.def.defName == FlagName;
        }

        public static bool Friendly(Faction source, Faction recipient) => source != null && recipient != null
            && (source == recipient || source.RelationKindWith(recipient) == FactionRelationKind.Ally);

        public static bool Covers(Thing source, Pawn pawn) => ValidSource(source) && EligiblePawn(pawn)
            && source.Map == pawn.Map && Friendly(source.Faction, pawn.Faction)
            && source.Position.DistanceToSquared(pawn.Position) <= Radius * Radius;

        /// <summary>Live same-map geometry/faction check, with no health writes.</summary>
        public static bool IsAffected(Pawn pawn)
        {
            if (!EligiblePawn(pawn)) return false;
            ThingDef holder = DefDatabase<ThingDef>.GetNamedSilentFail(HolderName);
            if (holder == null) return false;
            List<Thing> sources = pawn.Map.listerThings.ThingsOfDef(holder);
            for (int i = 0; i < sources.Count; ++i)
                if (Covers(sources[i], pawn)) return true;
            return false;
        }

        public static bool HasAppliedAura(Pawn pawn)
        {
            HediffDef definition = AuraDef;
            return definition != null && pawn?.health?.hediffSet?.GetFirstHediffOfDef(definition) != null;
        }

        internal static void SetMembership(Pawn pawn, bool wanted)
        {
            HediffDef definition = AuraDef;
            if (definition == null || pawn?.health?.hediffSet == null) return;
            List<Hediff> hediffs = pawn.health.hediffSet.hediffs;
            Hediff keep = null;
            List<Hediff> remove = null;
            for (int i = 0; i < hediffs.Count; ++i)
            {
                Hediff condition = hediffs[i];
                if (condition.def != definition) continue;
                if (wanted && keep == null) { keep = condition; continue; }
                if (remove == null) remove = new List<Hediff>();
                remove.Add(condition);
            }
            // Native Add/RemoveHediff owns pain/capacity/stat invalidation and
            // resulting native health transitions. Never rewrite cached pain.
            if (remove != null)
                for (int i = 0; i < remove.Count; ++i) pawn.health.RemoveHediff(remove[i]);
            if (wanted && keep == null) pawn.health.AddHediff(definition);
        }

        public static void RefreshPawn(Pawn pawn) => SetMembership(pawn, IsAffected(pawn));

        internal static void ReconcileLoadedGame()
        {
            var visited = new HashSet<Pawn>();
            if (Find.Maps != null)
                for (int i = 0; i < Find.Maps.Count; ++i)
                {
                    Map map = Find.Maps[i];
                    map.GetComponent<OneTrueFlagAuraMapComponent>().ReconcileNow();
                    IReadOnlyList<Pawn> pawns = map.mapPawns.AllPawnsSpawned;
                    for (int j = 0; j < pawns.Count; ++j) visited.Add(pawns[j]);
                }
            // A saved caravan/unspawned pawn must not retain the map-only buff.
            // This world scan runs once on load, never every map refresh.
            if (Find.WorldPawns != null)
            {
                List<Pawn> pawns = Find.WorldPawns.AllPawnsAliveOrDead;
                for (int i = 0; i < pawns.Count; ++i)
                    if (visited.Add(pawns[i])) RefreshPawn(pawns[i]);
            }
        }
    }

    /// <summary>
    /// Derived union membership, never a saved second source of truth. Ordinary
    /// movement/diplomacy settles within thirty ticks; source removal, pawn
    /// despawn/faction changes and load have explicit immediate reconciliation.
    /// </summary>
    public sealed class OneTrueFlagAuraMapComponent : MapComponent
    {
        readonly HashSet<Pawn> affected = new HashSet<Pawn>();
        readonly List<Pawn> previous = new List<Pawn>();
        readonly List<Pawn> pawns = new List<Pawn>();
        readonly List<Thing> sources = new List<Thing>();
        bool reconciling, dirty = true;
        int nextRefreshTick;

        public OneTrueFlagAuraMapComponent(Map map) : base(map) { }

        public override void MapComponentTick()
        {
            if (dirty || Find.TickManager.TicksGame >= nextRefreshTick) ReconcileNow();
        }

        public void ReconcileNow()
        {
            if (reconciling) { dirty = true; return; }
            if (map?.mapPawns == null || map.listerThings == null) return;
            reconciling = true; dirty = false;
            try
            {
                previous.Clear(); previous.AddRange(affected); affected.Clear();
                pawns.Clear(); pawns.AddRange(map.mapPawns.AllPawnsSpawned);
                sources.Clear();
                ThingDef holder = DefDatabase<ThingDef>.GetNamedSilentFail(OneTrueFlagAura.HolderName);
                if (holder != null)
                {
                    List<Thing> candidates = map.listerThings.ThingsOfDef(holder);
                    for (int i = 0; i < candidates.Count; ++i)
                        if (OneTrueFlagAura.ValidSource(candidates[i])) sources.Add(candidates[i]);
                }
                for (int i = 0; i < pawns.Count; ++i)
                {
                    Pawn pawn = pawns[i]; bool covered = false;
                    if (OneTrueFlagAura.EligiblePawn(pawn))
                        for (int j = 0; j < sources.Count; ++j)
                            if (OneTrueFlagAura.Covers(sources[j], pawn)) { covered = true; break; }
                    OneTrueFlagAura.SetMembership(pawn, covered);
                    if (covered) affected.Add(pawn);
                }
                for (int i = 0; i < previous.Count; ++i)
                {
                    Pawn pawn = previous[i];
                    // Preserve a valid new-map aura if another map already
                    // reconciled a transferred pawn before this map did.
                    if (!affected.Contains(pawn) && !OneTrueFlagAura.IsAffected(pawn))
                        OneTrueFlagAura.SetMembership(pawn, false);
                }
                nextRefreshTick = (Find.TickManager?.TicksGame ?? 0) + OneTrueFlagAura.RefreshIntervalTicks;
            }
            finally { reconciling = false; }
        }

        public override void MapRemoved()
        {
            previous.Clear(); previous.AddRange(affected);
            for (int i = 0; i < previous.Count; ++i)
            {
                Pawn pawn = previous[i];
                if (pawn?.Map == map || !OneTrueFlagAura.IsAffected(pawn))
                    OneTrueFlagAura.SetMembership(pawn, false);
            }
            affected.Clear(); previous.Clear(); pawns.Clear(); sources.Clear();
            base.MapRemoved();
        }
    }

    public sealed class OneTrueFlagAuraGameComponent : GameComponent
    {
        public OneTrueFlagAuraGameComponent(Game game) { }
        public override void LoadedGame() { OneTrueFlagAura.ReconcileLoadedGame(); }
        public override void StartedNewGame() { OneTrueFlagAura.ReconcileLoadedGame(); }
    }

    [HarmonyPatch(typeof(Pawn), nameof(Pawn.DeSpawn))]
    public static class OneTrueFlagAuraPawnDespawn
    {
        public static void Postfix(Pawn __instance) { OneTrueFlagAura.SetMembership(__instance, false); }
    }

    [HarmonyPatch(typeof(Pawn), nameof(Pawn.SetFaction))]
    public static class OneTrueFlagAuraPawnFaction
    {
        public static void Postfix(Pawn __instance) { OneTrueFlagAura.RefreshPawn(__instance); }
    }

    [HarmonyPatch(typeof(Pawn), nameof(Pawn.SpawnSetup))]
    public static class OneTrueFlagAuraPawnSpawn
    {
        public static void Postfix(Pawn __instance, bool __1)
        {
            if (!__1) OneTrueFlagAura.RefreshPawn(__instance);
        }
    }
}
