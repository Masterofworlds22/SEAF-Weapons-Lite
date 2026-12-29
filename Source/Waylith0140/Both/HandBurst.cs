using Verse;

namespace SEAFHD2.CE
{
    // Both paths reach this only through the real payload's ExplosionStart.
    // Match equipment as well as projectile. CE ammo-stack cookoffs have no
    // paired throw and must retain their own effects.
    internal static class HandBurst
    {
        private const string Item="SEAFHD2_Grenade_G_", Round="SEAFHD2_Projectile_G_";
        // Return true only for a utility cue owned by Lite.
        internal static bool Queue(Explosion e, Thing shot, bool high)
        {
            if(e.affectedAngle.HasValue || e.excludeRadius>0 || e.overrideCells!=null ||
                e.radius<=0 || !QuasarPresentation.Finite(e.radius) || e.damType==null ||
                e.damType!=e.projectile.projectile?.damageDef)return false;
            var center=e.Position.ToVector3Shifted().Yto0();
            if(!PilotFx.Visible(e.Map,center))return false;
            PilotEvent kind;
            int ticks;
            switch(e.projectile.defName,e.weapon?.defName,e.damType.defName)
            {
                case (Round+"6_Grenade",Item+"6_Thrown","Bomb"):
                case (Round+"12_Grenade",Item+"12_Thrown","Bomb"):
                case (Round+"16_Grenade",Item+"16_Thrown","Bomb"):
                    CinematicBlasts.TryPresent(e, shot);
                    return false;
#if LITE_CE
                case (Round+"10_Grenade",Item+"10_Thrown","PrometheumFlame"):
#else
                case (Round+"10_Grenade",Item+"10_Thrown","Flame"):
#endif
                    kind=PilotEvent.Incendiary; ticks=17; break;
                case (Round+"3_Grenade",Item+"3_Thrown","Smoke"):
                    kind=PilotEvent.SmokeVent; ticks=24; break;
                case (Round+"23_Grenade",Item+"23_Thrown","SEAFHD2_UniversalStun"):
                    kind=PilotEvent.StunPulse; ticks=14; break;
                default: return false;
            }
            var fx=e.Map.GetComponent<PilotFx>();
            if(fx==null)return false;
            fx.ThrowBurst(kind,center,shot.thingIDNumber,e.radius,ticks,high,false);
            return true;
        }
    }
}
