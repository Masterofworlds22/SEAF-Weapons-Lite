using System;
using UnityEngine;

namespace SEAFHD2.Core
{
    // CPU_THERMAL_BAR_COLOR_BEGIN
    public static class ThermalHeatBarMath
    {
        public const float WarningStart = .75f;
        public static float Clamp(float value)
            => float.IsNaN(value) ? 0 : Math.Max(0, Math.Min(1, value));
        public static float WarningBlend(float fraction)
            => Clamp((Clamp(fraction) - WarningStart) / (1 - WarningStart));
        public static void Rgb(float fraction, out float r, out float g, out float b)
        {
            float warning = WarningBlend(fraction);
            r = 1; g = .80f + (.12f - .80f) * warning; b = .08f + (.04f - .08f) * warning;
        }
    }
    // CPU_THERMAL_BAR_COLOR_END

    public static class ThermalHeatBarPalette
    {
        public static Color At(float fraction)
        {
            ThermalHeatBarMath.Rgb(fraction, out float r, out float g, out float b);
            return new Color(r, g, b, 1);
        }
    }
}
