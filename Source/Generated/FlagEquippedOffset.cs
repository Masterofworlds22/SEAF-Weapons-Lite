using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace SEAFHD2.CE
{
    // This is the sole vanilla equipment draw adapter. It forwards the native
    // mesh/material/layer exactly once and does not create graphics at startup.
    [HarmonyPatch(typeof(PawnRenderUtility), nameof(PawnRenderUtility.DrawEquipmentAiming))]
    internal static class ThermalPresentationNativeEquipmentDraw
    {
        private static readonly MethodInfo NativeDraw = AccessTools.Method(typeof(Graphics), nameof(Graphics.DrawMesh),
            new[] { typeof(Mesh), typeof(Matrix4x4), typeof(Material), typeof(int) });
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            if (code.Count(instruction => instruction.Calls(NativeDraw)) != 1)
                throw new InvalidOperationException("Vanilla Flag presentation requires one inspected native equipment mesh draw.");
            foreach (CodeInstruction instruction in code)
            {
                if (!instruction.Calls(NativeDraw)) { yield return instruction; continue; }
                var equipment = new CodeInstruction(OpCodes.Ldarg_0);
                equipment.labels.AddRange(instruction.labels); instruction.labels.Clear();
                equipment.blocks.AddRange(instruction.blocks); instruction.blocks.Clear();
                yield return equipment;
                yield return new CodeInstruction(OpCodes.Ldarg_2);
                yield return new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(
                    typeof(ThermalPresentationNativeEquipmentDraw), nameof(DrawEquipment)));
            }
        }
        private static void DrawEquipment(Mesh mesh, Matrix4x4 matrix, Material material, int layer, Thing equipment, float aimAngle)
            => PilotMount.Draw(mesh, matrix, material, layer, equipment);
    }

    /// <summary>Native held-only size and carry grip; the ground graphic is unchanged.</summary>
    [HarmonyPatch]
    public static class OneTrueFlagEquippedOffset
    {
        public const float HeldDrawSize = 2.475f;
        public const float WorldZOffset = -.20f;
        public const float GripPixelX = 40.5f, GripPixelY = 81.5f, TexturePixels = 256f;
        public const float CarryGripOffsetX = .28f, CarryGripOffsetZ = -.20f, CarryTiltDegrees = 25f;
        internal struct CarryState { internal ThingWithComps Equipment; internal Vector3 DrawPosition; }
        private struct CachedFrame
        {
            internal bool Read, Valid;
            internal Vector3 Grip;
            internal Quaternion Rotation;
            internal float Side;
        }
        [ThreadStatic] private static CarryState current;
        private static CachedFrame normal, flipped;
        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        private static bool PrimaryFlag(Thing thing) => thing?.def?.defName == OneTrueFlagAura.FlagName
            && thing.ParentHolder is Pawn_EquipmentTracker equipment && ReferenceEquals(equipment.Primary, thing);
        internal static CarryState PushCarry(ThingWithComps weapon, Vector3 drawPosition)
        {
            CarryState previous = current;
            current = PrimaryFlag(weapon) ? new CarryState { Equipment = weapon, DrawPosition = drawPosition } : default;
            return previous;
        }
        internal static void RestoreCarry(CarryState previous) => current = previous;

        // Infer the affine UV-to-native-plane map from the actual mesh, checking
        // the fourth point. MeshPool is accessed only during a native draw.
        private static bool ReadFrame(Mesh mesh, ref CachedFrame cache)
        {
            if (cache.Read) return cache.Valid;
            cache.Read = true;
            Vector3[] v = mesh.vertices; Vector2[] uv = mesh.uv;
            if (v.Length != 4 || uv.Length != 4) return false;
            for (int i = 0; i < 4; ++i)
                if (!Finite(v[i].x) || !Finite(v[i].z) || !Finite(uv[i].x) || !Finite(uv[i].y) || Math.Abs(v[i].y) > .00001f) return false;
            float du1 = uv[1].x - uv[0].x, dv1 = uv[1].y - uv[0].y;
            float du2 = uv[2].x - uv[0].x, dv2 = uv[2].y - uv[0].y;
            float determinant = du1 * dv2 - du2 * dv1;
            if (Math.Abs(determinant) < .000001f) return false;
            Vector3 along = ((v[1] - v[0]) * dv2 - (v[2] - v[0]) * dv1) / determinant;
            Vector3 across = ((v[2] - v[0]) * du1 - (v[1] - v[0]) * du2) / determinant;
            Vector3 origin = v[0] - along * uv[0].x - across * uv[0].y;
            for (int i = 0; i < 4; ++i)
                if ((origin + along * uv[i].x + across * uv[i].y - v[i]).sqrMagnitude > .0000000001f) return false;
            determinant = along.x * across.z - across.x * along.z;
            if (!Finite(determinant) || Math.Abs(determinant) < .000001f || along.sqrMagnitude < .000001f) return false;
            cache.Side = determinant > 0 ? 1 : -1;
            float tilt = CarryTiltDegrees * Mathf.Deg2Rad;
            cache.Rotation = Quaternion.FromToRotation(along.normalized, new Vector3(cache.Side * Mathf.Sin(tilt), 0, Mathf.Cos(tilt)));
            cache.Grip = origin + along * (GripPixelX / TexturePixels) + across * (1 - GripPixelY / TexturePixels);
            cache.Valid = true; return true;
        }
        private static bool Frame(Mesh mesh, out CachedFrame frame)
        {
            if (ReferenceEquals(mesh, MeshPool.plane10)) { bool valid = ReadFrame(mesh, ref normal); frame = normal; return valid; }
            if (ReferenceEquals(mesh, MeshPool.plane10Flip)) { bool valid = ReadFrame(mesh, ref flipped); frame = flipped; return valid; }
            frame = default; return false;
        }
        private static bool CarryPose(Mesh mesh, ref Matrix4x4 matrix)
        {
            if (!Frame(mesh, out CachedFrame frame)) return false;
            Vector3 across = frame.Rotation * Vector3.right * HeldDrawSize;
            Vector3 upward = frame.Rotation * Vector3.forward * HeldDrawSize;
            Vector3 grip = frame.Rotation * (frame.Grip * HeldDrawSize);
            // drawPosition is native cache-local in RenderCache, world-space in
            // RenderPawnAt. A pawn world position would corrupt the cache route.
            matrix.m03 = current.DrawPosition.x + frame.Side * CarryGripOffsetX - grip.x;
            matrix.m23 = current.DrawPosition.z + CarryGripOffsetZ - grip.z;
            matrix.m00 = across.x; matrix.m20 = across.z;
            matrix.m02 = upward.x; matrix.m22 = upward.z;
            return true;
        }
        private static MethodBase TargetMethod() => AccessTools.DeclaredMethod(typeof(ThermalPresentationNativeEquipmentDraw), "DrawEquipment",
            new[] { typeof(Mesh), typeof(Matrix4x4), typeof(Material), typeof(int), typeof(Thing), typeof(float) });
        [HarmonyPriority(Priority.Normal)]
        private static void Prefix(Mesh __0, ref Matrix4x4 __1, Thing __4)
        {
            if (!PrimaryFlag(__4)) return;
            if (ReferenceEquals(current.Equipment, __4) && CarryPose(__0, ref __1)) return;
            // Active aiming retains the native orientation and recoil. Normalize
            // only the native X/Z plane axes, retaining every native Y field.
            float x = new Vector2(__1.m00, __1.m20).magnitude, z = new Vector2(__1.m02, __1.m22).magnitude;
            if (Finite(x) && Finite(z) && x > .000001f && z > .000001f)
            {
                __1.m00 *= HeldDrawSize / x; __1.m20 *= HeldDrawSize / x;
                __1.m02 *= HeldDrawSize / z; __1.m22 *= HeldDrawSize / z;
            }
            __1.m23 += WorldZOffset;
        }
    }
    [HarmonyPatch(typeof(PawnRenderUtility), nameof(PawnRenderUtility.DrawCarriedWeapon),
        new[] { typeof(ThingWithComps), typeof(Vector3), typeof(Rot4), typeof(float) })]
    internal static class OneTrueFlagCarryScope
    {
        [HarmonyPriority(Priority.First)]
        private static void Prefix(ThingWithComps __0, Vector3 __1, out OneTrueFlagEquippedOffset.CarryState __state)
            => __state = OneTrueFlagEquippedOffset.PushCarry(__0, __1);
        private static Exception Finalizer(Exception __exception, OneTrueFlagEquippedOffset.CarryState __state)
        { OneTrueFlagEquippedOffset.RestoreCarry(__state); return __exception; }
    }
}
