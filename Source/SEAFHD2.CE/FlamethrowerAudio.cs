using System;
using System.Collections.Generic;
using CombatExtended;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.Sound;

namespace SEAFHD2.CE
{
    /// <summary>Opt-in audio only. Native CE still owns every fuel emission and impact.</summary>
    public sealed class CompProperties_FlamethrowerAudio : CompProperties
    {
        public SoundDef startSound;
        public SoundDef sustainSound;
        public SoundDef stopSound;
        public int maxEmissionGapTicks = 5;
        public CompProperties_FlamethrowerAudio() { compClass = typeof(CompFlamethrowerAudio); }
    }

    public sealed class CompFlamethrowerAudio : ThingComp
    {
        public CompProperties_FlamethrowerAudio Props => (CompProperties_FlamethrowerAudio)props;
        private Pawn source;
        private Map sourceMap;
        private IntVec3 sourceCell;
        private LocalTargetInfo target;
        private Verb_FlamethrowerModesCE sourceVerb;
        private Sustainer loop;
        private bool active, onsetPlayed;
        private int lastCommittedProjectileId = -1;
        public bool HasSession => active;
        public bool HasLiveAudio => loop != null && !loop.Ended;
        public int LastEmissionTick { get; private set; } = -1;
        public int SessionStartCount { get; private set; }
        public int LoopSpawnCount { get; private set; }
        public int StopCount { get; private set; }
        public int MaintainCount { get; private set; }
        public int TerminalEmissionCount { get; private set; }
        public int TerminalReceiptCount { get; private set; }
        public string LastStopReason { get; private set; }

        internal void Emission(FlamethrowerEmission emission)
        {
            var verb = parent.TryGetComp<CompEquippable>()?.PrimaryVerb as Verb_FlamethrowerModesCE;
            Pawn pawn = emission.Pawn;
            if (emission.Weapon != parent || pawn == null || !pawn.Spawned || pawn.Dead || pawn.Downed || verb == null
                || emission.Projectile?.equipment != parent || emission.Projectile.launcher != pawn
                || emission.Tick != Find.TickManager.TicksGame || emission.Projectile.thingIDNumber == lastCommittedProjectileId) return;
            lastCommittedProjectileId = emission.Projectile.thingIDNumber;
            // Native CE can synchronously reset/reload/stow an empty weapon before
            // its already-paid final launch is committed. Notify_EquipmentLost
            // ends AttackStatic, but a native cast under Wait can remain Bursting
            // after stow. Zero fuel on this validated paid receipt is the terminal
            // boundary in either case; it must never create an idle sustainer.
            if (parent.TryGetComp<CompAmmoUser>()?.CurMagCount == 0)
            {
                ++TerminalEmissionCount; LastEmissionTick = emission.Tick;
                if (active) Stop("terminal-paid-emission");
                else
                {
                    LastStopReason = "terminal-paid-emission";
                    if (Current.ProgramState == ProgramState.Playing && Find.CurrentMap == pawn.Map && !Find.TickManager.Paused)
                    {
                        Props.startSound?.PlayOneShot(SoundInfo.InMap(pawn));
                        ++TerminalReceiptCount;
                    }
                }
                return;
            }
            if (pawn.equipment?.Primary != parent || !verb.Bursting) return;
            if (active && (source != pawn || sourceMap != pawn.Map || sourceVerb != verb || target != emission.Target || sourceCell != pawn.Position))
                Stop("new-context");
            if (!active) { active = true; onsetPlayed = false; ++SessionStartCount; }
            source = pawn; sourceMap = pawn.Map; sourceCell = pawn.Position; sourceVerb = verb; target = emission.Target;
            LastEmissionTick = emission.Tick;
            sourceMap.GetComponent<FlamethrowerAudioMapComponent>().Register(this);
        }

