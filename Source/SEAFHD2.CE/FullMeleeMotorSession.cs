using System;

namespace SEAFHD2.CE
{
    // Transient presentation state only. Never serialized or used by combat/work.
    public sealed class FullMeleeMotorSession
    {
        public const float StartSeconds = .300f;
        public bool Active { get; private set; }
        public bool Suspended { get; private set; }
        public bool Started { get; private set; }

        // Returns one natural end claim, before an optional sound callback.
        public bool Observe(bool validContext, bool paused, bool eligible)
        {
            if (!validContext) { Reset(); return false; }
            if (paused) { Suspended = true; return false; }
            if (Suspended)
            {
                Suspended = false;
                Active = eligible;
                if (!eligible) Started = false;
                return false;
            }
            bool shutdown = Active && Started && !eligible;
            Active = eligible;
            if (!eligible) Started = false;
            return shutdown;
        }
        public void MarkStarted() { if (Active && !Suspended) Started = true; }
        public bool Finish() => Observe(true, false, false);
        public void Reset() { Active = false; Suspended = false; Started = false; }
        public static float StartVolume(float elapsedSeconds)
        {
            if (float.IsNaN(elapsedSeconds) || float.IsInfinity(elapsedSeconds) || elapsedSeconds <= 0) return 0;
            return Math.Min(1, elapsedSeconds / StartSeconds);
        }
    }
}
