using System;
using System.Collections.Generic;

namespace SEAFHD2.Core
{
    public enum PrimaryInjuryKind { Sharp, Blunt }

    /// <summary>One source-event/victim budget; identities persist until that event is retired.</summary>
    public sealed class FullControlReceiptState
    {
        public float RawApplied;
        public bool Closed;
        public bool Attempted;
        public bool LegacyContributed;
        public HashSet<int> Contacts = new HashSet<int>();

        public float Claim(int contactId, float rawContribution, float rawCap, bool gateOpen)
        {
            if (Closed || !Contacts.Add(contactId)) return 0;
            if (!gateOpen) { Closed = true; return 0; }
            if (!Finite(rawContribution) || !Finite(rawCap) || rawContribution <= 0 || rawCap <= 0) return 0;
            float delta = Math.Min(rawContribution, Math.Max(0, rawCap - RawApplied));
            RawApplied += delta;
            return delta;
        }
        public static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }

    /// <summary>
    /// Target-owned new bank and the common gate shared with legacy banks. The
    /// adapter observes actual native stun transitions; requested durations never
    /// manufacture a recovery deadline. Tick arithmetic is absolute and saved.
    /// </summary>
    public sealed class FullControlState
    {
        public float Buildup;
        public int LastHitTick = -1;
        public int LastUpdateTick = -1;
        public int RecoveryUntil;
        public bool ObservedNativeStun;
        public int LastObservedTick = -1;
        public long LastAcceptedEvent;
        public const int RecoveryTicks = 120;

        /// <returns>True when external banks must be cleared.</returns>
        public bool ObserveNative(int tick, bool active)
        {
            LastObservedTick = tick;
            if (active)
            {
                bool newlyObserved = !ObservedNativeStun;
                ObservedNativeStun = true;
                ClearBank(tick);
                return newlyObserved;
            }
            if (ObservedNativeStun)
            {
                ObservedNativeStun = false;
                RecoveryUntil = Math.Max(RecoveryUntil, tick + RecoveryTicks);
                ClearBank(tick);
                return true;
            }
            return false;
        }
        public bool GateOpen(int tick, bool nativeActive) => !nativeActive && !ObservedNativeStun && tick >= RecoveryUntil;
        public void ClearBank(int tick)
        {
            Buildup = 0;
            LastHitTick = -1;
            LastUpdateTick = tick;
        }
        public void Advance(int tick)
        {
            if (LastUpdateTick >= 0 && LastHitTick >= 0)
            {
                int from = Math.Max(LastUpdateTick, LastHitTick + 30);
                Buildup = Math.Max(0, Buildup - Math.Max(0, tick - from) * .2f / 60f);
            }
            LastUpdateTick = tick;
        }
        public bool Contribute(int tick, float rawDelta, float bodySize, bool nativeActive)
        {
            Advance(tick);
            if (!GateOpen(tick, nativeActive) || !FullControlReceiptState.Finite(rawDelta) || rawDelta <= 0) return false;
            if (!FullControlReceiptState.Finite(bodySize)) return false;
            LastHitTick = tick;
            Buildup += rawDelta / Math.Max(1, bodySize);
            if (Buildup + .00001f < 1) return false;
            ClearBank(tick);
            return true;
        }
        public void AcceptNativeStun(int tick, long serial)
        {
            LastAcceptedEvent = serial;
            ObserveNative(tick, true);
        }
    }
}
