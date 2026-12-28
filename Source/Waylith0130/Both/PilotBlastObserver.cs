using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
#if LITE_CE
using CombatExtended;
#endif

namespace SEAFHD2.CE
{
    // Observe the payload call and the native explosion it actually starts.
    // An impact, a spent tube or a projectile disappearing is insufficient.
    [HarmonyPatch(typeof(DamageWorker), nameof(DamageWorker.ExplosionStart))]
    internal static class PilotBlastObserver
    {
        private sealed class Shot
        {
            internal Thing round;
            internal Map map;
            internal Vector3 origin;
#if LITE_CE
            internal IntVec3 cell;
            internal bool direct;
#endif
        }

        [ThreadStatic] private static Shot active;
        private static readonly ConditionalWeakTable<Explosion, object> rendered = new();
        private static readonly object marker = new(), utility = new();

        private static bool Matches(ThingDef round, ThingDef gun) => round?.defName switch
        {
            Ordnance.APHE or Ordnance.HE => gun?.defName==Ordnance.Jar,
#if LITE_CE
            Ordnance.HEDP => gun?.defName==Ordnance.GL,
#else
            Ordnance.Grenade => gun?.defName==Ordnance.GL,
#endif
            "SEAFHD2_Projectile_20mm_autocannon_AP_HE" => gun?.defName == "SEAFHD2_Weapon_AC_8_Gun",
#if LITE_CE
            "SEAFHD2_Projectile_20mm_autocannon_Flak" => gun?.defName == "SEAFHD2_Weapon_AC_8_Gun",
#endif
            "SEAFHD2_Projectile_EAT_17_HEAT" => gun?.defName == PilotGun.EAT,
            PilotGun.Missile => gun?.defName == PilotGun.MLS,
            "SEAFHD2_Projectile_85mm_recoilless_HEAT" or
            "SEAFHD2_Projectile_85mm_recoilless_HEDP" => gun?.defName == PilotGun.GR,
            _ => false
        };

#if LITE_CE
        private static readonly System.Reflection.FieldInfo fuseClock = AccessTools.Field(typeof(ProjectileCE_Bursting), "ticksToBurst");

        // These CE loads call the explosion API directly. Keep the
        // native instigator, weapon, map and exact projectile pairing.
        [HarmonyPatch(typeof(ProjectileCE), nameof(ProjectileCE.Impact))]
        private static class DirectPayload
        {
            private static void Prefix(ProjectileCE __instance, out Shot __state)
            {
                __state=active;
                var p=__instance;
                if(p is Projectile_HandGrenade)
                {
                    active = p.traitExplosion is { radius: >0f } ? null :
                        new Shot { round=p, map=p.Map, direct=true };
                    return;
                }
                active = (p.equipmentDef?.defName==Ordnance.GL && Ordnance.Direct(p.def.defName)) ||
                    p.equipmentDef?.defName==PilotGun.GR &&
                    p.def.defName is "SEAFHD2_Projectile_85mm_recoilless_HE" or
                        "SEAFHD2_Projectile_85mm_recoilless_Frag" or "SEAFHD2_Projectile_85mm_recoilless_TFuzed"
                    ? new Shot { round=p, map=p.Map, direct=true, origin=new Vector3(p.origin.x,0,p.origin.y) }
                    : null;
            }
            private static void Finalizer(Shot __state) => active=__state;
        }

        // CE corrects boundary hits and handles armor before calling the payload
        // comp. Trait explosions and ammo cook-offs are outside this scope.
        [HarmonyPatch(typeof(CompExplosiveCE), nameof(CompExplosiveCE.Explode))]
#else
        // Delayed throws land in Impact and call Explode on a later tick.
        // Vanilla destroys the projectile before starting the explosion.
        [HarmonyPatch(typeof(Projectile_Explosive), "Explode")]
        private static class ThrownPayload
        {
            private static void Prefix(Projectile_Explosive __instance, out Shot __state)
            {
                __state=active;
                active=__instance is Projectile_HandGrenade p ? new Shot { round=p, map=p.Map } : null;
            }
            private static void Finalizer(Shot __state) => active=__state;
        }

        [HarmonyPatch(typeof(Projectile_BallisticExplosive), "Impact")]
#endif
        private static class Payload
        {
#if LITE_CE
            private static void Prefix(CompExplosiveCE __instance, Thing instigator, Vector3 pos, Map map, out Shot __state)
            {
                __state = active;
                active = __instance.parent is ProjectileCE p && p == instigator && Matches(p.def, p.equipmentDef)
                    ? new Shot { round = p, map = map, origin = new Vector3(p.origin.x, 0, p.origin.y), cell = pos.ToIntVec3() }
                    : null;
            }
#else
            private static void Prefix(Projectile_BallisticExplosive __instance, Vector3 ___origin, out Shot __state)
            {
                __state = active;
                active = Matches(__instance.def, __instance.EquipmentDef)
                    ? new Shot { round = __instance, map = __instance.Map, origin = ___origin }
                    : null;
            }
#endif
            private static void Finalizer(Shot __state) => active = __state;
        }

