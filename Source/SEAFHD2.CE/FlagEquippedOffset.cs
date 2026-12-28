using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace SEAFHD2.CE
{
    /// <summary>Anchor the carried Flag by its shaft while retaining native active aiming.</summary>
    [HarmonyPatch]
    public static class OneTrueFlagEquippedOffset
    {
        public const float WorldZOffset = -.20f;
        public const float GripPixelX = 40.5f;
        public const float GripPixelY = 81.5f;
        public const float TexturePixels = 256f;
        public const float CarryGripOffsetX = .28f;
        public const float CarryGripOffsetZ = -.20f;
        public const float CarryTiltDegrees = 25f;

        internal struct CarryState
        {
            internal ThingWithComps Equipment;
            internal Vector3 DrawPosition;
        }

        private struct CachedFrame
        {
            internal bool Read, Valid;
            internal Vector3 Grip;
            internal Quaternion Rotation;
            internal float Side;
        }

        [ThreadStatic] private static CarryState current;
        private static CachedFrame normal, flipped;

        private static bool PrimaryFlag(Thing thing)
            => thing?.def?.defName == OneTrueFlagAura.FlagName
                && thing.ParentHolder is Pawn_EquipmentTracker equipment
                && ReferenceEquals(equipment.Primary, thing);

        internal static CarryState PushCarry(ThingWithComps weapon, Vector3 drawPosition)
        {
            CarryState previous = current;
            // A nested unrelated carry must not inherit the outer Flag's origin.
            current = PrimaryFlag(weapon)
                ? new CarryState { Equipment = weapon, DrawPosition = drawPosition }
                : default;
            return previous;
        }

        internal static void RestoreCarry(CarryState previous) => current = previous;

        private static bool ReadFrame(Mesh mesh, ref CachedFrame cache)
        {
            if (cache.Read) return cache.Valid;
            cache.Read = true;
            Vector3[] vertices = mesh.vertices;
            Vector2[] coordinates = mesh.uv;
            if (vertices.Length != 4 || coordinates.Length != 4) return false;
            var points = new float[16];
            for (int i = 0; i < 4; ++i)
            {
                if (Math.Abs(vertices[i].y) > .00001f) return false;
                points[4 * i] = coordinates[i].x; points[4 * i + 1] = coordinates[i].y;
                points[4 * i + 2] = vertices[i].x; points[4 * i + 3] = vertices[i].z;
            }
            if (!ThermalBarUv.TryCreate(points, out ThermalBarUv uv)) return false;
            uv.Point(GripPixelX / TexturePixels, 1f - GripPixelY / TexturePixels, out float x, out float z);
            Vector3 along = new Vector3(uv.Xu, 0, uv.Zu);
            float determinant = uv.Xu * uv.Zv - uv.Xv * uv.Zu;
            if (!ThermalBarUv.Finite(determinant) || Math.Abs(determinant) < .000001f
                || !ThermalBarUv.Finite(along.sqrMagnitude) || along.sqrMagnitude < .000001f) return false;
            cache.Side = determinant > 0 ? 1f : -1f;
            float tilt = CarryTiltDegrees * Mathf.Deg2Rad;
            Vector3 heading = new Vector3(cache.Side * Mathf.Sin(tilt), 0, Mathf.Cos(tilt));
            cache.Rotation = Quaternion.FromToRotation(along.normalized, heading);
            cache.Grip = new Vector3(x, 0, z);
            cache.Valid = true;
            return true;
        }

        private static bool Frame(Mesh mesh, out CachedFrame frame)
        {
            if (ReferenceEquals(mesh, MeshPool.plane10))
            { bool valid = ReadFrame(mesh, ref normal); frame = normal; return valid; }
            if (ReferenceEquals(mesh, MeshPool.plane10Flip))
            { bool valid = ReadFrame(mesh, ref flipped); frame = flipped; return valid; }
            frame = default; return false;
        }

        private static bool CarryPose(Mesh mesh, ref Matrix4x4 matrix)
        {
            if (!Frame(mesh, out CachedFrame frame)) return false;
            float scaleX = matrix.MultiplyVector(Vector3.right).magnitude;
            float scaleZ = matrix.MultiplyVector(Vector3.forward).magnitude;
            if (!ThermalBarUv.Finite(scaleX) || !ThermalBarUv.Finite(scaleZ)
                || scaleX < .000001f || scaleZ < .000001f) return false;
            Vector3 across = frame.Rotation * Vector3.right * scaleX;
            Vector3 upward = frame.Rotation * Vector3.forward * scaleZ;
            Vector3 grip = frame.Rotation * new Vector3(frame.Grip.x * scaleX, 0, frame.Grip.z * scaleZ);
            // Native carry drawPosition is cache-local during RenderCache and
            // world-space during RenderPawnAt. Pawn.DrawPos cannot replace it.
            matrix.m03 = current.DrawPosition.x + frame.Side * CarryGripOffsetX - grip.x;
            matrix.m23 = current.DrawPosition.z + CarryGripOffsetZ - grip.z;
            matrix.m00 = across.x; matrix.m20 = across.z;
            matrix.m02 = upward.x; matrix.m22 = upward.z;
            // Keep every native Y field, including rendering altitude, exact.
            return true;
        }

        private static MethodBase TargetMethod()
            => AccessTools.DeclaredMethod(typeof(ThermalPresentationNativeEquipmentDraw), "DrawEquipment",
                new[] { typeof(Mesh), typeof(Matrix4x4), typeof(Material), typeof(int), typeof(Thing), typeof(float) })
                ?? throw new MissingMethodException("The frozen Lite final equipment draw wrapper is required for the Flag offset.");

        [HarmonyPriority(Priority.Normal)]
        private static void Prefix(Mesh __0, ref Matrix4x4 __1, Thing __4)
        {
            if (!PrimaryFlag(__4)) return;
            if (ReferenceEquals(current.Equipment, __4) && CarryPose(__0, ref __1)) return;

            // Active aiming never enters DrawCarriedWeapon. Retain 0.4.3's
            // lowering there without changing its native aim, mesh or scale.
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
        {
            OneTrueFlagEquippedOffset.RestoreCarry(__state);
            return __exception;
        }
    }
}
