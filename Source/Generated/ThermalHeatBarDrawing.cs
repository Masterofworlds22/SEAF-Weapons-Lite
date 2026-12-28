using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using SEAFHD2.Core;
using UnityEngine;
using Verse;

namespace SEAFHD2.CE
{
    // CPU_THERMAL_BAR_GEOMETRY_BEGIN
    internal struct ThermalBarBox
    {
        internal float Left, Top, Right, Bottom;
        internal ThermalBarBox(float left, float top, float right, float bottom)
        { Left = left; Top = top; Right = right; Bottom = bottom; }
        internal float Width => Right - Left;
        internal float Height => Bottom - Top;
        internal bool Valid => ThermalBarUv.Finite(Left) && ThermalBarUv.Finite(Top)
            && ThermalBarUv.Finite(Right) && ThermalBarUv.Finite(Bottom)
            && Left >= 0 && Top >= 0 && Right <= 1 && Bottom <= 1 && Width > 0 && Height > 0;
        internal ThermalBarBox Inset(float amount)
            => new ThermalBarBox(Left + amount, Top + amount, Right - amount, Bottom - amount);
        internal ThermalBarBox Fill(float fraction)
            => new ThermalBarBox(Left, Top, Left + Width * ThermalHeatBarMath.Clamp(fraction), Bottom);
    }
    internal struct ThermalBarUv
    {
        internal float X0, Z0, Xu, Zu, Xv, Zv;
        internal static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        internal void Point(float u, float v, out float x, out float z)
        { x = X0 + Xu * u + Xv * v; z = Z0 + Zu * u + Zv * v; }
        // Four actual native vertices, packed u,v,x,z. Cache creation only, never per draw.
        internal static bool TryCreate(float[] points, out ThermalBarUv frame)
        {
            frame = default;
            if (points == null || points.Length != 16) return false;
            for (int i = 0; i < points.Length; ++i) if (!Finite(points[i])) return false;
            float du1 = points[4] - points[0], dv1 = points[5] - points[1];
            float du2 = points[8] - points[0], dv2 = points[9] - points[1];
            float determinant = du1 * dv2 - du2 * dv1;
            if (Math.Abs(determinant) < .000001f) return false;
            float dx1 = points[6] - points[2], dz1 = points[7] - points[3];
            float dx2 = points[10] - points[2], dz2 = points[11] - points[3];
            frame.Xu = (dx1 * dv2 - dx2 * dv1) / determinant;
            frame.Zu = (dz1 * dv2 - dz2 * dv1) / determinant;
            frame.Xv = (du1 * dx2 - du2 * dx1) / determinant;
            frame.Zv = (du1 * dz2 - du2 * dz1) / determinant;
            frame.X0 = points[2] - frame.Xu * points[0] - frame.Xv * points[1];
            frame.Z0 = points[3] - frame.Zu * points[0] - frame.Zv * points[1];
            for (int i = 0; i < 16; i += 4)
            {
                frame.Point(points[i], points[i + 1], out float x, out float z);
                if (!Finite(x) || !Finite(z) || Math.Abs(x - points[i + 2]) > .00001f
                    || Math.Abs(z - points[i + 3]) > .00001f) return false;
            }
            return true;
        }
    }
    // CPU_THERMAL_BAR_GEOMETRY_END

    public sealed class ThermalBarPlacement : DefModExtension
    {
        // Full square sprite, top-left origin; follows the actual native mesh UVs.
        public Vector2 center, size;
        internal ThermalBarBox Box => new ThermalBarBox(center.x - size.x / 2, center.y - size.y / 2,
            center.x + size.x / 2, center.y + size.y / 2);
        internal bool Valid => Box.Valid && size.x <= .4f && size.y <= .04f;
    }

