using System.Collections.Generic;
using RimWorld;
using SEAFHD2.Core;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.Sound;

namespace SEAFHD2.CE
{
    public class CompProperties_SustainedBeam : CompProperties
    {
        public string texturePath = "Things/Projectile/SEAFHD2_LaserBeam";
        public float width = .28f;
        public SoundDef sustainSound;
        public SoundDef startSound;
        public SoundDef stopSound;
        public CompProperties_SustainedBeam() { compClass = typeof(CompSustainedBeam); }
    }

    /// <summary>Presentation only. The native CE ray supplies both endpoints; this comp
    /// neither traces a second ray nor emits damage, heat, suppression or fire checks.
    /// Runtime state is deliberately absent from saves.</summary>
    public sealed partial class CompSustainedBeam : ThingComp
    {
        public CompProperties_SustainedBeam Props => (CompProperties_SustainedBeam)props;
        private Pawn source;
        private Map sourceMap;
        private Verb_ThermalCE sourceVerb;
        private IntVec3 sourceCell;
        private LocalTargetInfo target;
        private Vector3 muzzle;
        private Vector3 contact;
        private Sustainer sustainer;
        private Material material;
        private bool active;
        private bool audioStarted;
        public int NativeTraceTick { get; private set; } = -1;
        public int NativeTraceCount { get; private set; }
        public int DrawCount { get; private set; }
        public int AudioStartCount { get; private set; }
        public string LastStopReason { get; private set; }
        public bool HasSession => active;
        public bool HasLiveAudio => sustainer != null && !sustainer.Ended;
        public Material BeamMaterial => material ??= MaterialPool.MatFrom(Props.texturePath, ShaderDatabase.TransparentPostLight);

        public void NativeTrace(Pawn pawn, Vector3 a, Vector3 b)
        {
            // A direct test ray or another owner's projectile may not create a firing
            // session. The owned, bursting native verb is the authority for its lifetime.
            var verb = parent.TryGetComp<CompEquippable>()?.PrimaryVerb as Verb_ThermalCE;
            if (pawn == null || pawn.equipment?.Primary != parent || !pawn.Spawned || verb?.Bursting != true)
                return;
            if (active && (source != pawn || sourceMap != pawn.Map || sourceVerb != verb || target != verb.CurrentTarget))
                Stop("new-context");
            source = pawn; sourceMap = pawn.Map; sourceVerb = verb; target = verb.CurrentTarget;
            sourceCell = pawn.Position;
            muzzle = a; contact = b; contactGrade = 0;
            NativeTraceTick = Find.TickManager.TicksGame;
            ++NativeTraceCount;
            active = true;
            sourceMap.GetComponent<SustainedBeamMapComponent>().Register(this);
        }

        private bool ContextValid(out string reason)
        {
            reason = null;
            if (!active) { reason = "inactive"; return false; }
            if (Current.ProgramState != ProgramState.Playing || Current.Game == null || Find.TickManager == null)
            { reason = "game-context"; return false; }
            if (parent.Destroyed || source == null || source.Destroyed || source.Dead || source.Downed || !source.Spawned
                || source.Map != sourceMap || source.equipment?.Primary != parent)
            { reason = "owner-or-transfer"; return false; }
            if (source.pather?.Moving == true || source.Position != sourceCell)
            { reason = "movement"; return false; }
            if (sourceVerb?.Bursting != true || sourceVerb.EquipmentSource != parent
                || parent.TryGetComp<CompEquippable>()?.PrimaryVerb != sourceVerb || !target.IsValid || target.ThingDestroyed
                || target != sourceVerb.CurrentTarget || target.HasThing && target.Thing.Map != sourceMap)
            { reason = "verb-or-target"; return false; }
            // Busy stances are native burst ownership. A manual order can remove a stance
            // before the next scheduled ray; hide the old line in that same rendered frame.
            if (!(source.stances?.curStance is Stance_Busy busy) || busy.verb != sourceVerb)
            { reason = "firing-stance"; return false; }
            CompThermalWeapon thermal = parent.TryGetComp<CompThermalWeapon>();
            if (thermal == null || !thermal.State.InstalledSink || thermal.State.Burned || thermal.State.CoolingLocked
                || thermal.State.ActiveReplacement != 0)
            { reason = "thermal"; return false; }
            int age = Find.TickManager.TicksGame - NativeTraceTick;
            if (age < 0 || age > thermal.Props.eventIntervalTicks || thermal.State.LastEmissionTick != NativeTraceTick)
            { reason = "stale-trace"; return false; }
            return true;
        }

        public bool TryGetBeam(out Vector3 a, out Vector3 b)
        {
            if (!ContextValid(out string reason)) { Stop(reason); a = b = default; return false; }
            // Keep the last native collision point. Re-aiming/visual interpolation must
            // never suggest that a second, untraced victim has been struck.
            a = muzzle; b = contact;
            return (b - a).Yto0().sqrMagnitude > .0001f;
        }

