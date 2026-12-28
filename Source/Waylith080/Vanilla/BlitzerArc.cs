using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace SEAFHD2.CE
{
    // CE emits five pellets in one cast. In vanilla each real EnergyBeamCE
    // resolves synchronously, so reserve one serial for all five native shots.
    public sealed class Verb_BlitzerArc : Verb_Shoot
    {
        public const int RaysPerDischarge = 5;

        protected override bool TryCastShot()
        {
            CompEnergyDischarge discharge = EquipmentSource?.TryGetComp<CompEnergyDischarge>();
            ArcBeamExtension arc = Projectile?.GetModExtension<ArcBeamExtension>();
            if (discharge == null || arc?.arc != true || caster?.Spawned != true || !currentTarget.IsValid) return false;

            LocalTargetInfo requested = currentTarget;
            IntVec3 requestedCell = requested.Cell;
            Map map = caster.Map;
            Vector3 start = caster.DrawPos;
            Vector3 forward = (requested.CenterVector3 - start).Yto0();
            // Match the Arc Thrower's forward cone and retain its friendly-fire
            // risk. Prefer distinct contacts, then return to the requested pawn.
            Pawn[] candidates = map.mapPawns.AllPawnsSpawned
                .Where(v => v != caster && !v.Dead && (v.TrueCenter() - start).Yto0().magnitude <= verbProps.range
                    && Vector3.Angle(forward, (v.TrueCenter() - start).Yto0()) <= arc.acquisitionConeDegrees
                    && GenSight.LineOfSight(caster.Position, v.Position, map, true))
                .OrderBy(v => v == requested.Thing ? 0 : 1)
                .ThenBy(v => (v.TrueCenter() - start).Yto0().sqrMagnitude)
                .ThenBy(v => v.thingIDNumber).Take(RaysPerDischarge).ToArray();

            discharge.Begin();
            bool fired = false;
            try
            {
                for (int ray = 0; ray < RaysPerDischarge && caster.Spawned && caster.Map == map; ++ray)
                {
                    Pawn selected = null;
                    foreach (Pawn pawn in candidates)
                    {
                        if (pawn.Dead || !pawn.Spawned || pawn.Map != map) continue;
                        if (selected == null) selected = pawn;
                        if (!discharge.ContactTargets.Contains(pawn)) { selected = pawn; break; }
                    }
                    if (selected != null)
                    {
                        discharge.ContactTargets.Add(selected);
                        currentTarget = selected;
                    }
                    else if (requested.HasThing && requested.Thing.Map != map) currentTarget = requestedCell;
                    else currentTarget = requested;
                    // Verb.TryCastNextBurstShot owns one report and cooldown.
                    // Each projectile retains native miss, cover and shield checks.
                    fired |= base.TryCastShot();
                }
                return fired;
            }
            finally { currentTarget = requested; }
        }
    }
}
