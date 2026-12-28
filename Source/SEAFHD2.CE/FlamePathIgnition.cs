using System;
using System.Collections.Generic;
using System.Linq;
using CombatExtended;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace SEAFHD2.CE
{
    /// <summary>Opt-in gameplay addition: deposit native fuel along actual traveled cells.</summary>
    public sealed class CompProperties_FlamePathIgnition : CompProperties
    {
        public float safeDistance = 2f;
        public string fuelDefName = "FilthPrometheum";
        public float fireSize = .2f;
        public int refreshTicks = 30;
        public float maxRange = 14f;
        public CompProperties_FlamePathIgnition() { compClass = typeof(CompFlamePathIgnition); }
    }

    public sealed class FlamePathIgnitionRecord
    {
        public IntVec3 Cell;
        public int Tick, ProjectileId;
        public Thing Weapon, Instigator, Blocker;
        public Vector3 Origin, SegmentStart, SegmentEnd;
        public string Outcome;
        public bool DepositedFuel;
        public int NewFireCount;
        public int FuelId = -1, IgnitionTick = -1;
        public Fire CreatedFire;
        public bool AwaitingIgnition;
        public bool Success => DepositedFuel && NewFireCount > 0;
    }

    public sealed class FlamePathPendingIgnition : IExposable
    {
        public Thing Fuel, Instigator, Weapon;
        public IntVec3 Cell;
        public int ProjectileId, Tick;
        public Vector3 Origin, SegmentStart, SegmentEnd;
        public float FireSize;
        public FlamePathIgnitionRecord Record;
        public FlamePathPendingIgnition() { }
        public void ExposeData()
        {
            Scribe_References.Look(ref Fuel, "fuel");
            Scribe_References.Look(ref Instigator, "instigator");
            Scribe_References.Look(ref Weapon, "weapon");
            Scribe_Values.Look(ref Cell, "cell");
            Scribe_Values.Look(ref ProjectileId, "projectileId");
            Scribe_Values.Look(ref Tick, "depositedTick");
            Scribe_Values.Look(ref Origin, "origin");
            Scribe_Values.Look(ref SegmentStart, "segmentStart");
            Scribe_Values.Look(ref SegmentEnd, "segmentEnd");
            Scribe_Values.Look(ref FireSize, "fireSize", .2f);
        }
        public void RestoreRecord()
        {
            Record = new FlamePathIgnitionRecord { Cell = Cell, Tick = Tick, ProjectileId = ProjectileId,
                Weapon = Weapon, Instigator = Instigator, Origin = Origin, SegmentStart = SegmentStart, SegmentEnd = SegmentEnd,
                DepositedFuel = true, FuelId = Fuel?.thingIDNumber ?? -1, AwaitingIgnition = true, Outcome = "deposited" };
        }
    }

    public sealed class FlamePathNativeIgnitionState
    {
        internal FlamePathIgnitionMapComponent Manager;
        internal FlamePathPendingIgnition Pending;
        internal HashSet<Fire> Before;
        internal bool Succeeded, Completed;
    }

    /// <summary>
    /// Shared cell throttle and bounded observational history. Fuel and Fire are
    /// ordinary native things and save themselves; this transient throttle never
    /// reapplies an effect during load. Existing fuel/fire also prevents stacking.
    /// </summary>
    public sealed class FlamePathIgnitionMapComponent : MapComponent
    {
        private const int Capacity = 4096;
        private readonly Dictionary<IntVec3, int> refreshAfter = new Dictionary<IntVec3, int>();
        private readonly List<FlamePathIgnitionRecord> history = new List<FlamePathIgnitionRecord>();
        private readonly Dictionary<int, FlamePathPendingIgnition> pending = new Dictionary<int, FlamePathPendingIgnition>();
        private List<FlamePathPendingIgnition> pendingSave;
        public static event Action<FlamePathIgnitionRecord> IgnitionRecorded;
        public IReadOnlyList<FlamePathIgnitionRecord> AttemptDiagnostics => history;
        public int PendingIgnitionCount => pending.Count;
        public int TraversedCellCount { get; private set; }
        public int CandidateCellCount { get; private set; }
        public int AttemptCount { get; private set; }
        public int FuelDepositCount { get; private set; }
        public int FireStartCount { get; private set; }
        public int RefreshSuppressedCount { get; private set; }
        public int ExistingFuelSkippedCount { get; private set; }
        public int BlockerStopCount { get; private set; }
        public int DepositedCellCount => history.Where(h => h.DepositedFuel).Select(h => h.Cell).Distinct().Count();
        public int IgnitedCellCount => history.Where(h => h.NewFireCount > 0).Select(h => h.Cell).Distinct().Count();
        public FlamePathIgnitionMapComponent(Map map) : base(map) { }

        internal void Record(FlamePathIgnitionRecord record)
        {
            ++TraversedCellCount;
            if (record.Outcome != "safe-distance") ++CandidateCellCount;
            if (record.Outcome == "refresh-throttled") ++RefreshSuppressedCount;
            if (record.Outcome == "already-fueled-or-burning") ++ExistingFuelSkippedCount;
            if (record.Outcome == "native-blocker") ++BlockerStopCount;
            if (record.Outcome == "deposited" || record.Outcome == "native-filth-rejected") ++AttemptCount;
            if (record.DepositedFuel) ++FuelDepositCount;
            FireStartCount += record.NewFireCount;
            if (history.Count >= Capacity) history.RemoveAt(0);
            history.Add(record);
        }

        internal bool ClaimCell(IntVec3 cell, int ticks)
        {
            int now = Find.TickManager.TicksGame;
            if (refreshAfter.TryGetValue(cell, out int after) && after > now) return false;
            if (!refreshAfter.ContainsKey(cell) && refreshAfter.Count >= Capacity)
            {
                Prune(now);
                // Fail closed under an unusually large concurrent area. Never
                // evict a recent claim and thereby increase the ignition rate.
                if (refreshAfter.Count >= Capacity) return false;
            }
            refreshAfter[cell] = now + Math.Max(1, Math.Min(600, ticks));
            return true;
        }
        internal bool CanQueueIgnition()
        { if (pending.Count >= Capacity) PrunePending(); return pending.Count < Capacity; }
        internal void QueueIgnition(Thing fuel, FlamePathIgnitionRecord record, float fireSize)
        {
            if (fuel == null || pending.ContainsKey(fuel.thingIDNumber)) return;
            record.FuelId = fuel.thingIDNumber; record.AwaitingIgnition = true;
            pending.Add(fuel.thingIDNumber, new FlamePathPendingIgnition { Fuel = fuel, Instigator = record.Instigator,
                Weapon = record.Weapon, Cell = record.Cell, ProjectileId = record.ProjectileId, Tick = record.Tick,
                Origin = record.Origin, SegmentStart = record.SegmentStart, SegmentEnd = record.SegmentEnd,
                FireSize = fireSize, Record = record });
        }
        internal FlamePathNativeIgnitionState BeginNativeIgnition(Thing fuel, IntVec3 cell)
        {
            if (fuel == null || !pending.TryGetValue(fuel.thingIDNumber, out FlamePathPendingIgnition owned)
                || owned.Fuel != fuel || owned.Cell != cell || fuel.Destroyed || fuel.Map != map) return null;
            return new FlamePathNativeIgnitionState { Manager = this, Pending = owned,
                Before = new HashSet<Fire>(cell.GetThingList(map).OfType<Fire>()) };
        }
        internal void CompleteNativeIgnition(FlamePathNativeIgnitionState state)
        {
            if (state == null || state.Completed || !state.Succeeded) return;
            state.Completed = true;
            FlamePathPendingIgnition owned = state.Pending;
            if (!pending.TryGetValue(owned.Fuel.thingIDNumber, out FlamePathPendingIgnition current) || current != owned) return;
            var created = owned.Cell.GetThingList(map).OfType<Fire>()
                .Where(f => !state.Before.Contains(f) && f.instigator == owned.Fuel).ToList();
            if (created.Count == 0) return;
            foreach (Fire fire in created) { fire.fireSize = Mathf.Clamp(owned.FireSize, .1f, 1.75f); fire.instigator = owned.Instigator; }
            FlamePathIgnitionRecord record = owned.Record;
            record.NewFireCount += created.Count; record.CreatedFire = created[0]; record.IgnitionTick = Find.TickManager.TicksGame;
            record.AwaitingIgnition = false; FireStartCount += created.Count;
            pending.Remove(owned.Fuel.thingIDNumber);
            // This event runs after attribution and native factory postfixes, so
            // diagnostics never depend on the ordering of observational patches.
            IgnitionRecorded?.Invoke(record);
        }
        private void PrunePending()
        {
            foreach (int id in pending.Where(p => p.Value.Fuel == null || p.Value.Fuel.Destroyed).Select(p => p.Key).ToList())
            { pending[id].Record.AwaitingIgnition = false; pending.Remove(id); }
        }
        private void Prune(int tick)
        { foreach (IntVec3 cell in refreshAfter.Where(p => p.Value <= tick).Select(p => p.Key).ToList()) refreshAfter.Remove(cell); }
        public override void MapComponentTick()
        { if (Find.TickManager.TicksGame % 120 == 0) { Prune(Find.TickManager.TicksGame); PrunePending(); } }
        public void ClearDiagnostics()
        {
            history.Clear(); TraversedCellCount = CandidateCellCount = AttemptCount = FuelDepositCount = FireStartCount = 0;
            RefreshSuppressedCount = ExistingFuelSkippedCount = BlockerStopCount = 0;
        }
        public override void ExposeData()
        {
            if (Scribe.mode == LoadSaveMode.Saving) { PrunePending(); pendingSave = pending.Values.ToList(); }
            Scribe_Collections.Look(ref pendingSave, "SEAFHD2_pendingPathIgnitions", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.LoadingVars) { refreshAfter.Clear(); pending.Clear(); ClearDiagnostics(); }
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                foreach (FlamePathPendingIgnition owned in (pendingSave ?? new List<FlamePathPendingIgnition>()).Take(Capacity))
                {
                    if (owned.Fuel == null || owned.Fuel.Destroyed) continue;
                    owned.RestoreRecord(); pending[owned.Fuel.thingIDNumber] = owned;
                    if (history.Count >= Capacity) history.RemoveAt(0);
                    history.Add(owned.Record);
                }
                pendingSave = null;
            }
        }
        public override void MapRemoved() { refreshAfter.Clear(); pending.Clear(); pendingSave = null; ClearDiagnostics(); base.MapRemoved(); }
    }

    public sealed class CompFlamePathIgnition : ThingComp
    {
        private const int ProjectileCellBudget = 128;
        private ProjectileCE projectile;
        private Map sourceMap;
        private bool initialized, closed, rangeExpired;
        private Vector3 muzzle, lastPosition;
        private HashSet<IntVec3> visited = new HashSet<IntVec3>();
        public CompProperties_FlamePathIgnition Props => (CompProperties_FlamePathIgnition)props;
        public bool Closed => closed;
        public int VisitedCellCount => visited.Count;
        public Vector3 NativeOrigin => muzzle;
        public Vector3 LastProcessedPosition => lastPosition;
        public float MaxRange => Mathf.Clamp(Props.maxRange, .1f, 14f);
        public bool RangeExpired => rangeExpired;

        // The weapon's aim range is not a physical CE projectile range. Guard
        // actual horizontal travel independently of elevation, target or owner.
        public bool BeforeNativeTick()
        {
            StartNativePath();
            if (projectile == null || !projectile.Spawned || !initialized) return true;
            if (rangeExpired || !Finite(muzzle) || !Finite(projectile.ExactPosition) || BeyondRange(projectile.ExactPosition))
            { ExpireAtRange(); return false; }
            return true;
        }
        public bool BeforeNativeCollision()
        {
            StartNativePath();
            if (!initialized || projectile == null || !projectile.Spawned) return false;
            if (!Finite(muzzle) || !Finite(projectile.LastPos) || !Finite(projectile.ExactPosition))
            { ExpireAtRange(); return true; }
            if (BeyondRange(projectile.LastPos)) { ExpireAtRange(); return true; }
            if (!ClipToRange(muzzle, projectile.LastPos, projectile.ExactPosition, MaxRange, out Vector3 clipped)) return false;
            projectile.ExactPosition = clipped;
            return true;
        }
        public bool AllowNativeImpact()
        {
            StartNativePath();
            if (projectile == null || projectile.Destroyed) return false;
            if (!initialized || !Finite(muzzle) || !Finite(projectile.ExactPosition) || BeyondRange(projectile.ExactPosition))
            { ExpireAtRange(); return false; }
            return true;
        }
        private bool BeyondRange(Vector3 point) => (point - muzzle).Yto0().sqrMagnitude > MaxRange * MaxRange + .0001f;
        public void ExpireAtRange()
        {
            if (projectile == null || projectile.Destroyed) return;
            rangeExpired = true;
            // A final legal movement segment still paints its eligible ground
            // and fades visually. Expiry itself owns no explosion or fire burst.
            if (initialized && Finite(muzzle) && Finite(lastPosition) && Finite(projectile.ExactPosition) && !BeyondRange(projectile.ExactPosition))
            {
                ObserveNativeMovement();
                projectile.TryGetComp<CompFlamePlumePresentation>()?.Sample();
            }
            closed = true;
            projectile.Destroy(DestroyMode.Vanish);
        }
        public static bool ClipToRange(Vector3 origin, Vector3 from, Vector3 to, float range, out Vector3 clipped)
        {
            clipped = to;
            Vector3 offset = (to - origin).Yto0();
            if (offset.sqrMagnitude <= range * range) return false;
            Vector3 start = (from - origin).Yto0(), delta = (to - from).Yto0();
            double a = delta.sqrMagnitude, b = Vector3.Dot(start, delta);
            double r = Math.Max(.001, range - .00001f);
            double c = start.sqrMagnitude - r * r;
            double discriminant = Math.Max(0, b * b - a * c);
            float t = a <= .00000001 ? 0 : Mathf.Clamp01((float)((-b + Math.Sqrt(discriminant)) / a));
            clipped = Vector3.Lerp(from, to, t);
            return true;
        }
        public static bool CellWithinRange(Vector3 origin, IntVec3 cell, float range)
        {
            float x = Math.Max(Math.Abs(cell.x - origin.x), Math.Abs(cell.x + 1 - origin.x));
            float z = Math.Max(Math.Abs(cell.z - origin.z), Math.Abs(cell.z + 1 - origin.z));
            return x * x + z * z <= range * range;
        }

        public override void PostSpawnSetup(bool respawningAfterLoad)
        { base.PostSpawnSetup(respawningAfterLoad); projectile = parent as ProjectileCE; sourceMap = parent.Map; }

        public void StartNativePath()
        {
            if (initialized || projectile == null || !projectile.Spawned) return;
            sourceMap = projectile.Map;
            muzzle = new Vector3(projectile.origin.x, projectile.ExactPosition.y, projectile.origin.y);
            lastPosition = projectile.ExactPosition;
            initialized = true;
        }

        public void ObserveNativeMovement()
        {
            if (closed || projectile == null || !projectile.Spawned) return;
            StartNativePath();
            ProcessSegment(projectile.ExactPosition);
        }

        public void CompleteNativeImpact(Thing hitThing = null)
        {
            if (closed || projectile == null) return;
            StartNativePath();
            if (initialized) ProcessSegment(projectile.ExactPosition);
            if (!closed && initialized && sourceMap != null && hitThing?.def.Fillage == FillCategory.Full)
            {
                // A face contact can floor to the cell immediately before the
                // wall. Keep the native hit identity in diagnostics even then.
                sourceMap.GetComponent<FlamePathIgnitionMapComponent>().Record(new FlamePathIgnitionRecord
                {
                    Cell = hitThing.Position, Tick = Find.TickManager.TicksGame, ProjectileId = projectile.thingIDNumber,
                    Weapon = projectile.equipment, Instigator = projectile.launcher, Blocker = hitThing,
                    Origin = muzzle, SegmentStart = lastPosition, SegmentEnd = projectile.ExactPosition, Outcome = "native-blocker"
                });
            }
            closed = true;
        }

        private void ProcessSegment(Vector3 end)
        {
            if (!initialized || closed || sourceMap == null || !Finite(muzzle) || !Finite(lastPosition) || !Finite(end)) return;
            Vector3 start = lastPosition;
            // Independent fence even if another mod changes the native flight
            // path or invokes an impact without passing the collision routine.
            if (BeyondRange(start)) { closed = true; return; }
            ClipToRange(muzzle, start, end, MaxRange, out end);
            lastPosition = end;
            // Native FLAM speed is 24 cells/second, normally .4 cells/tick.
            // Refuse teleports/invalid discontinuities instead of painting a
            // long speculative path. The explicit native impact fixture's
            // short placement segment also remains within this bound.
            if ((end - start).sqrMagnitude > 64) { closed = true; return; }
            var manager = sourceMap.GetComponent<FlamePathIgnitionMapComponent>();
            foreach (IntVec3 cell in CrossedCells(start, end))
            {
                if (!cell.InBounds(sourceMap)) { closed = true; return; }
                var record = new FlamePathIgnitionRecord
                {
                    Cell = cell, Tick = Find.TickManager.TicksGame, ProjectileId = projectile.thingIDNumber,
                    Weapon = projectile.equipment, Instigator = projectile.launcher,
                    Origin = muzzle, SegmentStart = start, SegmentEnd = end
                };
                // Use the same native CE 3-D bounds that collide with a wall.
                // This conservative extra deposition fence also handles a wall
                // ignored by CE's short muzzle collision exclusion. It never
                // changes the projectile trajectory or its eventual impact.
                Thing blocker = cell.GetEdifice(sourceMap);
                if (blocker != null && blocker.def.Fillage == FillCategory.Full && Intersects(blocker, start, end))
                {
                    record.Outcome = "native-blocker"; record.Blocker = blocker; manager.Record(record);
                    closed = true; return;
                }
                // Recheck an occupied wall even if this cell was seen on the
                // previous partial segment. A later segment may reach its face.
                if (!visited.Add(cell)) continue;
                if (visited.Count > ProjectileCellBudget) { closed = true; return; }
                if (!CellWithinRange(muzzle, cell, MaxRange))
                { record.Outcome = "range-limit"; manager.Record(record); continue; }
                float safe = Math.Max(0, Math.Min(20, Props.safeDistance));
                if (DistanceToCell(muzzle, cell) < safe || (end - muzzle).Yto0().sqrMagnitude <= safe * safe)
                { record.Outcome = "safe-distance"; manager.Record(record); continue; }
                if (!manager.ClaimCell(cell, Props.refreshTicks))
                { record.Outcome = "refresh-throttled"; manager.Record(record); continue; }
                List<Thing> things = cell.GetThingList(sourceMap);
                if (things.Any(t => t is IncendiaryFuel || t is Fire))
                { record.Outcome = "already-fueled-or-burning"; manager.Record(record); continue; }
                ThingDef fuel = DefDatabase<ThingDef>.GetNamedSilentFail(Props.fuelDefName);
                if (fuel == null || !typeof(IncendiaryFuel).IsAssignableFrom(fuel.thingClass))
                    throw new InvalidOperationException("Flame path ignition requires native CE IncendiaryFuel: " + Props.fuelDefName);
                if (!manager.CanQueueIgnition())
                { record.Outcome = "pending-capacity-throttled"; manager.Record(record); continue; }
                var beforeFire = new HashSet<Fire>(things.OfType<Fire>());
                // No propagation: native filth eligibility may reject this
                // precise cell, but must never reroute fuel behind a wall.
                bool made = FilthMaker.TryMakeFilth(cell, sourceMap, fuel, 1, FilthSourceFlags.None, false);
                record.DepositedFuel = made && cell.GetThingList(sourceMap).Any(t => t is IncendiaryFuel);
                if (record.DepositedFuel)
                {
                    List<Fire> newFires = cell.GetThingList(sourceMap).OfType<Fire>().Where(f => !beforeFire.Contains(f)).ToList();
                    // SpawnSetup may ignite eligible occupants. Ground fire
                    // instead starts in the fuel's later native TickInterval;
                    // queue an exact-fuel receipt for that asynchronous factory.
                    // Never resize or take ownership of an existing fire.
                    foreach (Fire fire in newFires)
                    { fire.fireSize = Mathf.Clamp(Props.fireSize, .1f, 1.75f); fire.instigator = projectile.launcher; }
                    record.NewFireCount = newFires.Count;
                    record.CreatedFire = newFires.FirstOrDefault();
                    if (newFires.Count > 0) record.IgnitionTick = Find.TickManager.TicksGame;
                    record.Outcome = "deposited";
                }
                else record.Outcome = "native-filth-rejected";
                manager.Record(record);
                if (record.DepositedFuel)
                {
                    Thing deposited = cell.GetThingList(sourceMap).First(t => t is IncendiaryFuel);
                    record.FuelId = deposited.thingIDNumber;
                    if (record.NewFireCount == 0) manager.QueueIgnition(deposited, record, Props.fireSize);
                }
            }
        }

        private static bool Intersects(Thing thing, Vector3 from, Vector3 to)
        {
            Bounds bounds = CE_Utility.GetBoundsFor(thing);
            if (bounds.size.y <= .0001f) return false;
            if (bounds.Contains(from)) return true;
            Vector3 delta = to - from;
            return delta.sqrMagnitude > .000001f && bounds.IntersectRay(new Ray(from, delta.normalized), out float distance)
                && distance >= 0 && distance <= delta.magnitude + .001f;
        }

        // Conservative full-cell exclusion: native fire/fuel occupies its whole
        // tile. For a straight cardinal shot, centers at distances 1 and 2 stay
        // clear and the first eligible tile has center distance 3.
        private static float DistanceToCell(Vector3 point, IntVec3 cell)
        {
            float x = Math.Max(0, Math.Max(cell.x - point.x, point.x - cell.x - 1));
            float z = Math.Max(0, Math.Max(cell.z - point.z, point.z - cell.z - 1));
            return Mathf.Sqrt(x * x + z * z);
        }

        // Grid traversal follows the real float segment, not a cone or a new aim
        // ray. A corner crossing advances both axes and does not paint side tiles
        // touched by only an infinitesimal corner.
        private static IEnumerable<IntVec3> CrossedCells(Vector3 from, Vector3 to)
        {
            int x = Mathf.FloorToInt(from.x), z = Mathf.FloorToInt(from.z);
            int endX = Mathf.FloorToInt(to.x), endZ = Mathf.FloorToInt(to.z);
            float dx = to.x - from.x, dz = to.z - from.z;
            int stepX = Math.Sign(dx), stepZ = Math.Sign(dz);
            float deltaX = stepX == 0 ? float.PositiveInfinity : Math.Abs(1 / dx);
            float deltaZ = stepZ == 0 ? float.PositiveInfinity : Math.Abs(1 / dz);
            float nextX = stepX > 0 ? x + 1 : x, nextZ = stepZ > 0 ? z + 1 : z;
            float maxX = stepX == 0 ? float.PositiveInfinity : (nextX - from.x) / dx;
            float maxZ = stepZ == 0 ? float.PositiveInfinity : (nextZ - from.z) / dz;
            for (int count = 0; count < ProjectileCellBudget; ++count)
            {
                yield return new IntVec3(x, 0, z);
                if (x == endX && z == endZ) yield break;
                if (Math.Abs(maxX - maxZ) < .000001f) { x += stepX; z += stepZ; maxX += deltaX; maxZ += deltaZ; }
                else if (maxX < maxZ) { x += stepX; maxX += deltaX; }
                else { z += stepZ; maxZ += deltaZ; }
            }
        }
        private static bool Finite(Vector3 p) => !float.IsNaN(p.x) && !float.IsNaN(p.y) && !float.IsNaN(p.z)
            && !float.IsInfinity(p.x) && !float.IsInfinity(p.y) && !float.IsInfinity(p.z);
        public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish)
        { closed = true; base.PostDeSpawn(map, mode); }
        public override void PostDestroy(DestroyMode mode, Map previousMap)
        { closed = true; base.PostDestroy(mode, previousMap); }
        public override void PostExposeData()
        {
            base.PostExposeData();
            // A projectile may be saved in flight. Preserve its cursor and
            // bounded visited cells rather than replaying already deposited fuel.
            Scribe_Values.Look(ref initialized, "SEAFHD2_pathInitialized");
            Scribe_Values.Look(ref closed, "SEAFHD2_pathClosed");
            Scribe_Values.Look(ref rangeExpired, "SEAFHD2_pathRangeExpired");
            Scribe_Values.Look(ref muzzle, "SEAFHD2_pathMuzzle");
            Scribe_Values.Look(ref lastPosition, "SEAFHD2_pathCursor");
            Scribe_Collections.Look(ref visited, "SEAFHD2_pathVisited", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit && visited == null) visited = new HashSet<IntVec3>();
        }
    }

    [HarmonyPatch(typeof(ProjectileCE), nameof(ProjectileCE.Launch), new[] { typeof(Thing), typeof(Vector2), typeof(Thing) })]
    public static class FlamePathIgnitionLaunch
    { public static void Postfix(ProjectileCE __instance) => __instance.TryGetComp<CompFlamePathIgnition>()?.StartNativePath(); }
    [HarmonyPatch(typeof(ProjectileCE), nameof(ProjectileCE.Tick))]
    public static class FlamePathIgnitionMovement
    {
        [HarmonyPriority(Priority.First)]
        public static bool Prefix(ProjectileCE __instance) => __instance.TryGetComp<CompFlamePathIgnition>()?.BeforeNativeTick() ?? true;
        public static void Postfix(ProjectileCE __instance) => __instance.TryGetComp<CompFlamePathIgnition>()?.ObserveNativeMovement();
    }
    [HarmonyPatch(typeof(ProjectileCE), "CheckForCollisionBetween")]
    public static class FlamePathRangeCollision
    {
        public static bool Prefix(ProjectileCE __instance, ref bool __result, out bool __state)
        {
            var path = __instance.TryGetComp<CompFlamePathIgnition>();
            __state = path?.BeforeNativeCollision() ?? false;
            if (__instance.Destroyed) { __result = true; return false; }
            return true;
        }
        public static void Postfix(ProjectileCE __instance, ref bool __result, bool __state)
        {
            if (!__state || __result || __instance.Destroyed) return;
            __instance.TryGetComp<CompFlamePathIgnition>()?.ExpireAtRange();
            __result = true; // Tick must not restore its unbounded nextPosition.
        }
    }
    [HarmonyPatch(typeof(ProjectileCE), nameof(ProjectileCE.Impact))]
    public static class FlamePathRangeFinalImpact
    {
        // Explosive.Impact can snap a pawn collision to its draw center. Recheck
        // after that snap, before native damage, fuel, blast or sound is emitted.
        [HarmonyPriority(Priority.First)]
        public static bool Prefix(ProjectileCE __instance) => __instance.TryGetComp<CompFlamePathIgnition>()?.AllowNativeImpact() ?? true;
    }
    [HarmonyPatch(typeof(ProjectileCE_Explosive), nameof(ProjectileCE_Explosive.Impact))]
    public static class FlamePathIgnitionImpact
    {
        // This runs before ProjectileCE_Explosive snaps pawn hits to DrawPos.
        // The endpoint is the native collision contact, never the pawn center.
        public static bool Prefix(ProjectileCE_Explosive __instance, Thing hitThing)
        {
            var path = __instance.TryGetComp<CompFlamePathIgnition>();
            if (path == null) return true;
            if (!path.AllowNativeImpact()) return false;
            path.CompleteNativeImpact(hitThing);
            return true;
        }
    }

    [HarmonyPatch(typeof(FireUtility), nameof(FireUtility.TryStartFireIn),
        new[] { typeof(IntVec3), typeof(Map), typeof(float), typeof(Thing), typeof(SimpleCurve) })]
    public static class FlamePathIgnitionNativeFuelStart
    {
        public static void Prefix(IntVec3 c, Map map, Thing instigator, out FlamePathNativeIgnitionState __state)
        {
            __state = instigator is IncendiaryFuel && map != null
                ? map.GetComponent<FlamePathIgnitionMapComponent>().BeginNativeIgnition(instigator, c) : null;
        }
        public static void Postfix(bool __result, FlamePathNativeIgnitionState __state)
        { if (__state != null) __state.Succeeded = __result; }
        public static Exception Finalizer(Exception __exception, FlamePathNativeIgnitionState __state)
        {
            // Finalizers run after all native-factory postfixes. This observes
            // actual newly created fires, never forces an ignition or takes
            // ownership of an existing one, and runs before the next fire tick.
            if (__exception == null && __state?.Succeeded == true) __state.Manager.CompleteNativeIgnition(__state);
            return __exception;
        }
    }
}
