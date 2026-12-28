using System;
using System.Collections.Generic;
using System.Linq;
using CombatExtended;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace SEAFHD2.CE
{

    [StaticConstructorOnStartup]
    internal static class FlightPreviewDrawing
    {
        private static readonly Material material = new Material(ShaderDatabase.TransparentPostLight)
            { name = "SEAF HD2 preview flat flight effects", mainTexture = BaseContent.WhiteTex, color = Color.white };
        private static readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        public static readonly Mesh Quad = Polygon(new[] { new Vector3(-.5f, 0, -.5f), new Vector3(-.5f, 0, .5f), new Vector3(.5f, 0, .5f), new Vector3(.5f, 0, -.5f) });
        public static readonly Mesh Ring = MakeRing();
        public static readonly Mesh Body = Polygon(new[] { new Vector3(-.5f, 0, -.5f), new Vector3(-.5f, 0, .15f), new Vector3(0, 0, .5f), new Vector3(.5f, 0, .15f), new Vector3(.5f, 0, -.5f) });
        public static readonly Mesh Bolt = Polygon(new[] { new Vector3(0, 0, -.5f), new Vector3(-.5f, 0, -.32f), new Vector3(-.5f, 0, .32f), new Vector3(0, 0, .5f), new Vector3(.5f, 0, .32f), new Vector3(.5f, 0, -.32f) });
        public static readonly Mesh Exhaust = Polygon(new[] { new Vector3(0, 0, -1), new Vector3(-.5f, 0, 0), new Vector3(.5f, 0, 0) });
        public static readonly Mesh Disc = Polygon(Enumerable.Range(0, 12).Select(i => new Vector3(Mathf.Sin(i * Mathf.PI / 6) * .5f, 0, Mathf.Cos(i * Mathf.PI / 6) * .5f)).ToArray());
        public static bool Finite(Vector3 p) => !float.IsNaN(p.x) && !float.IsNaN(p.y) && !float.IsNaN(p.z)
            && !float.IsInfinity(p.x) && !float.IsInfinity(p.y) && !float.IsInfinity(p.z);
        private static Mesh MakeRing()
        {
            const int sides = 24;
            var vertices = new Vector3[sides * 2];
            var triangles = new int[sides * 6];
            for (int i = 0; i < sides; ++i)
            {
                float angle = i * Mathf.PI * 2 / sides;
                Vector3 direction = new Vector3(Mathf.Sin(angle), 0, Mathf.Cos(angle));
                vertices[i * 2] = direction * .5f;
                vertices[i * 2 + 1] = direction * .43f;
                int next = ((i + 1) % sides) * 2;
                int at = i * 6;
                triangles[at] = i * 2; triangles[at + 1] = next; triangles[at + 2] = i * 2 + 1;
                triangles[at + 3] = next; triangles[at + 4] = next + 1; triangles[at + 5] = i * 2 + 1;
            }
            var mesh = new Mesh { name = "SEAF HD2 preview plasma expansion ring", vertices = vertices, triangles = triangles };
            mesh.uv = vertices.Select(v => new Vector2(v.x + .5f, v.z + .5f)).ToArray();
            mesh.RecalculateNormals(); mesh.RecalculateBounds(); return mesh;
        }
        private static Mesh Polygon(Vector3[] vertices)
        {
            var mesh = new Mesh { name = "SEAF HD2 preview effect polygon" };
            mesh.vertices = vertices;
            mesh.uv = vertices.Select(v => new Vector2(v.x + .5f, v.z + .5f)).ToArray();
            var triangles = new List<int>();
            for (int i = 1; i < vertices.Length - 1; ++i) { triangles.Add(0); triangles.Add(i); triangles.Add(i + 1); }
            mesh.triangles = triangles.ToArray(); mesh.RecalculateNormals(); mesh.RecalculateBounds(); return mesh;
        }
        public static void Draw(Mesh mesh, Vector3 position, Quaternion rotation, Vector3 size, Color color)
        {
            if (!Finite(position) || !Finite(size)) return;
            block.SetColor(ShaderPropertyIDs.Color, color);
            Graphics.DrawMesh(mesh, Matrix4x4.TRS(position, rotation, size), material, 0, null, 0, block);
        }
    }
}