        public void UpdatePresentation()
        {
            if (!TryGetBeam(out _, out _)) return;
            if (Find.TickManager.Paused || Find.CurrentMap != sourceMap)
            { EndAudio(false); return; }
            if (sustainer == null || sustainer.Ended)
            {
                if (!audioStarted)
                {
                    Props.startSound?.PlayOneShot(SoundInfo.InMap(source));
                    audioStarted = true; // A failed/temporarily unavailable loop must not replay its onset every frame.
                }
                sustainer = Props.sustainSound?.TrySpawnSustainer(SoundInfo.InMap(source,
                    parent.def.defName == "SEAFHD2_Weapon_LAS_98_Gun"
                        ? MaintenanceType.PerTickRare : MaintenanceType.PerFrame));
                if (sustainer != null) ++AudioStartCount;
            }
            sustainer?.Maintain();
        }

        public void DrawBeam()
        {
            if (Find.CurrentMap != sourceMap || !TryGetBeam(out Vector3 a, out Vector3 b)) return;
            if (!MuzzlePose.StartRay(parent, sourceMap, ref a, b)) return;
            Vector3 direction = (b - a).Yto0();
            float length = direction.magnitude;
            Vector3 center = (a + b) * .5f;
            center.y = AltitudeLayer.MetaOverlays.AltitudeFor();
            // The mesh's U axis runs along its local X axis. A horizontal input texture
            // therefore follows the beam, with the V axis providing its cross section.
            Quaternion rotation = Quaternion.Euler(0, -Mathf.Atan2(direction.z, direction.x) * Mathf.Rad2Deg, 0);
            var matrix = Matrix4x4.TRS(center, rotation, new Vector3(length, 1, Props.width));
            Graphics.DrawMesh(SustainedBeamMesh.Value, matrix, BeamMaterial, 0);
            DrawLaserEnds(a, b);
            ++DrawCount;
        }

        private void EndAudio(bool playStop)
        {
            sustainer?.End(); sustainer = null;
            if (playStop && audioStarted && source?.Spawned == true && Find.CurrentMap == sourceMap)
                Props.stopSound?.PlayOneShot(SoundInfo.InMap(source));
        }
        public void Stop(string reason)
        {
            if (!active && sustainer == null) return;
            EndAudio(true);
            active = audioStarted = false; contactGrade = 0;
            LastStopReason = reason;
            source = null; sourceMap = null; sourceVerb = null; target = LocalTargetInfo.Invalid;
        }
        public override void Notify_Unequipped(Pawn pawn) { Stop("unequipped"); base.Notify_Unequipped(pawn); }
        public override void PostDestroy(DestroyMode mode, Map previousMap) { Stop("destroyed"); base.PostDestroy(mode, previousMap); }
        public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish) { Stop("despawned"); base.PostDeSpawn(map, mode); }
        public override void PostExposeData()
        {
            base.PostExposeData();
            if (Scribe.mode == LoadSaveMode.Saving || Scribe.mode == LoadSaveMode.LoadingVars || Scribe.mode == LoadSaveMode.PostLoadInit)
                Stop("save-or-load");
        }
    }

    [StaticConstructorOnStartup]
    public static class SustainedBeamMesh
    {
        public static readonly Mesh Value;
        static SustainedBeamMesh()
        {
            Value = new Mesh { name = "SEAFHD2 sustained beam horizontal UV" };
            Value.vertices = new[] { new Vector3(-.5f, 0, -.5f), new Vector3(-.5f, 0, .5f), new Vector3(.5f, 0, .5f), new Vector3(.5f, 0, -.5f) };
            Value.uv = new[] { new Vector2(0, 0), new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0) };
            Value.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            Value.RecalculateNormals(); Value.RecalculateBounds();
        }
    }

    /// <summary>Map lifetime bounds all transient comp references, drawing and audio.
    /// Equipped weapons need no artificial tickerType to maintain a presentation.</summary>
    public sealed class SustainedBeamMapComponent : MapComponent
    {
        private readonly HashSet<CompSustainedBeam> sessions = new HashSet<CompSustainedBeam>();
        private readonly List<CompSustainedBeam> removed = new List<CompSustainedBeam>();
        public SustainedBeamMapComponent(Map map) : base(map) { }
        public void Register(CompSustainedBeam beam) => sessions.Add(beam);
        private void Prune(bool update)
        {
            removed.Clear();
            foreach (CompSustainedBeam beam in sessions)
            {
                if (update) beam.UpdatePresentation();
                else beam.TryGetBeam(out _, out _);
                if (!beam.HasSession) removed.Add(beam);
            }
            foreach (CompSustainedBeam beam in removed) sessions.Remove(beam);
        }
        public override void MapComponentTick() { Prune(false); }
        public override void MapComponentUpdate()
        {
            Prune(true);
            if (sessions.Count != 0 && MuzzlePose.Drawing(map))
                {
                    try { foreach (CompSustainedBeam beam in sessions) beam.DrawBeam(); }
                    finally { PilotArt.Flush(); }
                }
        }
        public override void ExposeData() { if (Scribe.mode == LoadSaveMode.LoadingVars) Clear("map-load"); }
        public override void MapRemoved() { Clear("map-removed"); base.MapRemoved(); }
        private void Clear(string reason) { foreach (CompSustainedBeam beam in sessions) beam.Stop(reason); sessions.Clear(); }
    }
}
