using System;
using RimWorld;
using Verse;
#if LITE_CE
using CombatExtended;
#endif

namespace SEAFHD2.CE
{
    public sealed class CompProperties_SpentTube : CompProperties
    {
        public CompProperties_SpentTube() { compClass = typeof(SpentTube); }
    }

    // The existing sealed-launcher logic alone decides when a launcher
    // disappears. Keep its last real firing site through a guided save.
    public sealed class SpentTube : ThingComp
    {
        int mapId = -1;
        IntVec3 site = IntVec3.Invalid;
        bool acrossMap;

        internal void Observe(Pawn pawn, Thing shot, UnityEngine.Vector3 bearing)
        {
            string expected = parent.def.defName == PilotGun.EAT
                ? "SEAFHD2_Projectile_EAT_17_HEAT" : "SEAFHD2_Projectile_MLS_4X_HEAT";
            if (shot.def.defName != expected) return;
            mapId = pawn.Map.uniqueID;
            site = pawn.Position;
            acrossMap = Math.Abs(bearing.x)>=Math.Abs(bearing.z);
        }

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref mapId, "seafTubeMap", -1);
            Scribe_Values.Look(ref site, "seafTubeSite", IntVec3.Invalid);
            Scribe_Values.Look(ref acrossMap, "seafTubeSideways");
        }

        bool Empty
        {
            get
            {
#if LITE_CE
                // Verb_ShootCEOneUse consumes the EAT on its only launch.
                // Its empty/failure path doesn't have a confirmed missile.
                return parent.def.defName == PilotGun.EAT || parent.TryGetComp<CompAmmoUser>()?.CurMagCount == 0;
#else
                return parent.TryGetComp<CompSealedLauncher>()?.RemainingTubes == 0;
#endif
            }
        }

        public override void PostDestroy(DestroyMode mode, Map previousMap)
        {
            base.PostDestroy(mode, previousMap);
            if (mode != DestroyMode.Vanish || mapId < 0 || !site.IsValid || !Empty) return;
            int source = mapId;
            mapId = -1;
            try
            {
                var map = previousMap?.uniqueID == source ? previousMap : Find.Maps.Find(m => m.uniqueID == source);
                if (map == null || !site.InBounds(map)) return;
                var def = DefDatabase<ThingDef>.GetNamed(parent.def.defName == PilotGun.EAT
                    ? "SEAFHD2_Filth_SpentEAT" : "SEAFHD2_Filth_SpentMLS");
                // Prefer a free tile beside the shooter. Never propagate the
                // filth to another cell or replace a previous tube of this type.
                Rand.PushState(parent.thingIDNumber);
                try
                {
                    for (int i = 0; i < 5; ++i)
                    {
                        // Throw to the side before considering the firing lane.
                        // In CE the EAT is discarded while its rocket is live.
                        IntVec3 side = acrossMap ? IntVec3.South : IntVec3.East;
                        IntVec3 other = acrossMap ? IntVec3.East : IntVec3.South;
                        IntVec3 c = i switch { 0=>site+side, 1=>site-side, 2=>site, 3=>site+other, _=>site-other };
                        if (!c.InBounds(map) || !c.Walkable(map) || c.GetEdifice(map) != null ||
                            c.GetFirstThing(map, def) != null || c.GetTerrain(map).IsWater ||
                            (i != 2 && c.GetFirstPawn(map) != null)) continue;
                        if (FilthMaker.TryMakeFilth(c, map, def, out Filth f, count: 1, shouldPropagate: false)
                            && f?.Spawned == true)
                        {
                            map.GetComponent<PilotFx>().Discards++;
                            break;
                        }
                    }
                }
                finally { Rand.PopState(); }
            }
            catch (Exception e)
            {
                // The real launcher has already been consumed. CE must still be
                // able to select the next gun even when a map is unloading.
                Log.WarningOnce("[SEAF Weapons Lite] Spent launcher could not be placed. " + e, 1300044);
            }
        }
    }
}
