using System;
using UnityEngine;
using Verse;

namespace SEAFHD2.CE
{
    /// <summary>Contact-only authored pressure fields. These small RGBA masks
    /// carry connected density, warped internal folds and a feathered irregular
    /// edge; they are not a shared glow disc or untextured polygon silhouette.
    /// No gameplay state, random generator or native contact owner lives here.</summary>
    [StaticConstructorOnStartup]
    internal static class QuasarContactDrawing
    {
        const int Size = 128, Variants = 4;
        static readonly Mesh quad;
        static readonly Material[] pressure, flash;
        static readonly MaterialPropertyBlock tint;

        static QuasarContactDrawing()
        {
            if (!UnityData.IsInMainThread) throw new InvalidOperationException("Quasar contact resources require the Unity main thread.");
            quad = new Mesh
            {
                name = "SEAF Quasar UV pressure field",
                vertices = new[] { new Vector3(-.5f, 0, -.5f), new Vector3(-.5f, 0, .5f), new Vector3(.5f, 0, .5f), new Vector3(.5f, 0, -.5f) },
                uv = new[] { new Vector2(0, 0), new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0) },
                triangles = new[] { 0, 1, 2, 0, 2, 3 }
            };
            quad.RecalculateNormals(); quad.RecalculateBounds();
            pressure = new Material[Variants]; flash = new Material[Variants]; tint = new MaterialPropertyBlock();
            for (int variant = 0; variant < Variants; ++variant)
            {
                pressure[variant] = MakeField(variant, false);
                flash[variant] = MakeField(variant, true);
            }
        }

        static float Smooth(float value)
        { float t = Mathf.Clamp01(value); return t * t * (3 - 2 * t); }
        static float Gaussian(float x, float z, float width, float length)
        { float a = x / width, b = z / length; return Mathf.Exp(-(a * a + b * b)); }
        static Material MakeField(int variant, bool isFlash)
        {
            var pixels = new Color32[Size * Size];
            float phase = .73f + variant * 1.37f;
            for (int y = 0; y < Size; ++y)
                for (int x = 0; x < Size; ++x)
                {
                    float px = 2f * x / (Size - 1) - 1, pz = 2f * y / (Size - 1) - 1;
                    float r = Mathf.Sqrt(px * px + pz * pz), angle = Mathf.Atan2(pz, px);
                    // Two nonconcentric density shoulders and a shear field keep
                    // the burst connected while breaking radial symmetry.
                    float sx = px + .075f * Mathf.Sin(pz * 5.1f + phase) + .025f * Mathf.Sin(pz * 10.7f - phase);
                    float sz = pz + .050f * Mathf.Sin(px * 6.3f - phase);
                    float body = .80f * Gaussian(sx + .035f, sz - .015f, .43f, .48f)
                        + .36f * Gaussian(sx - .24f, sz + .11f, .29f, .32f)
                        + .31f * Gaussian(sx + .19f, sz + .27f, .28f, .25f);
                    float rim = .80f + .065f * Mathf.Sin(angle * 3 + phase) + .040f * Mathf.Sin(angle * 5 - phase * 1.7f)
                        + .023f * Mathf.Cos(angle * 8 + phase * .7f);
                    float edge = Smooth((rim - r) / .22f) * Smooth((.94f - r) / .09f);
                    // Smooth density variation and two internal, unequal folds
                    // replace the old uniformly tinted polygon intersections.
                    float turbulence = .87f + .080f * Mathf.Sin(sx * 9 + Mathf.Sin(sz * 6) + phase) * Mathf.Cos(sz * 8 - sx * 2 + phase)
                        + .035f * Mathf.Sin(sz * 13 + sx * 4 + phase * .3f);
                    float foldA = Gaussian(sx - .14f * Mathf.Sin(sz * 4 + phase), 0, .050f, 1) * Smooth((.63f - Mathf.Abs(sz)) / .26f);
                    float foldB = Gaussian(sz + .16f * Mathf.Sin(sx * 5 - phase) + .10f, 0, .065f, 1) * Smooth((.61f - Mathf.Abs(sx)) / .24f);
                    float density = Mathf.Clamp01(body * turbulence);
                    float energy = Mathf.Clamp01(density + .14f * foldA + .085f * foldB);
                    Color color; float alpha;
                    if (isFlash)
                    {
                        float core = Gaussian(sx + .015f, sz - .045f, .31f, .40f);
                        color = Color.Lerp(new Color(1, .98f, .72f), new Color(1, .995f, .94f), Smooth(core * 2.1f));
                        alpha = edge * Smooth(core * 1.85f) * (.88f + .10f * foldA);
                    }
                    else
                    {
                        Color yellow = new Color(1, 239f / 255f, 85f / 255f), pale = new Color(1, .98f, .72f);
                        color = Color.Lerp(yellow, pale, Smooth((energy - .12f) / .66f));
                        color = Color.Lerp(color, new Color(1, .995f, .94f), Smooth((energy - .71f) / .30f));
                        alpha = edge * Smooth(density * 1.60f) * (.83f + .10f * foldA + .055f * foldB);
                    }
                    color.a = Mathf.Clamp01(alpha); pixels[y * Size + x] = color;
                }
            var texture = new Texture2D(Size, Size, TextureFormat.RGBA32, false)
            {
                name = "SEAF Quasar " + (isFlash ? "white pressure core " : "connected pressure density ") + variant,
                wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear
            };
            texture.SetPixels32(pixels); texture.Apply(false, true);
            return new Material(ShaderDatabase.TransparentPostLight)
            { name = texture.name, mainTexture = texture, color = Color.white };
        }

