using System;

namespace SEAFHD2.Core
{
    /// <summary>One charge transaction and an absolute saved cooldown, independent of CE ammo ownership.</summary>
    public sealed class FullEnergyChargeState
    {
        public long Generation;
        public long ActiveToken;
        public long EmissionToken;
        public int StartedTick = -1;
        public int CooldownUntil;
        public bool Holding;
        public bool ReleaseRequested;
        public bool CatastropheCommitted;

        public bool Cooling(int now) => now < CooldownUntil;
        public int Age(int now) => ActiveToken == 0 || StartedTick < 0 ? 0 : Math.Max(0, now - StartedTick);
        public long Begin(int now)
        {
            if (ActiveToken != 0 || Cooling(now) || CatastropheCommitted) return 0;
            Generation = Generation == long.MaxValue ? 1 : Generation + 1;
            ActiveToken = Generation;
            StartedTick = now;
            Holding = ReleaseRequested = false;
            return ActiveToken;
        }
        public bool CanRelease(int now, int minimumTicks, int automaticTicks)
        {
            if (ActiveToken == 0 || EmissionToken != 0 || Age(now) < minimumTicks || CatastropheCommitted) return false;
            return ReleaseRequested || (!Holding && Age(now) >= automaticTicks);
        }
        public bool Dangerous(int now, int catastrophicTicks) => catastrophicTicks > 0
            && ActiveToken != 0 && Age(now) >= catastrophicTicks && !CatastropheCommitted;
        public long ReserveEmission(int now, int minimumTicks, int automaticTicks, int catastrophicTicks)
        {
            if (Dangerous(now, catastrophicTicks) || !CanRelease(now, minimumTicks, automaticTicks)) return 0;
            EmissionToken = ActiveToken;
            return EmissionToken;
        }
        public bool CompleteEmission(long token, bool emitted, int now, int cooldownTicks)
        {
            if (token == 0 || token != EmissionToken || token != ActiveToken) return false;
            EmissionToken = 0;
            if (!emitted) return false;
            if (cooldownTicks > 0) CooldownUntil = now > int.MaxValue - cooldownTicks ? int.MaxValue : now + cooldownTicks;
            Cancel();
            return true;
        }
        public bool ClaimCatastrophe(int now, int catastrophicTicks, bool hasAvailableUnit)
        {
            if (!Dangerous(now, catastrophicTicks) || EmissionToken != 0 || !hasAvailableUnit) return false;
            CatastropheCommitted = true;
            Cancel();
            return true;
        }
        public void Cancel()
        {
            ActiveToken = EmissionToken = 0;
            StartedTick = -1;
            Holding = ReleaseRequested = false;
        }
        public void AfterLoad() { Cancel(); Generation = Generation == long.MaxValue ? 1 : Generation + 1; }
        public static float EpochFraction(int age) => Math.Max(0, Math.Min(1, (age - 90) / 60f));
    }
}
