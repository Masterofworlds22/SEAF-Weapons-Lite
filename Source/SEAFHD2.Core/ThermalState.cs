using System;

namespace SEAFHD2.Core
{
    /// <summary>Game-independent state machine. Ticks are absolute simulation ticks at 60 Hz.</summary>
    public sealed class ThermalState
    {
        public const float Epsilon = 0.0001f;
        public float Heat;
        public bool InstalledSink = true;
        public bool Burned;
        public bool CoolingLocked;
        public int LastUpdateTick = -1;
        public int LastEmissionTick = -1;
        public long Generation;
        public long ActiveReplacement;
        public long CommittedReplacement;
        public int ReplacementReadyTick;
        private long emissionReservation;

        public void Advance(int tick, float coolingPerSecond, int coolingDelayTicks, float resumeHeat)
        {
            if (LastUpdateTick < 0 || tick < LastUpdateTick)
            {
                LastUpdateTick = tick;
                return;
            }
            if (InstalledSink && !Burned)
            {
                int from = Math.Max(LastUpdateTick, LastEmissionTick < 0 ? LastUpdateTick : LastEmissionTick + coolingDelayTicks);
                Heat = Math.Max(0f, Heat - Math.Max(0, tick - from) * coolingPerSecond / 60f);
                if (CoolingLocked && Heat <= resumeHeat + Epsilon)
                    CoolingLocked = false;
            }
            LastUpdateTick = tick;
        }

        public bool CanEmit(bool allowSpending, float capacity, float heatPerEvent, float stopFraction)
        {
            if (!InstalledSink || Burned || ActiveReplacement != 0)
                return false;
            if (allowSpending)
                CoolingLocked = false;
            if (CoolingLocked)
                return false;
            if (!allowSpending && (Heat + heatPerEvent > capacity * stopFraction + Epsilon || Heat + heatPerEvent >= capacity - Epsilon))
            {
                CoolingLocked = true;
                return false;
            }
            return true;
        }

        public long ReserveEmission(bool allowSpending, float capacity, float heatPerEvent, float stopFraction)
        {
            if (emissionReservation != 0 || !CanEmit(allowSpending, capacity, heatPerEvent, stopFraction))
                return 0;
            emissionReservation = ++Generation;
            return emissionReservation;
        }

        /// <summary>Commit after the firing adapter establishes actual projectile emission, even on a late false return.</summary>
        public bool CommitEmission(long token, bool emitted, int tick, float capacity, float heatPerEvent)
        {
            if (token == 0 || emissionReservation != token)
                return false;
            emissionReservation = 0;
            if (!emitted)
                return false;
            Heat = Math.Min(capacity, Heat + heatPerEvent);
            LastEmissionTick = LastUpdateTick = tick;
            if (Heat >= capacity - Epsilon)
                Burned = true;
            return true;
        }

        public long BeginReplacement(int tick, int durationTicks)
        {
            if (ActiveReplacement != 0)
                return 0;
            emissionReservation = 0;
            ActiveReplacement = ++Generation;
            ReplacementReadyTick = tick + Math.Max(1, durationTicks);
            return ActiveReplacement;
        }

        public void CancelReplacement(long token)
        {
            if (token == 0 || ActiveReplacement != token)
                return;
            ActiveReplacement = 0;
            ++Generation;
        }

        /// <summary>Validate the resource callback before mutating thermal state; the callback must consume exactly one item without yielding.</summary>
        public bool CompleteReplacement(long token, int tick, Func<bool> consumeOneSink)
        {
            if (token == 0 || ActiveReplacement != token || token == CommittedReplacement || tick < ReplacementReadyTick)
                return false;
            if (consumeOneSink == null || !consumeOneSink())
                return false;
            Heat = 0f;
            InstalledSink = true;
            Burned = CoolingLocked = false;
            LastEmissionTick = -1;
            LastUpdateTick = tick;
            CommittedReplacement = token;
            ActiveReplacement = 0;
            return true;
        }

        public void InvalidateTransientTransactions()
        {
            emissionReservation = 0;
            ActiveReplacement = 0;
            ++Generation;
        }
    }
}
