namespace SEAFHD2.CE
{
    // Pure receipt state: sound playback never owns a mechanical transition.
    public sealed class FullLifecycleCueState
    {
        public bool ArmingCommitted;
        public bool ChargeStartCommitted;
        private long readyGeneration = -1;
        public bool ClaimArming(bool armed)
        {
            if (!armed || ArmingCommitted) return false;
            ArmingCommitted = true; return true;
        }
        public void RestoreArmed(bool armed) { ArmingCommitted |= armed; }
        public bool ClaimChargeStart(bool released, bool paid, bool active, int age)
        {
            if (!released || !paid || !active || age != 1 || ChargeStartCommitted) return false;
            ChargeStartCommitted = true; return true;
        }
        public void RestoreChargeStart(bool released, int age)
        { ChargeStartCommitted |= released && age > 0; }
        public bool ClaimReady(long generation, bool active, int age, int fullTicks)
        {
            if (!active || generation <= 0 || fullTicks < 0 || age < fullTicks || readyGeneration == generation) return false;
            readyGeneration = generation; return true;
        }
    }
}
