using SEAFHD2.Core;
using UnityEngine;
using Verse;

namespace SEAFHD2.CE
{
    // Use the same live-session guard as the beam, without the side effects
    // of TryGetBeam (which can stop the session and its audio).
    public sealed partial class CompSustainedBeam
    {
        internal bool ShowingBeam => ContextValid(out _);
    }

    internal static class LaserRecoil
    {
        // Called after CE has calculated the equipment pose. Only the local
        // draw matrix changes. The sprite, heat bar and optical port share it.
        internal static void Apply(Thing gun, float aimAngle, ref Matrix4x4 matrix)
        {
            string name = gun?.def?.defName;
            bool sickle = name == "SEAFHD2_Weapon_LAS_16_Gun";
            if (!sickle && name != "SEAFHD2_Weapon_LAS_5_Gun" &&
                name != "SEAFHD2_Weapon_LAS_7_Gun" && name != "SEAFHD2_Weapon_LAS_98_Gun") return;
            if (!UnityData.IsInMainThread || QuasarExcludeDynamicCacheBake.Depth != 0 ||
                CombatExtended.Controller.settings?.RecoilAnim != true) return;
            var thermal = gun.TryGetComp<CompThermalWeapon>();
            Pawn pawn = thermal?.Wielder;
            if (thermal == null || !thermal.IsHeldBy(pawn) || !MuzzlePose.Drawing(pawn.Map)) return;

            int tick = thermal.State.LastEmissionTick;
            int age = GenTicks.TicksGame - tick;
            if (tick < 0 || age <= 0 || age >= 10) return;
            if (sickle)
            {
                if (!(pawn.stances?.curStance is Stance_Busy busy) ||
                    !(busy.verb is Verb_ThermalCE verb) || !verb.Bursting ||
                    verb.EquipmentSource != gun || verb.LastShotTick != tick) return;
            }
            else if (gun.TryGetComp<CompSustainedBeam>()?.ShowingBeam != true) return;

            // Vanilla's ten-tick rise and return. A stable sign per pulse keeps
            // redraws and pauses still without touching either random stream.
            float t = age * .1f;
            float pulse = t * (1f - t);
            int seed = unchecked(tick * 397 ^ gun.thingIDNumber);
            float yaw = (PilotTiming.Noise(seed) < .5f ? -3f : 3f) * pulse;
            float side = PilotTiming.Noise(~seed) < .5f ? -.02f : .02f;
            // The Sickle already retreats a little under native CE recoil.
            Vector3 travel = new Vector3(side, 0, sickle ? -.042f : -.05f).RotatedBy(aimAngle + yaw) * pulse;
            Vector4 center = matrix.GetColumn(3);
            center.x += travel.x;
            center.z += travel.z;
            matrix = Matrix4x4.Rotate(Quaternion.AngleAxis(yaw, Vector3.up)) * matrix;
            matrix.SetColumn(3, center);
        }
    }
}
