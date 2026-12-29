using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using RimWorld;
using Verse;
#if LITE_CE
using CombatExtended;
#endif

namespace SEAFHD2.CE
{
    // Optional, presentation only. No assembly reference or load-order edge to CCE.
    // The native explosion is already running and still owns sound, damage and RNG.
    internal static class CinematicBlasts
    {
        private const string Package = "mow.fieldeffects";
        private static readonly ConditionalWeakTable<Explosion, object> offered = new();
        private static readonly ConditionalWeakTable<Thing, object> intercepted = new();
        private static readonly object token = new();
        private static Func<Explosion, bool> present = Resolve();

        internal static void Intercepted(Thing shot)
        {
            if (present != null) intercepted.GetOrCreateValue(shot);
        }

        private static Func<Explosion, bool> Resolve()
        {
            try
            {
                foreach (var pack in LoadedModManager.RunningModsListForReading)
                {
                    if (!string.Equals(pack.PackageIdPlayerFacing, Package, StringComparison.OrdinalIgnoreCase))
                        continue;
                    foreach (var assembly in pack.assemblies.loadedAssemblies)
                    {
                        var api = assembly.GetType("FieldEffects.ExplosionsV1");
                        var method = api?.GetMethod("TryPresent", BindingFlags.Static | BindingFlags.Public |
                            BindingFlags.DeclaredOnly | BindingFlags.ExactBinding, null, new[] { typeof(Explosion) }, null);
                        if (method != null && method.ReturnType == typeof(bool) && !method.ContainsGenericParameters)
                            return (Func<Explosion, bool>)method.CreateDelegate(typeof(Func<Explosion, bool>));
                    }
                    break; // CCE RC2 and older have no explosion handoff.
                }
            }
            catch (Exception error) { Warn(error); }
            return null;
        }

        private static void Warn(Exception error) =>
            Log.WarningOnce("[SEAF Weapons Lite] Using native blast visuals after a CCE error. " + error, 132480914);

#if LITE_CE
        private static readonly FieldInfo FuseClock = typeof(ProjectileCE_Bursting)
            .GetField("ticksToBurst", BindingFlags.Instance | BindingFlags.NonPublic);

        private static bool GroundContact(Explosion e, Thing shot)
        {
            if (e is not ExplosionCE ce || ce.toBeMerged || !float.IsFinite(ce.height) ||
                ce.height >= CollisionVertical.WallCollisionHeight) return false;
            if (shot is Projectile_ProximityFlakCE flak && flak.ProximityBurst) return false;
            // Both launchers also hit solid targets before their time fuse expires.
            // Never infer a ground hit from a low burst or an unreadable timer.
            if (shot.def.defName is Ordnance.Timed or "SEAFHD2_Projectile_85mm_recoilless_TFuzed")
                return shot is ProjectileCE_Bursting timed && FuseClock?.GetValue(timed) is int left && left > 0;
            return true;
        }
#endif

        // Called only from the matched payload's ExplosionStart. A rejected event
        // and an unavailable provider leave the complete stock presentation intact.
        internal static bool TryPresent(Explosion e, Thing shot)
        {
            if (present == null || offered.TryGetValue(e, out _) || intercepted.TryGetValue(shot, out _))
                return false;
            if ((e.damType != DamageDefOf.Bomb && e.damType?.defName != "BombSuper") ||
                e.damType.explosionCellFleck?.defName != "BlastDry" || e.damType.explosionCellMote != null ||
                !float.IsFinite(e.radius) || e.radius <= 0f || e.affectedAngle.HasValue ||
                e.excludeRadius != 0f || e.overrideCells != null ||
                e.Map != Find.CurrentMap || !e.Position.InBounds(e.Map) || e.Position.Fogged(e.Map)) return false;
            // Preserve the CE GR-8 HE's native filth without adding a second scar.
            if (e.preExplosionSpawnSingleThingDef?.defName == "Filth_BlastMark" ||
                e.projectile?.projectile?.preExplosionSpawnSingleThingDef?.defName == "Filth_BlastMark") return false;
#if LITE_CE
            if (!GroundContact(e, shot)) return false;
#endif
            // A CE survivor can restart. Mark before calling out, including on a
            // decline, so reentry cannot retry the same explosion as a new blast.
            offered.Add(e, token);
            try { return present(e); }
            catch (Exception error)
            {
                present = null;
                Warn(error);
                return false;
            }
        }
    }
}
