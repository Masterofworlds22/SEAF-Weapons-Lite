using System;

namespace SEAFHD2.Core
{
    public enum MeleeServiceAction { None, Arm, Unload, PlantFlag, RecoverFlag }

    /// <summary>Weapon-owned paid charge and exactly-once service/contact receipts.</summary>
    public sealed class FullMeleeState
    {
        public bool ArmedCharge;
        public bool UseCharge;
        public long Generation;
        public long ActiveToken;
        public MeleeServiceAction ActiveAction;
        public long LastCommittedService;
        public long LastChargedStrike;

        public long Begin(MeleeServiceAction action)
        {
            if (action == MeleeServiceAction.None || ActiveToken != 0 ||
                action == MeleeServiceAction.Arm && ArmedCharge ||
                action == MeleeServiceAction.Unload && !ArmedCharge) return 0;
            ActiveAction = action;
            return ActiveToken = ++Generation;
        }
        public bool IsCurrent(long token, MeleeServiceAction action) => token > 0 && token == ActiveToken && ActiveAction == action;
        public bool CommitService(long token, MeleeServiceAction action)
        {
            if (!IsCurrent(token, action) || token == LastCommittedService) return false;
            LastCommittedService = token;
            ActiveToken = 0; ActiveAction = MeleeServiceAction.None;
            if (action == MeleeServiceAction.Arm) ArmedCharge = true;
            if (action == MeleeServiceAction.Unload) { ArmedCharge = false; UseCharge = false; }
            return true;
        }
        public void Cancel(long token = 0)
        {
            if (token != 0 && token != ActiveToken) return;
            ActiveToken = 0; ActiveAction = MeleeServiceAction.None; ++Generation;
        }
        public bool CommitChargedContact(long strikeSerial)
        {
            if (strikeSerial <= LastChargedStrike || strikeSerial <= 0 || !ArmedCharge || !UseCharge || ActiveToken != 0) return false;
            LastChargedStrike = strikeSerial;
            ArmedCharge = false; UseCharge = false;
            return true;
        }
    }
    public static class FullMeleeGeometry
    {
        public static bool InForwardCone(double dx, double dz, double forwardX, double forwardZ, double arcDegrees)
        {
            double distance = Math.Sqrt(dx * dx + dz * dz);
            if (distance < 1e-8) return true;
            double forwardLength = Math.Sqrt(forwardX * forwardX + forwardZ * forwardZ);
            if (forwardLength < 1e-8 || arcDegrees <= 0 || arcDegrees > 360) return false;
            double dot = (dx * forwardX + dz * forwardZ) / (distance * forwardLength);
            return dot + 1e-8 >= Math.Cos(arcDegrees * Math.PI / 360);
        }
        public static bool CanReach(double distance, double maximumReach) =>
            !double.IsNaN(distance) && !double.IsInfinity(distance) && distance >= 0 && distance <= maximumReach + 1e-5;
    }
}
