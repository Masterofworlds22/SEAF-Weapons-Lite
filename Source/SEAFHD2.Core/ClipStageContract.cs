using System;

namespace SEAFHD2.Core
{
    /// <summary>Pure arithmetic shared by the reload job and offline transaction tests.</summary>
    public static class ClipStageContract
    {
        public const int MagazineCapacity = 10;
        public const int ClipSize = 5;

        public static bool CanBegin(int loaded, int available, bool usesAmmo)
        {
            return loaded >= 0 && loaded <= MagazineCapacity - ClipSize
                && (!usesAmmo || available >= ClipSize);
        }

        public static int DurationTicks(int loaded, int firstStageTicks, int nextStageTicks, float reloadSpeed,
            float reloadFactor = 1f)
        {
            if (!CanBegin(loaded, ClipSize, true)) throw new ArgumentOutOfRangeException(nameof(loaded));
            if (float.IsNaN(reloadSpeed) || float.IsInfinity(reloadSpeed) || reloadSpeed <= 0) reloadSpeed = 0.01f;
            if (float.IsNaN(reloadFactor) || float.IsInfinity(reloadFactor) || reloadFactor <= 0) reloadFactor = 0.01f;
            return Math.Max(1, (int)Math.Ceiling((loaded == 0 ? firstStageTicks : nextStageTicks)
                * (double)reloadFactor / reloadSpeed));
        }

        public static bool CanCommit(int expectedLoaded, int actualLoaded, int available, bool usesAmmo,
            bool tokenMatches, bool ownerMatches, bool ammoMatches)
        {
            return tokenMatches && ownerMatches && ammoMatches && expectedLoaded == actualLoaded
                && CanBegin(actualLoaded, available, usesAmmo);
        }

        public static int LoadedAfterCommit(int loaded)
        {
            if (!CanBegin(loaded, ClipSize, true)) throw new ArgumentOutOfRangeException(nameof(loaded));
            return loaded + ClipSize;
        }
    }
}
