using System;
using System.Collections.Generic;
using CombatExtended.Lasers;
using SEAFHD2.Core;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.Sound;

namespace SEAFHD2.CE
{

    [StaticConstructorOnStartup]
    internal static class EffectPreviewBeamGeometry
    {
        internal static readonly Material[] Core = Materials(new Color(1f, .99f, .80f, .98f), "core");
        internal static readonly Material[] Inner = Materials(new Color(1f, .88f, .20f, .55f), "inner");
        internal static readonly Material[] Halo = Materials(new Color(1f, .77f, .10f, .15f), "halo");
        private static readonly Mesh circle = MakeCircle();
        private static Material[] Materials(Color color, string name)
        {
            var output = new Material[8];
            for (int i = 0; i != output.Length; ++i)
            {
                Color tint = color; tint.a *= i / 7f;
                output[i] = new Material(ShaderDatabase.TransparentPostLight)
                { name = "SEAF HD2 preview beam " + name + " " + i, mainTexture = BaseContent.WhiteTex, color = tint };
            }
            return output;
        }
        private static Mesh MakeCircle()
        {
            const int sides = 12;
            var vertices = new Vector3[sides + 1];
            var uv = new Vector2[sides + 1];
            var triangles = new int[sides * 3];
            uv[0] = new Vector2(.5f, .5f);
            for (int i = 0; i != sides; ++i)
            {
                float theta = i * Mathf.PI * 2 / sides;
                vertices[i + 1] = new Vector3(Mathf.Cos(theta) * .5f, 0, Mathf.Sin(theta) * .5f);
                uv[i + 1] = new Vector2(vertices[i + 1].x + .5f, vertices[i + 1].z + .5f);
                triangles[i * 3] = 0;
                triangles[i * 3 + 1] = (i + 1) % sides + 1;
                triangles[i * 3 + 2] = i + 1;
            }
            var mesh = new Mesh { name = "SEAF HD2 preview beam contact disk", vertices = vertices, uv = uv, triangles = triangles };
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            return mesh;
        }
        internal static void Ribbon(Vector3 a, Vector3 b, float width, Material material, float altitude)
        {
            Vector3 delta = (b - a).Yto0();
            Vector3 center = (a + b) * .5f;
            center.y = AltitudeLayer.MetaOverlays.AltitudeFor() + altitude;
            Quaternion rotation = Quaternion.Euler(0, -Mathf.Atan2(delta.z, delta.x) * Mathf.Rad2Deg, 0);
            Graphics.DrawMesh(SustainedBeamMesh.Value, Matrix4x4.TRS(center, rotation, new Vector3(delta.magnitude, 1, Math.Max(.001f, width))), material, 0);
        }
        internal static void Disk(Vector3 position, float diameter, Material material, float altitude)
        {
            position.y = AltitudeLayer.MetaOverlays.AltitudeFor() + altitude;
            Graphics.DrawMesh(circle, Matrix4x4.TRS(position, Quaternion.identity, new Vector3(diameter, 1, diameter)), material, 0);
        }
    }
}
