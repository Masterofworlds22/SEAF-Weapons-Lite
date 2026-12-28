using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using SEAFHD2.Core;
using UnityEngine;
using Verse;

namespace SEAFHD2.CE
{
    // CPU_THERMAL_PRESENTATION_BEGIN
    internal struct ThermalVisualSample
    {
        internal float Heat, Fraction, Warmth, Vent, Replacement;
        internal bool Installed, Burned, Replacing;
        internal bool Visible => Installed || Burned || Replacing;
    }
    internal static class ThermalVisualMath
    {
        internal const int MaximumOwners = 128, MaximumPrimitives = 12;
        // Steam bounds only. The bar follows its reviewed sprite-space rectangle
        // through CE's exact, unclamped equipment matrix.
        internal const float MaximumWidth = .26f, MaximumLength = .32f;
        // Provisional authored state-cue intensity, not normalized heat or an overheat band.
        internal const float MinimumLockedCoolingVent = .18f;
        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        internal static ThermalVisualSample Sample(float storedHeat, float capacity, float coolingPerSecond,
            int delay, int lastUpdate, int lastEmission, int now, bool installed, bool burned,
            bool doubleEdge, bool coolingLocked, bool replacementOwned, long replacementToken,
            int replacementReady, int replacementDuration)
        {
            if (!Finite(storedHeat) || !Finite(capacity) || !Finite(coolingPerSecond)
                || capacity <= 0 || storedHeat < 0 || coolingPerSecond < 0 || delay < 0) return default;
            float heat = storedHeat;
            // Exact lazy ThermalState.Advance heat arithmetic, without writing the state
            // or invoking gameplay. Cold/rewound timestamps follow its no-advance branch.
            if (lastUpdate >= 0 && now >= lastUpdate && installed && !burned)
            {
                int from = Math.Max(lastUpdate, lastEmission < 0 ? lastUpdate : lastEmission + delay);
                heat = Math.Max(0f, heat - Math.Max(0, now - from) * coolingPerSecond / 60f);
            }
            float fraction = Math.Max(0f, Math.Min(1f, heat / capacity));
            bool burntCue = installed && burned && !doubleEdge;
            bool replacing = replacementOwned && replacementToken != 0 && replacementDuration > 0;
            bool cooling = installed && !burned && heat > 0 && lastEmission >= 0
                && now >= lastEmission + delay;
            float vent = cooling ? fraction * (coolingLocked ? .38f : .24f) : 0;
            if (cooling && coolingPerSecond > 0 && coolingLocked && !replacing)
                vent = Math.Max(vent, MinimumLockedCoolingVent);
            return new ThermalVisualSample {
                Heat = heat, Fraction = fraction, Installed = installed, Burned = burntCue, Replacing = replacing,
                Warmth = installed && !burntCue ? Math.Max(0, (fraction - .15f) / .85f) : 0,
                Vent = vent,
                Replacement = replacing ? Math.Max(0f, Math.Min(1f, 1f - (replacementReady - now) / (float)replacementDuration)) : 0
            };
        }
    }
    // CPU_THERMAL_PRESENTATION_END

    // CPU_THERMAL_STEAM_BEGIN
    internal struct ThermalSteamLobe
    {
        internal float X, Z, Width, Length, Angle, Alpha;
    }
    internal static class ThermalSteamGeometry
    {
        internal const int Billows = 3, LobesPerBillow = 2, CycleTicks = 48;
        internal const float MaximumReach = .8f;
        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        internal static int LobeBudget(int alreadyDrawn, bool replacing)
            => Math.Max(0, Math.Min(Billows * LobesPerBillow,
                ThermalVisualMath.MaximumPrimitives - Math.Max(0, alreadyDrawn) - (replacing ? 2 : 0)));
        internal static bool Lobe(float receiverX, float receiverZ, float headingX, float headingZ,
            float pawnX, float pawnZ, float scale, int tick, int index, float intensity, out ThermalSteamLobe lobe)
        {
            lobe = default;
            if (!Finite(receiverX) || !Finite(receiverZ) || !Finite(headingX) || !Finite(headingZ)
                || !Finite(scale) || !Finite(intensity) || intensity <= 0 || index < 0 || index >= Billows * LobesPerBillow) return false;
            double headingLength = Math.Sqrt((double)headingX * headingX + (double)headingZ * headingZ);
            if (headingLength < .0001f) { headingX = 1; headingZ = 0; }
            else { headingX = (float)(headingX / headingLength); headingZ = (float)(headingZ / headingLength); }
            scale = Math.Max(.7f, Math.Min(1.5f, scale));
            float ventX = receiverX + headingX * (.24f * scale), ventZ = receiverZ + headingZ * (.24f * scale);
            float awayX = ventX - pawnX, awayZ = ventZ - pawnZ;
            double distanceSquared = (double)awayX * awayX + (double)awayZ * awayZ;
            if (!Finite(pawnX) || !Finite(pawnZ) || distanceSquared < .00000001 || double.IsInfinity(distanceSquared))
            { awayX = headingX; awayZ = headingZ; }
            else { float distance = (float)Math.Sqrt(distanceSquared); awayX /= distance; awayZ /= distance; }
            int billow = index / LobesPerBillow, secondary = index % LobesPerBillow;
            int phase = ((tick % CycleTicks + CycleTicks) % CycleTicks + billow * (CycleTicks / Billows)) % CycleTicks;
            float age = phase / (float)CycleTicks;
            float travel = .10f + .45f * age - secondary * .02f;
            float curl = .045f * (float)Math.Sin((age * 1.25f + billow * .22f) * Math.PI * 2) * age + secondary * .035f;
            lobe = new ThermalSteamLobe {
                X = ventX + awayX * travel - awayZ * curl,
                Z = ventZ + awayZ * travel + awayX * curl,
                Width = (.12f + .12f * age) * (secondary == 0 ? 1 : .8f),
                Length = (.15f + .15f * age) * (secondary == 0 ? 1 : .76f),
                Angle = (float)(Math.Atan2(awayX, awayZ) * 180 / Math.PI) + billow * 13 + secondary * 17 + age * 35,
                Alpha = Math.Min(.38f, intensity) * (float)Math.Sin(age * Math.PI) * (secondary == 0 ? .9f : .55f)
            };
            return Finite(lobe.X) && Finite(lobe.Z);
        }
    }
    // CPU_THERMAL_STEAM_END