    [StaticConstructorOnStartup]
    internal static class ThermalHeatBarDrawing
    {
        private struct CachedFrame { internal bool Read, Valid; internal ThermalBarUv Uv; }
        private static CachedFrame normal, flipped;
        private static readonly Material material = new Material(ShaderDatabase.TransparentPostLight)
            { name = "SEAF single horizontal heat bar", mainTexture = BaseContent.WhiteTex, color = Color.white };
        private static readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        private static readonly Mesh quad = MakeQuad();
        private static Mesh MakeQuad()
        {
            var mesh = new Mesh { name = "SEAF thermal bar quad", vertices = new[] {
                new Vector3(-.5f, 0, -.5f), new Vector3(-.5f, 0, .5f),
                new Vector3(.5f, 0, .5f), new Vector3(.5f, 0, -.5f) },
                triangles = new[] { 0, 1, 2, 0, 2, 3 } };
            mesh.RecalculateNormals(); mesh.RecalculateBounds(); return mesh;
        }
        private static bool Read(Mesh mesh, ref CachedFrame cache, out ThermalBarUv uv)
        {
            if (!cache.Read)
            {
                cache.Read = true;
                Vector3[] vertices = mesh.vertices; Vector2[] coordinates = mesh.uv;
                if (vertices.Length == 4 && coordinates.Length == 4 && vertices.All(p => Math.Abs(p.y) < .00001f))
                {
                    var values = new float[16];
                    for (int i = 0; i < 4; ++i)
                    { values[4 * i] = coordinates[i].x; values[4 * i + 1] = coordinates[i].y;
                      values[4 * i + 2] = vertices[i].x; values[4 * i + 3] = vertices[i].z; }
                    cache.Valid = ThermalBarUv.TryCreate(values, out cache.Uv);
                }
            }
            uv = cache.Uv; return cache.Valid;
        }
        private static bool Frame(Mesh mesh, out ThermalBarUv uv)
        {
            if (ReferenceEquals(mesh, MeshPool.plane10)) return Read(mesh, ref normal, out uv);
            if (ReferenceEquals(mesh, MeshPool.plane10Flip)) return Read(mesh, ref flipped, out uv);
            uv = default; return false;
        }
        private static Vector3 Position(ThermalBarUv uv, Matrix4x4 matrix, float u, float topV)
        {
            uv.Point(u, 1 - topV, out float x, out float z);
            return matrix.MultiplyPoint3x4(new Vector3(x, 0, z));
        }
        private static bool Rectangle(ThermalBarBox box, ThermalBarUv uv, Matrix4x4 native, Color color, float elevation)
        {
            if (!box.Valid) return false;
            float u = (box.Left + box.Right) / 2, v = (box.Top + box.Bottom) / 2;
            Vector3 center = Position(uv, native, u, v);
            Vector3 along = Position(uv, native, box.Right, v) - Position(uv, native, box.Left, v);
            Vector3 across = Position(uv, native, u, box.Top) - Position(uv, native, u, box.Bottom);
            if (!ThermalBarUv.Finite(center.x) || !ThermalBarUv.Finite(center.y) || !ThermalBarUv.Finite(center.z)
                || !ThermalBarUv.Finite(along.sqrMagnitude) || !ThermalBarUv.Finite(across.sqrMagnitude)
                || along.sqrMagnitude < .0000000001f || across.sqrMagnitude < .000000000001f
                || along.sqrMagnitude > 1 || across.sqrMagnitude > .01f) return false;
            // Symmetric solid rectangle: reverse the transverse basis when UV mirroring
            // reverses winding, retaining an upward face in both native weapon meshes.
            if (Vector3.Cross(across, along).y < 0) across = -across;
            center.y += elevation;
            var pose = Matrix4x4.identity;
            pose.SetColumn(0, new Vector4(along.x, along.y, along.z, 0));
            pose.SetColumn(1, new Vector4(0, 1, 0, 0));
            pose.SetColumn(2, new Vector4(across.x, across.y, across.z, 0));
            pose.SetColumn(3, new Vector4(center.x, center.y, center.z, 1));
            block.SetColor(ShaderPropertyIDs.Color, color);
            Graphics.DrawMesh(quad, pose, material, 0, null, 0, block);
            return true;
        }
        internal static int Draw(Thing weapon, Mesh mesh, Matrix4x4 matrix, float fraction,
            out Vector3 center, out Vector3 heading)
        {
            center = heading = default;
            ThermalBarPlacement profile = weapon.def.GetModExtension<ThermalBarPlacement>();
            if (profile?.Valid != true || !Frame(mesh, out ThermalBarUv uv)) return 0;
            ThermalBarBox track = profile.Box, inner = track.Inset(track.Height * .22f);
            center = Position(uv, matrix, profile.center.x, profile.center.y);
            heading = (Position(uv, matrix, track.Right, profile.center.y)
                - Position(uv, matrix, track.Left, profile.center.y)).normalized;
            int count = 0;
            if (Rectangle(track, uv, matrix, new Color(.025f, .025f, .025f, 1), .003f)) ++count;
            if (Rectangle(inner, uv, matrix, new Color(.11f, .105f, .085f, 1), .004f)) ++count;
            if (Rectangle(inner.Fill(fraction), uv, matrix, ThermalHeatBarPalette.At(fraction), .005f)) ++count;
            return count;
        }
    }

    [HarmonyPatch]
    internal static class ThermalPresentationNativeEquipmentDraw
    {
        // CE replaces the vanilla call and then applies its own size, offset and recoil.
        // Hook the final draw inside that helper, after its matrix has been updated.
        private static MethodBase TargetMethod()
            => AccessTools.Method(AccessTools.TypeByName("CombatExtended.HarmonyCE.Harmony_PawnRenderer_DrawEquipmentAiming"), "DrawMesh",
                new[] { typeof(Mesh), typeof(Matrix4x4), typeof(Material), typeof(int), typeof(Thing), typeof(Vector3), typeof(float), typeof(CompEquippable) })
                ?? throw new MissingMethodException("SEAF heat bar requires the inspected CE equipment DrawMesh helper.");
        private static readonly MethodInfo nativeDraw = AccessTools.Method(typeof(Graphics), nameof(Graphics.DrawMesh),
            new[] { typeof(Mesh), typeof(Matrix4x4), typeof(Material), typeof(int) });
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            if (code.Count(i => i.Calls(nativeDraw)) != 1)
                throw new InvalidOperationException("SEAF heat bar requires one exact native equipment mesh draw.");
            foreach (CodeInstruction instruction in code)
            {
                if (!instruction.Calls(nativeDraw)) { yield return instruction; continue; }
                // The original four arguments stay on the stack. Preserve branch labels
                // on the first added argument, then forward the original draw exactly once.
                var equipment = new CodeInstruction(OpCodes.Ldarg_S, (byte)4);
                equipment.labels.AddRange(instruction.labels); instruction.labels.Clear();
                equipment.blocks.AddRange(instruction.blocks); instruction.blocks.Clear();
                yield return equipment;
                yield return new CodeInstruction(OpCodes.Ldarg_S, (byte)6);
                yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(ThermalPresentationNativeEquipmentDraw), nameof(DrawEquipment)));
            }
        }
        private static void DrawEquipment(Mesh mesh, Matrix4x4 matrix, Material material, int layer, Thing equipment, float aimAngle)
        {
            LaserRecoil.Apply(equipment, aimAngle, ref matrix);
            PilotMount.Draw(mesh, matrix, material, layer, equipment);
            ThermalStatePresentation.Render(equipment, matrix.MultiplyPoint3x4(Vector3.zero), aimAngle, mesh, matrix);
        }
    }
}
