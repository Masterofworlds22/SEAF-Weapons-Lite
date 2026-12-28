using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace SEAFHD2.CE
{
    public sealed class CompProperties_QuasarProjectilePresentation : CompProperties
    {
        public float maximumWakeCells = 1.75f;
        public int historyTicks = 4, impactTicks = 24;
        public CompProperties_QuasarProjectilePresentation() { compClass = typeof(CompQuasarProjectilePresentation); }
        public override IEnumerable<string> ConfigErrors(ThingDef parentDef)
        {
            foreach (string error in base.ConfigErrors(parentDef)) yield return error;
            if (parentDef.defName != QuasarPresentation.ProjectileName) yield return "Quasar flight profile belongs only to the LAS-99 emission.";
            if (!QuasarPresentation.Finite(maximumWakeCells) || maximumWakeCells <= 0 || maximumWakeCells > 2 || historyTicks < 1 || historyTicks > 6 || impactTicks != 24)
                yield return "Quasar cosmetics require a finite wake no longer than two cells and the authored 24-tick contact lifetime.";
        }
    }

    public sealed class CompQuasarProjectilePresentation : ThingComp
    {
        struct Point { internal Vector3 Position; internal int Tick; }
        readonly List<Point> history = new List<Point>(6);
        Map nativeMap;
        Game nativeGame;
        bool contactRecorded;
        Vector3 heading;
        Vector3? launchMuzzle;
        Projectile_FullEnergyCE Projectile => parent as Projectile_FullEnergyCE;
        CompProperties_QuasarProjectilePresentation Props => (CompProperties_QuasarProjectilePresentation)props;
        internal bool Exact => parent.def.defName == QuasarPresentation.ProjectileName && Projectile != null;
        public int NativeSamples { get; private set; }
        public int FlightDraws { get; private set; }
        public int ActualContactRecords { get; private set; }
        public int AbsorptionRecords { get; private set; }
        public float LongestDrawnWake { get; private set; }
        bool Context()
        {
            if (!Exact || nativeMap == null || !QuasarPresentation.World(nativeMap)) return false;
            if (nativeGame == null) nativeGame = Current.Game;
            return nativeGame == Current.Game;
        }
        public override void PostSpawnSetup(bool respawningAfterLoad)
        { base.PostSpawnSetup(respawningAfterLoad); nativeMap = parent.Map; nativeGame = null; history.Clear(); contactRecorded = false; heading = Vector3.zero; launchMuzzle = null; }
        internal void NativeTick(Vector3 motion)
        {
            Projectile_FullEnergyCE projectile = Projectile;
            if (!Context() || !projectile.Spawned || contactRecorded) return;
            RememberDirection(motion);
            Vector3 point = projectile.DrawPos; int tick = GenTicks.TicksGame;
            if (!QuasarPresentation.Finite(point)) return;
            if (history.Count > 0 && history[history.Count - 1].Tick == tick) return;
            for (int i = history.Count - 1; i >= 0; --i)
                if (tick - history[i].Tick > Props.historyTicks || tick < history[i].Tick) history.RemoveAt(i);
            if (history.Count >= 6) history.RemoveAt(0);
            history.Add(new Point { Position = point, Tick = tick }); ++NativeSamples;
        }
        void RememberDirection(Vector3 motion)
        {
            motion = motion.Yto0();
            if (QuasarPresentation.Finite(motion) && motion.sqrMagnitude > .000001f) heading = motion.normalized;
        }
        internal void DrawFlight(Vector3 actualDrawPosition, Vector3 previousPosition, Vector3 motion, Pawn shooter)
        {
            if (!UnityData.IsInMainThread) return;
            Projectile_FullEnergyCE projectile = Projectile;
            if (!Context() || !projectile.Spawned || contactRecorded || !QuasarPresentation.Finite(actualDrawPosition)) return;
            RememberDirection(motion);
            if (heading.sqrMagnitude < .000001f) return;
            Vector3 forward = heading;
            float diameter = parent.def.GetModExtension<FullEnergyFlightExtension>()?.bodyDiameter ?? .65f;
            // Both launchers start at the pawn. Show only the muzzle flash until
            // the physical projectile emerges. Never drag the wake behind the barrel.
            // Freeze the plane at release so recoil cannot move a shot in flight.
            float remaining = Props.maximumWakeCells;
            if (!launchMuzzle.HasValue && shooter?.Spawned == true && shooter.Map == nativeMap)
            {
                var hardware = shooter.equipment?.Primary?.TryGetComp<CompQuasarHardwarePresentation>();
                Vector3 origin = shooter.DrawPos;
                Vector3 offset = hardware != null ? (hardware.LastMuzzle - origin).Yto0() : default;
                launchMuzzle = offset.sqrMagnitude < 6.25f && Vector3.Dot(offset, forward) > .3f
                    ? hardware.LastMuzzle : origin + forward * 1.1f;
            }
            if (launchMuzzle.HasValue)
            {
                float clearance = Vector3.Dot(actualDrawPosition - launchMuzzle.Value, forward);
                if (clearance <= .02f) return;
                remaining = Math.Min(remaining, clearance);
                diameter = Math.Min(diameter, clearance * 1.65f);
            }
            QuasarDrawing.Orb(actualDrawPosition, forward, diameter, parent.thingIDNumber, GenTicks.TicksGame);
            Vector3 at = actualDrawPosition; float drawn = 0;
            // The native previous position gives an actual segment even before a first sampled tick.
            for (int i = -1; i < history.Count; ++i)
            {
                Vector3 source = i < 0 ? previousPosition : history[history.Count - 1 - i].Position;
                Vector3 segment = (source - at).Yto0();
                if (!QuasarPresentation.Finite(source) || Vector3.Dot(source - actualDrawPosition, forward) >= -.01f || segment.sqrMagnitude < .0001f) continue;
                // Never join a stale/backtracking sample into a forward spear or long beam.
                if (Vector3.Dot(segment, forward) >= 0) continue;
                float length = Math.Min(remaining, segment.magnitude); Vector3 next = at + segment.normalized * length;
                QuasarDrawing.Wake(at, next, diameter, drawn / Props.maximumWakeCells, (drawn + length) / Props.maximumWakeCells, parent.thingIDNumber);
                at = next; remaining -= length; drawn += length;
                if (remaining <= .001f) break;
            }
            LongestDrawnWake = Math.Max(LongestDrawnWake, drawn); ++FlightDraws;
        }
        internal void Contact(Vector3 center, float radius, bool absorption, Vector3 motion)
        {
            if (contactRecorded || !Context() || !QuasarPresentation.Finite(center) || !center.ToIntVec3().InBounds(nativeMap)) return;
            contactRecorded = true; history.Clear();
            RememberDirection(motion);
            Vector3 incoming = heading.sqrMagnitude > .000001f ? heading : Vector3.forward;
            nativeMap.GetComponent<QuasarPresentationMapComponent>().Contact(center, incoming,
                absorption ? .3f : Math.Min(1.5f, Math.Max(.01f, radius)), absorption, Props.impactTicks, parent.thingIDNumber);
            ++ActualContactRecords; if (absorption) ++AbsorptionRecords;
        }
        public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish) { history.Clear(); base.PostDeSpawn(map, mode); }
        public override void PostExposeData()
        { base.PostExposeData(); if (Scribe.mode == LoadSaveMode.LoadingVars) { history.Clear(); nativeMap = null; nativeGame = null; contactRecorded = false; heading = Vector3.zero; } }
    }

    public sealed class QuasarPresentationMapComponent : MapComponent
    {
        struct ContactEvent { internal Vector3 Center, Incoming; internal float Radius; internal bool Absorbed; internal int Tick, Life, Seed; }
        readonly List<ContactEvent> contacts = new List<ContactEvent>(64);
        public int RecordedContacts { get; private set; }
        public int ContactDraws { get; private set; }
        public QuasarPresentationMapComponent(Map map) : base(map) { }
        internal void Contact(Vector3 center, Vector3 incoming, float radius, bool absorbed, int life, int seed)
        {
            if (!QuasarPresentation.World(map) || radius <= 0) return;
            if (contacts.Count >= 64) contacts.RemoveAt(0);
            contacts.Add(new ContactEvent { Center = center, Incoming = incoming, Radius = radius, Absorbed = absorbed, Tick = GenTicks.TicksGame, Life = life, Seed = seed }); ++RecordedContacts;
        }
        public override void MapComponentTick()
        {
            int now = GenTicks.TicksGame;
            for (int i = contacts.Count - 1; i >= 0; --i)
                if (now < contacts[i].Tick || now - contacts[i].Tick >= contacts[i].Life) contacts.RemoveAt(i);
        }
        public override void MapComponentDraw()
        {
            if (contacts.Count == 0 || !UnityData.IsInMainThread || !QuasarPresentation.World(map) || Find.CurrentMap != map) return;
            foreach (ContactEvent contact in contacts)
                try { QuasarDrawing.Contact(contact.Center, contact.Incoming, contact.Radius, contact.Absorbed, GenTicks.TicksGame - contact.Tick, contact.Life, contact.Seed); ++ContactDraws; }
                catch (Exception error) { QuasarPresentation.Fault(error); }
        }
        public override void ExposeData() { base.ExposeData(); if (Scribe.mode == LoadSaveMode.LoadingVars) contacts.Clear(); }
        public override void MapRemoved() { contacts.Clear(); base.MapRemoved(); }
    }

    internal static class QuasarPresentation
    {
        internal const string WeaponName = "SEAFHD2_Weapon_LAS_99_Gun", ProjectileName = "SEAFHD2_Projectile_LAS_99_Mode0_Def";
        internal static int FaultCount { get; private set; }
        internal static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        internal static bool Finite(Vector3 value) => Finite(value.x) && Finite(value.y) && Finite(value.z);
        internal static bool World(Map map) => map != null && Current.Game != null && Current.ProgramState == ProgramState.Playing
            && Scribe.mode == LoadSaveMode.Inactive && Current.Game.Maps.Contains(map);
        internal static bool Live(Pawn pawn, Game game, Map map) => game != null && game == Current.Game && World(map)
            && pawn?.Spawned == true && !pawn.Dead && !pawn.Downed && pawn.Map == map;
        internal static void Fault(Exception error)
        { if (++FaultCount == 1) Log.Error("[SEAF HD2] Quasar presentation failed; mechanics/audio owners continue unchanged. " + error); }
    }
}