    /// <summary>Read-only equipped-weapon presentation. No heat, job, resource,
    /// damage, audio or persistence writes; owners are weak and map-local.</summary>
    public sealed class ThermalStatePresentation : MapComponent
    {
        private readonly Dictionary<int, WeakReference> owners = new Dictionary<int, WeakReference>();
        private readonly List<int> expired = new List<int>();
        public int LiveOwners => owners.Count;
        public int DrawCount { get; private set; }
        public int RefusedOwners { get; private set; }
        public ThermalStatePresentation(Map map) : base(map) { }

        internal static bool Owned(CompThermalWeapon thermal, Map map, out Pawn pawn)
        {
            pawn = thermal?.Wielder;
            return thermal?.parent != null && !thermal.parent.Destroyed && pawn?.Spawned == true
                && !pawn.Dead && !pawn.Downed && pawn.Map == map && pawn.equipment?.Primary == thermal.parent;
        }
        private static bool ReplacementOwned(CompThermalWeapon thermal, Pawn pawn)
        {
            var job = pawn.CurJob;
            Thing resource = job?.targetB.Thing;
            return thermal.State.ActiveReplacement != 0 && pawn.jobs?.curDriver is JobDriver_ReplaceHeatSink
                && job.targetA.Thing == thermal.parent && resource != null && !resource.Destroyed
                && resource.def.defName == thermal.Props.sinkDefName
                && pawn.inventory?.innerContainer.Contains(resource) == true;
        }
        internal static ThermalVisualSample Sample(CompThermalWeapon thermal, Pawn pawn)
        {
            ThermalState state = thermal.State;
            bool doubleEdge = false;
            return ThermalVisualMath.Sample(state.Heat, thermal.Props.capacity, thermal.Props.coolingPerSecond,
                thermal.Props.coolingDelayTicks, state.LastUpdateTick, state.LastEmissionTick, GenTicks.TicksGame,
                state.InstalledSink, state.Burned, doubleEdge, state.CoolingLocked,
                ReplacementOwned(thermal, pawn), state.ActiveReplacement, state.ReplacementReadyTick, thermal.Props.sinkSwapTicks);
        }
        internal static void Observe(CompThermalWeapon thermal)
        {
            Pawn pawn = thermal?.Wielder;
            if (pawn?.Map == null || Scribe.mode != LoadSaveMode.Inactive) return;
            pawn.Map.GetComponent<ThermalStatePresentation>()?.Register(thermal);
        }
        private void Register(CompThermalWeapon thermal)
        {
            if (!Owned(thermal, map, out Pawn pawn) || !Sample(thermal, pawn).Visible) return;
            int key = thermal.parent.thingIDNumber;
            if (owners.TryGetValue(key, out WeakReference old) && old.Target == thermal) return;
            RemoveExpired();
            if (owners.Count >= ThermalVisualMath.MaximumOwners) { ++RefusedOwners; return; }
            owners[key] = new WeakReference(thermal);
        }
        private void RemoveExpired()
        {
            expired.Clear();
            foreach (var entry in owners)
            {
                var thermal = entry.Value.Target as CompThermalWeapon;
                if (!Owned(thermal, map, out Pawn pawn) || !Sample(thermal, pawn).Visible) expired.Add(entry.Key);
            }
            foreach (int key in expired) owners.Remove(key);
        }
        public override void MapComponentTick() => RemoveExpired();
        internal static void Render(Thing thing, Vector3 drawLocation, float aimAngle, Mesh mesh, Matrix4x4 matrix)
        {
            MuzzlePose.Observe(thing, mesh, matrix);
            CompQuasarHardwarePresentation.Render(thing, mesh, matrix);
            var thermal = thing?.TryGetComp<CompThermalWeapon>();
            Map currentMap = thermal?.Wielder?.Map;
            if (currentMap == null || currentMap != Find.CurrentMap || Scribe.mode != LoadSaveMode.Inactive
                || !Owned(thermal, currentMap, out Pawn pawn)) return;
            ThermalVisualSample sample = Sample(thermal, pawn);
            if (!sample.Visible) return;
            ThermalStatePresentation registry = currentMap.GetComponent<ThermalStatePresentation>();
            registry.Register(thermal);
            if (!registry.owners.ContainsKey(thing.thingIDNumber)) return;
            ThermalHardwareDrawing.Draw(thing, mesh, matrix, sample, GenTicks.TicksGame, pawn.DrawPos);
            ++registry.DrawCount;
        }
        public override void MapRemoved() { owners.Clear(); expired.Clear(); base.MapRemoved(); }
        public override void ExposeData()
        {
            if (Scribe.mode == LoadSaveMode.LoadingVars) { owners.Clear(); expired.Clear(); }
        }
    }