        private bool Valid(out string reason)
        {
            reason = null;
            if (!active) { reason = "inactive"; return false; }
            if (Current.ProgramState != ProgramState.Playing || Current.Game == null || Find.TickManager == null)
            { reason = "game-context"; return false; }
            if (parent.Destroyed || source == null || source.Destroyed || source.Dead || source.Downed || !source.Spawned
                || source.Map != sourceMap || source.equipment?.Primary != parent || source.Position != sourceCell || source.pather?.Moving == true)
            { reason = "owner-or-movement"; return false; }
            if (sourceVerb?.Bursting != true || sourceVerb.EquipmentSource != parent || sourceVerb.CurrentTarget != target
                || parent.TryGetComp<CompEquippable>()?.PrimaryVerb != sourceVerb || !target.IsValid || target.ThingDestroyed
                || target.HasThing && target.Thing.Map != sourceMap || !(source.stances?.curStance is Stance_Busy busy) || busy.verb != sourceVerb)
            { reason = "native-burst-or-target"; return false; }
            int age = Find.TickManager.TicksGame - LastEmissionTick;
            if (age < 0 || age > Math.Max(4, Math.Min(12, Props.maxEmissionGapTicks)))
            { reason = "native-emission-expired"; return false; }
            return true;
        }

        internal void ValidateSession() { if (!Valid(out string reason)) Stop(reason); }
        internal void UpdateAudio()
        {
            if (!Valid(out string reason)) { Stop(reason); return; }
            if (Find.TickManager.Paused || Find.CurrentMap != sourceMap)
            { EndLoop(); return; }
            if (!onsetPlayed)
            {
                Props.startSound?.PlayOneShot(SoundInfo.InMap(source));
                onsetPlayed = true;
            }
            if (loop == null || loop.Ended)
            {
                loop = Props.sustainSound?.TrySpawnSustainer(SoundInfo.InMap(source, MaintenanceType.PerFrame));
                if (loop != null) ++LoopSpawnCount;
            }
            if (loop != null) { loop.Maintain(); ++MaintainCount; }
        }
        private void EndLoop() { loop?.End(); loop = null; }
        public void Stop(string reason, bool playTail = true)
        {
            if (!active && loop == null) return;
            EndLoop();
            if (playTail && onsetPlayed && source?.Spawned == true && Find.CurrentMap == sourceMap && Find.TickManager?.Paused == false)
                Props.stopSound?.PlayOneShot(SoundInfo.InMap(source));
            ++StopCount; active = onsetPlayed = false; LastStopReason = reason;
            source = null; sourceMap = null; sourceVerb = null; target = LocalTargetInfo.Invalid;
        }
        public override void Notify_Unequipped(Pawn pawn) { Stop("unequipped"); base.Notify_Unequipped(pawn); }
        public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish) { Stop("despawned", false); base.PostDeSpawn(map, mode); }
        public override void PostDestroy(DestroyMode mode, Map previousMap) { Stop("destroyed", false); base.PostDestroy(mode, previousMap); }
        public override void PostExposeData()
        {
            base.PostExposeData();
            if (Scribe.mode == LoadSaveMode.Saving || Scribe.mode == LoadSaveMode.LoadingVars || Scribe.mode == LoadSaveMode.PostLoadInit)
                Stop("save-or-load", false);
        }
    }

    [StaticConstructorOnStartup]
    public static class FlamethrowerAudioCommitBridge
    {
        static FlamethrowerAudioCommitBridge()
        {
            CompFlamethrowerMode.EmissionCommitted += emission =>
                emission.Weapon?.TryGetComp<CompFlamethrowerAudio>()?.Emission(emission);
        }
    }

    public sealed class FlamethrowerAudioMapComponent : MapComponent
    {
        private readonly HashSet<CompFlamethrowerAudio> sessions = new HashSet<CompFlamethrowerAudio>();
        private readonly List<CompFlamethrowerAudio> expired = new List<CompFlamethrowerAudio>();
        public FlamethrowerAudioMapComponent(Map map) : base(map) { }
        public void Register(CompFlamethrowerAudio audio) => sessions.Add(audio);
        private void Prune(bool update)
        {
            expired.Clear();
            foreach (CompFlamethrowerAudio audio in sessions)
            {
                if (update) audio.UpdateAudio(); else audio.ValidateSession();
                if (!audio.HasSession) expired.Add(audio);
            }
            foreach (CompFlamethrowerAudio audio in expired) sessions.Remove(audio);
        }
        public override void MapComponentTick() => Prune(false);
        public override void MapComponentUpdate() => Prune(true);
        private void Clear(string reason) { foreach (CompFlamethrowerAudio audio in sessions) audio.Stop(reason, false); sessions.Clear(); }
        public override void ExposeData() { if (Scribe.mode == LoadSaveMode.LoadingVars) Clear("map-load"); }
        public override void MapRemoved() { Clear("map-removed"); base.MapRemoved(); }
    }
}
