using System;
using UnityEngine;
using Verse;

namespace SEAFHD2.CE
{
    [StaticConstructorOnStartup]
    internal static class QuasarDrawing
    {
        static readonly Material material;
        static readonly MaterialPropertyBlock tint;
        static readonly Mesh shell, ribbon, plate;
        static readonly Color yellow = new Color(1, 239f / 255f, 85f / 255f), pale = new Color(1, .98f, .72f), white = new Color(1, .995f, .94f);
        static QuasarDrawing()
        {
            // StaticConstructorOnStartup is owned by RimWorld's Unity startup
            // thread; draw entry points also reject workers before touching us.
            if (!UnityData.IsInMainThread) throw new InvalidOperationException("Quasar rendering resources require the Unity main thread.");
            material = new Material(ShaderDatabase.TransparentPostLight) { name = "SEAF Quasar finite energy and hardware", mainTexture = BaseContent.WhiteTex, color = Color.white };
            tint = new MaterialPropertyBlock();
            shell = Hull(); ribbon = Ribbon(); plate = Plate();
        }
        static Mesh Strip(string name, float[] z, float[] left, float[] right)
        {
            var vertices = new Vector3[z.Length * 2]; var triangles = new int[(z.Length - 1) * 6];
            for (int i = 0; i < z.Length; ++i)
            {
                vertices[2 * i] = new Vector3(left[i], 0, z[i]); vertices[2 * i + 1] = new Vector3(right[i], 0, z[i]);
                if (i == 0) continue; int a = (i - 1) * 6, n = i * 2;
                triangles[a] = n - 2; triangles[a + 1] = n; triangles[a + 2] = n - 1;
                triangles[a + 3] = n - 1; triangles[a + 4] = n; triangles[a + 5] = n + 1;
            }
            var mesh = new Mesh { name = name, vertices = vertices, triangles = triangles }; mesh.RecalculateNormals(); mesh.RecalculateBounds(); return mesh;
        }
        static Mesh Hull() => Strip("Quasar asymmetrical compressed orb lobes",
            new[] { -.53f, -.39f, -.20f, .04f, .25f, .43f, .51f },
            new[] { -.01f, -.24f, -.44f, -.48f, -.37f, -.19f, -.01f },
            new[] { .015f, .30f, .47f, .43f, .40f, .17f, .01f });
        static Mesh Ribbon() => Strip("Quasar finite tapering filament",
            new[] { -.5f, -.28f, .04f, .34f, .5f }, new[] { 0f, -.48f, -.45f, -.17f, 0f }, new[] { 0f, .42f, .50f, .12f, 0f });
        static Mesh Plate() => Strip("Quasar fitted hardware strip", new[] { -.5f, .5f }, new[] { -.5f, -.5f }, new[] { .5f, .5f });
        static Color Alpha(Color color, float alpha) { color.a = Mathf.Clamp01(alpha); return color; }
        static void Draw(Mesh mesh, Vector3 center, Vector3 forward, float width, float length, Color color)
        {
            if (width <= .00001f || length <= .00001f || color.a <= .001f || !QuasarPresentation.Finite(center)) return;
            tint.SetColor(ShaderPropertyIDs.Color, color);
            Graphics.DrawMesh(mesh, Matrix4x4.TRS(center, Quaternion.AngleAxis(forward.AngleFlat(), Vector3.up), new Vector3(width, 1, length)), material, 0, null, 0, tint);
        }
        static void Curve(Vector3 start, Vector3 control, Vector3 end, float width, Color color)
        {
            Vector3 previous = start;
            for (int i = 1; i <= 5; ++i)
            {
                float t = i / 5f, one = 1 - t;
                Vector3 next = one * one * start + 2 * one * t * control + t * t * end;
                Vector3 delta = (next - previous).Yto0(); float length = delta.magnitude;
                Draw(ribbon, (previous + next) * .5f, delta, width * Mathf.Sin((t - .08f) * Mathf.PI), length * 1.18f, Alpha(color, color.a * (1 - t * .35f)));
                previous = next;
            }
        }
        internal static void Hardware(Vector3 muzzle, Vector3 collar, Vector3 rear, Vector3 rearTwo, Vector3 indicator,
            Vector3 forward, Vector3 outward, float scale, float progress, float hot, int shotAge, int cancelAge, float cancelProgress, int readyAge, int tick, int seed)
        {
            Vector3 side = Vector3.Cross(forward, Vector3.up);
            if (progress >= 0)
            {
                float p = Mathf.Clamp01(progress), intensity = .18f + p * .70f, size = scale * (.025f + p * p * .060f);
                Draw(shell, collar, forward, scale * .055f, scale * .11f, Alpha(yellow, .08f + .18f * p));
                Draw(shell, muzzle, forward, size * 1.45f, size * 1.60f, Alpha(yellow, .14f + .12f * p));
                Draw(shell, muzzle + forward * size * .1f + Vector3.up * .002f, forward, size * .72f, size * .95f, Alpha(pale, intensity));
                Draw(shell, muzzle + Vector3.up * .004f, forward, size * .28f, size * .53f, Alpha(white, intensity));
                int count = 2 + Mathf.FloorToInt(p * 4);
                for (int i = 0; i < count; ++i)
                {
                    float cycle = ((tick + i * 7 + seed % 17) % 31) / 31f, sign = i % 2 == 0 ? 1 : -1;
                    float range = scale * (.08f + .12f * (1 - cycle));
                    Vector3 start = muzzle + forward * range + side * sign * scale * (.025f + .045f * (1 - cycle));
                    Vector3 control = muzzle + forward * range * .40f + side * sign * scale * (.028f + .01f * Mathf.Sin(tick * .2f + i));
                    Curve(start, control, muzzle, scale * (.004f + .007f * p), Alpha(pale, intensity * .55f * (1 - cycle)));
                }
            }
            if (shotAge >= 0 && shotAge < 5)
            {
                float f = shotAge / 5f, strength = (1 - f) * (1 - f);
                Draw(shell, muzzle + forward * scale * (.045f + f * .07f), forward, scale * (.11f + f * .07f), scale * (.19f + f * .12f), Alpha(yellow, strength * .45f));
                Draw(shell, muzzle + forward * scale * .055f + Vector3.up * .003f, forward, scale * .055f, scale * .16f, Alpha(white, strength * .95f));
                for (int sideIndex = -1; sideIndex <= 1; sideIndex += 2)
                    Curve(muzzle, muzzle + forward * scale * .18f + side * sideIndex * scale * .07f,
                        muzzle + forward * scale * .30f + side * sideIndex * scale * .045f, scale * .014f, Alpha(pale, strength * .50f));
            }
            if (cancelAge >= 0 && cancelAge < 12)
            {
                float f = cancelAge / 12f, size = scale * (.028f + .055f * cancelProgress) * (1 - f);
                Draw(shell, muzzle - forward * scale * .04f * f, forward, size, size * (1.2f - f * .4f), Alpha(pale, .60f * (1 - f)));
                for (int sign = -1; sign <= 1; sign += 2)
                    Curve(muzzle + side * sign * scale * .07f * (1 - f), muzzle - forward * scale * .045f,
                        collar, scale * .007f * (1 - f), Alpha(yellow, .25f * (1 - f)));
            }
            // Rear housing heat derives only from the existing saved absolute cooldown.
            float warm = Mathf.Sqrt(hot);
            if (hot > 0)
            {
                Color metal = Color.Lerp(new Color(.72f, .40f, .10f), new Color(1, .30f, .07f), hot);
                Draw(plate, rear, forward, scale * .032f, scale * .08f, Alpha(metal, warm * .45f));
                Draw(plate, rearTwo, forward, scale * .032f, scale * .08f, Alpha(metal, warm * .36f));
                for (int i = 0; i < 2; ++i)
                {
                    float f = ((tick + i * 13 + seed % 11) % 43) / 43f;
                    Vector3 source = i == 0 ? rear : rearTwo;
                    Curve(source, source + outward * scale * (.07f + f * .09f) - forward * scale * .035f,
                        source + outward * scale * (.09f + f * .14f) - forward * scale * .07f,
                        scale * (.010f + f * .011f), Alpha(new Color(.75f, .73f, .66f), warm * .14f * (1 - f)));
                }
            }
            float ready = readyAge >= 0 && readyAge < 12 ? (1 - readyAge / 12f) * .28f : 0;
            Color status = hot > 0 ? Color.Lerp(new Color(.69f, .55f, .16f), new Color(1, .27f, .08f), hot) : yellow;
            Draw(plate, indicator, forward, scale * .018f, scale * .16f, Alpha(status, hot > 0 ? .28f + .35f * hot : ready));
        }
        internal static void Orb(Vector3 center, Vector3 forward, float diameter, int seed, int tick)
        {
            center.y = AltitudeLayer.MoteOverhead.AltitudeFor(); Vector3 side = Vector3.Cross(forward, Vector3.up);
            float flutter = Mathf.Sin(tick * .71f + seed % 23) * .025f;
            Draw(shell, center, forward, diameter * 1.18f, diameter * 1.26f, Alpha(yellow, .12f));
            Draw(shell, center + Vector3.up * .002f, forward, diameter, diameter * 1.05f, Alpha(yellow, .86f));
            Draw(shell, center + forward * diameter * .065f + side * diameter * flutter + Vector3.up * .004f,
                forward, diameter * .64f, diameter * .80f, Alpha(pale, .90f));
            Draw(shell, center + forward * diameter * .10f + Vector3.up * .006f, forward, diameter * .27f, diameter * .48f, Alpha(white, .97f));
            Curve(center - forward * diameter * .28f + side * diameter * .35f,
                center + side * diameter * .48f + forward * diameter * .12f,
                center + forward * diameter * .39f + side * diameter * .10f, diameter * .026f, Alpha(white, .62f));
        }
        internal static void Wake(Vector3 start, Vector3 end, float diameter, float startFraction, float endFraction, int seed)
        {
            start.y = end.y = AltitudeLayer.MoteOverhead.AltitudeFor() - .002f;
            Vector3 delta = (start - end).Yto0(), side = Vector3.Cross(delta.normalized, Vector3.up);
            float middle = (startFraction + endFraction) * .5f, fade = (1 - middle) * (1 - middle);
            Vector3 bend = (start + end) * .5f + side * diameter * .10f * Mathf.Sin(seed * .37f + middle * 4);
            Curve(start, bend, end, diameter * .20f * (1 - middle), Alpha(yellow, .22f * fade));
            Curve(start + side * diameter * .10f, bend - side * diameter * .06f, end,
                diameter * .045f * (1 - middle), Alpha(pale, .29f * fade));
        }
        internal static void Contact(Vector3 center, Vector3 incoming, float radius, bool absorbed, int age, int lifetime, int seed)
        {
            if (age < 0 || age >= lifetime) return;
            center.y = AltitudeLayer.MoteOverhead.AltitudeFor();
            float f = age / (float)lifetime, fade = (1 - f) * (1 - f), growth = Mathf.Clamp01(age / 5f);
            Vector3 side = Vector3.Cross(incoming, Vector3.up);
            if (absorbed)
            {
                Draw(shell, center, side, radius * (1.2f + growth * .4f), radius * .55f, Alpha(pale, .65f * fade));
                Draw(shell, center + Vector3.up * .003f, side, radius * .55f, radius * .24f, Alpha(white, .85f * fade));
                for (int sign = -1; sign <= 1; sign += 2)
                    Curve(center, center + side * sign * radius * .72f - incoming * radius * .32f,
                        center + side * sign * radius * growth - incoming * radius * .45f, radius * .055f, Alpha(yellow, .42f * fade));
                return;
            }
            // The real contact owner/lifetime stay here. Material contact uses
            // its own soft, internally shaded pressure field; hardware, flight
            // and the unchanged native absorption branch keep their renderer.
            if (UnityData.IsInMainThread) QuasarContactDrawing.Draw(center, incoming, radius, age, lifetime, seed);
        }
    }
}