        private static void Postfix(Explosion explosion, List<IntVec3> __1, bool __runOriginal)
        {
            Shot shot = active;
            if (shot == null || !__runOriginal || !explosion.doVisualEffects || explosion.projectile != shot.round.def
                || !explosion.Spawned || explosion.Map != shot.map
                || rendered.TryGetValue(explosion, out _)) return;
#if LITE_CE
            // MergeWith can replace the instigator. Only the surviving explosion
            // reaches ExplosionStart, at its actual cell and final radius.
            if (!(explosion is ExplosionCE ce) || ce.toBeMerged) return;
            if (shot.direct)
            {
                var p=(ProjectileCE)shot.round;
                if (explosion.weapon != p.equipmentDef || explosion.instigator != p.launcher) return;
            }
            else if (ce.Position != shot.cell || ce.weapon != null) return;
            bool elevated = ce.height >= CollisionVertical.WallCollisionHeight;
            if (shot.round.def.defName==Ordnance.Timed && shot.round is ProjectileCE_Bursting timed &&
                fuseClock?.GetValue(timed) is int ticks)
                elevated = ticks==0 && ce.height>.05f;
#else
            var p = (Projectile)shot.round;
            if (explosion.weapon != p.EquipmentDef || explosion.instigator != p.Launcher) return;
            const bool elevated = false;
#endif
            if(shot.round is Projectile_HandGrenade)
            {
                active=null;
                try
                {
                    if(__1?.Count>0 && HandBurst.Queue(explosion,shot.round.thingIDNumber,elevated))
                        rendered.Add(explosion,explosion.damType==DamageDefOf.Bomb ? marker : utility);
                }
                catch(Exception error) { PilotFx.Warn(error); }
                return;
            }
            bool emp=shot.round.def.defName==Ordnance.Pulse && explosion.damType?.defName=="EMP";
            bool smoke=shot.round.def.defName==Ordnance.Screen && explosion.damType?.defName=="Smoke";
            if(shot.round.def.defName is Ordnance.Pulse or Ordnance.Screen ? !(emp || smoke) :
               explosion.damType!=DamageDefOf.Bomb) return;
            active = null;
            Vector3 center = explosion.Position.ToVector3Shifted().Yto0();
            Vector3 direction = (center - shot.origin).Yto0().normalized;
            try
            {
                if(emp || smoke)
                {
                    // Utility payloads keep every native visual, damage event and gas cell.
                    PilotFx.Discharge(shot.map,center,shot.round.thingIDNumber,
                        emp ? PilotEvent.EMP : PilotEvent.SmokeShell,explosion.radius);
                    return;
                }
                if (PilotFx.Blast(shot.map, center, direction, shot.round.def, shot.round.thingIDNumber, explosion.radius, elevated))
                    rendered.Add(explosion, marker);
            }
            catch (Exception error)
            {
                // The caller still has to play audio and finish initializing damage.
                Log.WarningOnce("[SEAF Weapons Lite] Keeping native explosion effects. " + error, 132480913);
            }
        }

        // ThrowExplosionCell consumes gameplay RNG for rotation, setup and dust.
        // Keep that exact call and change only the square's per-instance tint.
        [HarmonyPatch(typeof(DamageWorker), nameof(DamageWorker.ExplosionAffectCell))]
        private static class CellTint
        {
            private static Color Tint(Color native, Explosion explosion)
            {
                if(!rendered.TryGetValue(explosion,out var style))return native;
                string fleck=explosion.damType.explosionCellFleck?.defName;
                if(style==marker)return fleck=="BlastDry" ? Color.clear : native;
                // These two large cell sprites hide the canister and ignition.
                // Keep the native smoke grid, fire, ambient dust and all calls.
                return (explosion.damType.defName,fleck) switch
                {
                    ("Smoke","BlastExtinguisher") => Color.clear,
                    ("Flame" or "PrometheumFlame","BlastFlame") => Color.clear,
                    _ => native
                };
            }

            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                var code = new List<CodeInstruction>(instructions);
                var emit = AccessTools.DeclaredMethod(typeof(FleckMaker), nameof(FleckMaker.ThrowExplosionCell),
                    new[] { typeof(IntVec3), typeof(Map), typeof(FleckDef), typeof(Color) });
                if (emit == null) return code;
                int at = code.FindIndex(i => i.Calls(emit));
                if (at < 0 || code.FindLastIndex(i => i.Calls(emit)) != at
                    || code[at].labels.Count != 0 || code[at].blocks.Count != 0) return code;
                code.Insert(at, new CodeInstruction(OpCodes.Ldarg_1));
                code.Insert(at + 1, CodeInstruction.Call(typeof(CellTint), nameof(Tint)));
                return code;
            }
        }
    }
}
