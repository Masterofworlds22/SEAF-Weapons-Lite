using System;

namespace SEAFHD2.Core
{
    /// <summary>Shared arithmetic used by production projectiles and offline state checks.</summary>
    public static class EnergyMath
    {
        public static float RadialDamage(float distance, float innerRadius, float outerRadius, float damage, float edgeFraction)
        {
            if (distance < 0 || outerRadius <= 0 || distance > outerRadius) return 0;
            if (distance <= innerRadius || outerRadius <= innerRadius) return damage;
            float t = (distance - innerRadius) / (outerRadius - innerRadius);
            return damage * (1f - t * (1f - edgeFraction));
        }

        public static float RadialPenetration(float distance, float innerRadius, float outerRadius, float innerAP, float outerAP)
            => distance > outerRadius || distance < 0 ? 0 : distance <= innerRadius ? innerAP : outerAP;

        public static int ThermalSessionBound(float capacity, float heat, int interval, int coolingDelay, float coolingPerSecond)
        {
            float net = heat - Math.Max(0, interval - coolingDelay) * coolingPerSecond / 60f;
            return net > .0001f ? Math.Max(2, (int)Math.Ceiling(capacity / net) + 2) : 100000;
        }
    }

    /// <summary>One target's saved shared control budget. A discharge identifier is globally
    /// unique within this game; multiple contact rays cannot multiply its buildup.</summary>
    public sealed class ArcControlState
    {
        public float Buildup;
        public int LastHitTick = -1;
        public int LastUpdateTick = -1;
        public int RefractoryUntil;
        public long LastDischarge;

        public bool QualifyingHit(long discharge, int tick, float increment, float decayPerSecond, int decayDelayTicks, int refractoryTicks)
        {
            if (discharge == 0 || discharge == LastDischarge) return false;
            if (LastUpdateTick >= 0)
            {
                int from = Math.Max(LastUpdateTick, LastHitTick + decayDelayTicks);
                Buildup = Math.Max(0, Buildup - Math.Max(0, tick - from) * decayPerSecond / 60f);
            }
            LastUpdateTick = tick;
            LastDischarge = discharge;
            if (tick < RefractoryUntil) return false;
            LastHitTick = tick;
            Buildup += increment;
            if (Buildup + .0001f < 1f) return false;
            Buildup = 0;
            RefractoryUntil = tick + refractoryTicks;
            return true;
        }
    }
}
