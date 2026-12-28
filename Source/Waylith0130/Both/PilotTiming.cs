using System;

namespace SEAFHD2.CE
{
    // Pure time functions shared by both combat variants and the offline tests.
    internal static class PilotTiming
    {
        // Always burning. Clip the flame only to the space behind its nozzle.
        internal static float JetPlume(float clearance,float exhaust) =>
            Math.Clamp(clearance,0f,exhaust*.81f);
        internal const float Warm = .09f;
        internal const int StrokeTicks = 12, StopDelay = 10, WispTicks = 75, WakeTicks = 35, BlastTicks = 48;
        internal static float Cool(float previous, int ticks)
        {
            float age = Math.Max(0,ticks);
            float tail = Math.Max(0,age-4)/720f;
            return Math.Clamp(previous - Math.Min(age,4)/158f - tail*tail, 0, 1);
        }
        internal static float Charge(float previous, int last, int tick, float gain=.06f) =>
            Math.Min(1f, (last < 0 || tick < last ? 0 : Cool(previous, tick-last)) + gain);
        // The rifle response is cosmetic and fades between attacks. A
        // single cold shot stays below the warmth and drift threshold.
        internal const float RifleWarm = .23f;
        internal static float RifleCool(float previous, int ticks) =>
            Math.Clamp(previous - Math.Max(ticks,0)/120f,0f,1f);
        internal static float RifleCharge(float previous, int last, int now) =>
            Math.Min(1f,(last<0 || now<last ? 0f : RifleCool(previous,now-last))+.20f);
        // One rapid pistol discharge must dim before the following one.
        internal static float CompactPulse(int age,bool heavy) => age switch {
            0=>1f, 1=>heavy?.76f:.56f, 2 when heavy=>.31f, _=>0f
        };
        internal static float ShellPulse(int age,bool quick) => age switch {
            0=>1f, 1=>quick?.74f:.88f, 2=>quick?.27f:.55f, 3 when !quick=>.21f, _=>0f
        };

        // At most three distinct contact points in the XZ plane per shell.
        // Remember the first two only. A third accepted point closes the group.
        internal struct PelletGroup
        {
            const float Gap = .75f;
            float ax,az,bx,bz;
            internal int Count { get; private set; }
            static bool Near(float dx,float dz) => dx*dx+dz*dz<Gap*Gap;
            internal bool Keep(float x,float z,int limit)
            {
                if(Count>=limit || Count>=3 || Count>0 && Near(x-ax,z-az) ||
                    Count>1 && Near(x-bx,z-bz))return false;
                if(Count==0){ax=x;az=z;}
                if(Count==1){bx=x;bz=z;}
                Count++;
                return true;
            }
        }
        internal static int FiredCase(int pending) => Math.Clamp(pending,0,5)+1;
        internal static int TakeCases(ref int pending,int requested)
        {
            pending=Math.Clamp(pending,0,6);
            int n=Math.Clamp(requested,0,pending);
            pending-=n;
            return n;
        }
        internal static float Offset(int age)
        {
            if (age < 0 || age >= StrokeTicks) return 0;
            if (age < 2) return age == 0 ? .017f : .044f;
            float t = (age-2)/(float)(StrokeTicks-2);
            return .052f*(1f-t*t*(3f-2f*t));
        }
        internal static float Motor(int age)
        {
            if (age < 0 || age >= 18) return 0;
            float t = Math.Max(0,age - 8)/10f;
            return 1f-t*t*(3-2*t);
        }
        // Keep the first motor cone wholly outside the open end of the tube.
        internal static float JetLength(float available,float power,int seed) =>
            Math.Min(Math.Max(0,available),(.82f+.30f*Noise(seed))*(.55f+.45f*power));
        internal static bool Tracer(bool heavy, int ordinal,int cadence=4) => ordinal>0 && (heavy || (ordinal-1)%cadence==0);
        internal static float Noise(int seed)
        {
            unchecked
            {
                uint x = (uint)seed * 0x9e3779b9u;
                x ^= x >> 16; x *= 0x7feb352du; x ^= x >> 15; x *= 0x846ca68bu;
                return ((x ^ (x >> 16)) & 65535)/65535f;
            }
        }
    }
}
