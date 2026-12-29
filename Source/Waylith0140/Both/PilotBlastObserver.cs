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
#if LITE_CE
            internal IntVec3 cell;
            internal bool direct;
#endif
        }

        [ThreadStatic] private static Shot active;
        private static readonly ConditionalWeakTable<Explosion, object> utilities = new();
        private static readonly object utility = new();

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
        // CE can detonate an intercepted round through the same Impact(null)
        // as a ground contact, even at knee height. Only remember Lite payloads.
        private static void RecordIntercept(ProjectileCE p)
        {
            if (p is Projectile_HandGrenade || Matches(p.def, p.equipmentDef) ||
                p.equipmentDef?.defName is Ordnance.GL or PilotGun.GR)
                CinematicBlasts.Intercepted(p);
        }

        [HarmonyPatch(typeof(ProjectileCE), "CheckIntercept")]
        private static class ShieldContact
        {
            private static void Postfix(ProjectileCE __instance, bool __result)
            {
                if (__result) RecordIntercept(__instance);
            }
        }

        // The radius overload delegates here. Some interceptors bypass CheckIntercept.
        [HarmonyPatch(typeof(ProjectileCE), nameof(ProjectileCE.InterceptProjectile),
            new[] { typeof(object), typeof(Vector3), typeof(bool) })]
        private static class ShieldRedirect
        {
            private static void Prefix(ProjectileCE __instance) => RecordIntercept(__instance);
        }

        // These CE loads call the explosion API directly. Keep the
        // native instigator, weapon, map and exact projectile pairing.
        [HarmonyPatch(typeof(ProjectileCE), nameof(ProjectileCE.Impact))]
        private static class DirectPayload
        {
            private static void Prefix(ProjectileCE __instance, out Shot __state)
            {
                __state=active;
                var p=__instance;
                if (p.traitExplosion is { radius: > 0f })
                {
                    active = null;
                    return;
                }
                if (p is Projectile_HandGrenade)
                {
                    active = new Shot { round=p, map=p.Map, direct=true };
                    return;
                }
                active = (p.equipmentDef?.defName==Ordnance.GL && Ordnance.Direct(p.def.defName)) ||
                    p.equipmentDef?.defName==PilotGun.GR &&
                    p.def.defName is "SEAFHD2_Projectile_85mm_recoilless_HE" or
                        "SEAFHD2_Projectile_85mm_recoilless_Frag" or "SEAFHD2_Projectile_85mm_recoilless_TFuzed"
                    ? new Shot { round=p, map=p.Map, direct=true }
                    : null;
            }
            private static void Finalizer(Shot __state) => active=__state;
        }

        // CE corrects boundary hits and handles armor before calling the payload
        // comp. Trait explosions and ammo cook-offs are outside this scope.
        [HarmonyPatch(typeof(CompExplosiveCE), nameof(CompExplosiveCE.Explode))]
#else
        // A shield forces an immediate Explode, including for timed throws.
        [HarmonyPatch(typeof(Projectile_Explosive), "Impact")]
        private static class ThrownShield
        {
            private static void Prefix(Projectile_Explosive __instance, bool blockedByShield)
            {
                if (blockedByShield && __instance is Projectile_HandGrenade)
                    CinematicBlasts.Intercepted(__instance);
            }
        }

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
                    ? new Shot { round = p, map = map, cell = pos.ToIntVec3() }
                    : null;
            }
#else
            private static void Prefix(Projectile_BallisticExplosive __instance, bool blockedByShield, out Shot __state)
            {
                __state = active;
                active = !blockedByShield && Matches(__instance.def, __instance.EquipmentDef)
                    ? new Shot { round = __instance, map = __instance.Map }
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
                || explosion.damType == null || utilities.TryGetValue(explosion, out _)) return;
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
#else
            var p = (Projectile)shot.round;
            if (explosion.weapon != p.EquipmentDef || explosion.instigator != p.Launcher) return;
            const bool elevated = false;
#endif
            bool hand = shot.round is Projectile_HandGrenade;
            string round = shot.round.def.defName;
            bool emp = round == Ordnance.Pulse && explosion.damType.defName == "EMP";
            bool smoke = round == Ordnance.Screen && explosion.damType.defName == "Smoke";
            if ((round is Ordnance.Pulse or Ordnance.Screen) && !emp && !smoke) return;
            if (!hand && !emp && !smoke && explosion.damType != DamageDefOf.Bomb &&
                explosion.damType.defName != "BombSuper") return;
            active = null;
            try
            {
                if (hand)
                {
                    if (__1?.Count > 0 && HandBurst.Queue(explosion, shot.round, elevated))
                        utilities.Add(explosion, utility);
                }
                else if (emp || smoke)
                {
                    PilotFx.Discharge(shot.map, explosion.Position.ToVector3Shifted().Yto0(),
                        shot.round.thingIDNumber, emp ? PilotEvent.EMP : PilotEvent.SmokeShell, explosion.radius);
                }
                else if (__1?.Count > 0)
                {
                    // On success CCE owns the burst and tint. On decline the native
                    // fleck stays visible. Neither path should queue a Lite overlay.
                    CinematicBlasts.TryPresent(explosion, shot.round);
                }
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
                if(!utilities.TryGetValue(explosion,out _))return native;
                string fleck=explosion.damType.explosionCellFleck?.defName;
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