    [StaticConstructorOnStartup]
    internal static class ThermalHardwareDrawing
    {
        private static int primitives;
        private static readonly Material material = new Material(ShaderDatabase.TransparentPostLight)
            { name = "SEAF thermal receiver presentation", mainTexture = BaseContent.WhiteTex, color = Color.white };
        private static readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        // Unit-span twelve-sided lobe, matching the established finite smoke discs.
        private static readonly Mesh steam = SteamMesh();
        private static Mesh SteamMesh()
        {
            var points = new Vector3[12];
            for (int i = 0; i < points.Length; ++i)
                points[i] = new Vector3(Mathf.Sin(i * Mathf.PI / 6) * .5f, 0, Mathf.Cos(i * Mathf.PI / 6) * .5f);
            return Polygon(points);
        }
        private static Mesh Polygon(Vector3[] vertices)
        {
            var mesh = new Mesh { name = "SEAF small thermal hardware cue", vertices = vertices };
            var triangles = new int[(vertices.Length - 2) * 3];
            for (int i = 1; i < vertices.Length - 1; ++i)
            { int at = (i - 1) * 3; triangles[at] = 0; triangles[at + 1] = i; triangles[at + 2] = i + 1; }
            mesh.triangles = triangles; mesh.RecalculateNormals(); mesh.RecalculateBounds(); return mesh;
        }
        private static void Primitive(Mesh mesh, Vector3 position, float angle, float width, float length, Color color)
        {
            if (width <= 0 || length <= 0 || color.a <= 0 || primitives >= ThermalVisualMath.MaximumPrimitives) return;
            ++primitives;
            width = Mathf.Min(width, ThermalVisualMath.MaximumWidth);
            length = Mathf.Min(length, ThermalVisualMath.MaximumLength);
            block.SetColor(ShaderPropertyIDs.Color, color);
            Graphics.DrawMesh(mesh, Matrix4x4.TRS(position, Quaternion.AngleAxis(angle, Vector3.up), new Vector3(width, 1, length)), material, 0, null, 0, block);
        }
        internal static void Draw(Thing weapon, Mesh mesh, Matrix4x4 matrix, ThermalVisualSample sample, int tick, Vector3 pawnLocation)
        {
            primitives = ThermalHeatBarDrawing.Draw(weapon, mesh, matrix, sample.Fraction,
                out Vector3 receiver, out Vector3 heading);
            if (primitives == 0) return;
            receiver.y = AltitudeLayer.MoteOverhead.AltitudeFor();
            float scale = Mathf.Clamp(matrix.MultiplyVector(Vector3.right).magnitude, .7f, 1.5f);
            if (sample.Vent > 0)
                for (int i = 0, budget = ThermalSteamGeometry.LobeBudget(primitives, false); i < budget; ++i)
                {
                    if (!ThermalSteamGeometry.Lobe(receiver.x, receiver.z, heading.x, heading.z,
                        pawnLocation.x, pawnLocation.z, scale, tick, i, sample.Vent, out ThermalSteamLobe lobe)) continue;
                    Primitive(steam, new Vector3(lobe.X, receiver.y, lobe.Z), lobe.Angle, lobe.Width, lobe.Length,
                        new Color(.68f, .84f, .90f, lobe.Alpha));
                }
        }
    }

    [HarmonyPatch(typeof(Pawn_EquipmentTracker), nameof(Pawn_EquipmentTracker.EquipmentTrackerTick))]
    internal static class ThermalPresentationEquipmentTick
    {
        private static void Postfix(Pawn_EquipmentTracker __instance)
            => ThermalStatePresentation.Observe(__instance.Primary?.TryGetComp<CompThermalWeapon>());
    }
    [HarmonyPatch(typeof(CompThermalWeapon), nameof(CompThermalWeapon.Advance))]
    internal static class ThermalPresentationAdvance
    {
        private static void Postfix(CompThermalWeapon __instance) => ThermalStatePresentation.Observe(__instance);
    }
    [HarmonyPatch(typeof(CompThermalWeapon), nameof(CompThermalWeapon.CommitEmission))]
    internal static class ThermalPresentationEmission
    {
        private static void Postfix(CompThermalWeapon __instance, bool __result)
        { if (__result) ThermalStatePresentation.Observe(__instance); }
    }
}
