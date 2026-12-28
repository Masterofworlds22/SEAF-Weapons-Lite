using System;

namespace SEAFHD2.Core
{
    /// <summary>Finite flight/terminal/child budgets. Presentation owns no counters.</summary>
    public sealed class OrdnanceFlightState
    {
        public int Age;
        public double Path;
        public bool Launched, Terminal, PayloadCommitted;
        public int ChildIndex;
        public int Seed;
        public bool Begin(int seed)
        {
            if (Launched || Terminal) return false;
            Launched = true; Seed = seed;
            return true;
        }
        public bool Tick(int lifetime)
        {
            if (!Launched || Terminal || lifetime < 1 || Age >= lifetime)
            { Terminal = true; return false; }
            ++Age; return true;
        }
        public double SafeFraction(double segment, double maximum)
        {
            if (Terminal || double.IsNaN(segment) || double.IsInfinity(segment) || segment < 0 ||
                double.IsNaN(maximum) || double.IsInfinity(maximum) || maximum <= 0) return 0;
            double left = maximum - Path;
            if (left <= 0) return 0;
            return segment <= left ? 1 : left / segment;
        }
        public void AddPath(double distance)
        {
            if (distance >= 0 && !double.IsNaN(distance) && !double.IsInfinity(distance)) Path += distance;
        }
        public bool CommitImpact(bool armed)
        {
            if (Terminal || !Launched) return false;
            Terminal = true;
            return PayloadCommitted = armed;
        }
        public bool ReserveChild(int maximum, out int index)
        {
            index = -1;
            if (!PayloadCommitted || !Launched || maximum < 0 || maximum > 64 || ChildIndex >= maximum) return false;
            index = ChildIndex++;
            return true;
        }
        public static bool Armed(int age, int minimumAge, double horizontalDistance, double minimumDistance, bool inherited)
            => inherited || age >= Math.Max(0, minimumAge) && horizontalDistance >= Math.Max(0, minimumDistance);
        public static int TimedFuse(double distance, double speed)
        {
            if (double.IsNaN(distance) || double.IsInfinity(distance) || distance < 0 || speed <= 0) return 10;
            return Math.Max(10, Math.Min(60, (int)Math.Round(distance / speed * 60, MidpointRounding.AwayFromZero)));
        }
    }
}