        static void Submit(Material material, Vector3 center, Quaternion rotation, float diameter, float alpha)
        {
            if (alpha <= .001f || diameter <= .001f) return;
            tint.SetColor(ShaderPropertyIDs.Color, new Color(1, 1, 1, Mathf.Clamp01(alpha)));
            Graphics.DrawMesh(quad, Matrix4x4.TRS(center, rotation, new Vector3(diameter, 1, diameter)), material, 0, null, 0, tint);
        }
        internal static void Draw(Vector3 center, Vector3 incoming, float radius, int age, int lifetime, int seed)
        {
            if (!UnityData.IsInMainThread || age < 0 || age >= lifetime || radius <= 0
                || !QuasarPresentation.Finite(center) || !QuasarPresentation.Finite(incoming)) return;
            float f = age / (float)lifetime, fade = (1 - f) * (1 - f);
            float growth = Smooth(age / 6f), change = Smooth(f);
            int variant = seed & (Variants - 1);
            center.y = AltitudeLayer.MoteOverhead.AltitudeFor();
            Vector3 mass = center + incoming * radius * .025f * growth;
            Quaternion rotation = Quaternion.AngleAxis(incoming.AngleFlat(), Vector3.up);
            // Faint textured spill, dense pressure and a short white core share
            // one center. Crossfade changes internal folds during the fade,
            // instead of moving detached pieces away from the contact.
            Submit(pressure[variant], mass, rotation, radius * 2 * (.48f + .50f * growth), .10f * fade);
            Submit(pressure[variant], mass + Vector3.up * .002f, rotation, radius * 2 * (.24f + .68f * growth), .84f * fade * (1 - .32f * change));
            Submit(pressure[(variant + 1) & (Variants - 1)], mass + Vector3.up * .003f, rotation,
                radius * 2 * (.24f + .68f * growth), .29f * fade * change);
            float initial = Mathf.Clamp01(1 - age / 6f);
            Submit(flash[variant], center + incoming * radius * .02f * growth + Vector3.up * .006f, rotation,
                radius * 2 * (.38f + .10f * growth), initial * initial);
        }
    }
}
