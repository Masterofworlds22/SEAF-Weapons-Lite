using System.Runtime.CompilerServices;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace SEAFHD2.CE
{
    // A pose belongs to one equipped instance. Never carry it across a transfer,
    // a map change, a portrait render, or a save. Only world rendering writes it.
    internal sealed class MuzzlePose
    {
        static readonly ConditionalWeakTable<Thing, MuzzlePose> poses = new();
        Pawn pawn;
        Map map;
        int tick;
        internal Vector3 tip, forward;

        internal static bool Drawing(Map map) => map != null && Find.CurrentMap == map &&
            WorldRendererUtility.DrawingMap && UnityData.IsInMainThread && Scribe.mode == LoadSaveMode.Inactive;

        // Pixel centers measured on the actual 512-square Lite silhouettes,
        // from the upper left. FLAM's lower pilot light isn't the main outlet.
        static Vector2 Port(string name) => name switch
        {
            "SEAFHD2_Weapon_LAS_5_Gun"   => new Vector2(495.5f, 246.5f),
            "SEAFHD2_Weapon_LAS_7_Gun"   => new Vector2(495.5f, 212f),
            "SEAFHD2_Weapon_LAS_13_Gun"  => new Vector2(495.5f, 251.5f),
            "SEAFHD2_Weapon_LAS_16_Gun"  => new Vector2(495.5f, 246f),
            "SEAFHD2_Weapon_LAS_98_Gun"  => new Vector2(495.5f, 235.5f),
            "SEAFHD2_Weapon_PLAS_1_Gun"  => new Vector2(495.5f, 222.5f),
            "SEAFHD2_Weapon_SG_8P_Gun"   => new Vector2(495.5f, 251f),
            "SEAFHD2_Weapon_ARC_3_Gun"   => new Vector2(495.5f, 225.5f),
            "SEAFHD2_Weapon_ARC_12_Gun"  => new Vector2(495.5f, 234f),
            "SEAFHD2_Weapon_FLAM_40_Gun" => new Vector2(478f, 219f),
            "SEAFHD2_Weapon_JAR_5_Gun"   => new Vector2(495.5f, 242.5f),
            "SEAFHD2_Weapon_GL_21_Gun"   => new Vector2(495.5f, 187f),
            PilotGun.MG => new Vector2(495.5f, 224.5f),
            PilotGun.AC => new Vector2(495.5f, 237f),
            PilotGun.EAT => new Vector2(495.5f, 270.5f),
            PilotGun.Stalwart => new Vector2(495.5f, 239.5f),
            PilotGun.HMG => new Vector2(495.5f, 224f),
            PilotGun.AMR => new Vector2(495.5f, 248f),
            PilotGun.GR => new Vector2(495.5f, 228.5f),
            PilotGun.MLS => new Vector2(495.5f, 198.5f),
            _ when ShotgunFx.IsGun(name) => ShotgunFx.Pixel(name),
            _ => CompactFx.IsGun(name) ? CompactFx.Pixel(name) : RifleFx.Pixel(name)
        };

        internal static void Observe(Thing weapon, Mesh mesh, Matrix4x4 matrix)
        {
            Vector2 pixel = Port(weapon?.def?.defName);
            if (pixel.x <= 0 || QuasarExcludeDynamicCacheBake.Depth != 0 || !UnityData.IsInMainThread) return;
            Pawn owner = (weapon.ParentHolder as Pawn_EquipmentTracker)?.pawn;
            if (owner?.Spawned != true || owner.equipment?.Primary != weapon || !Drawing(owner.Map)
                || !CompQuasarHardwarePresentation.Frame(mesh, out var frame)) return;
            Vector2 uv = pixel / 512f;
            Vector3 tip = CompQuasarHardwarePresentation.Anchor(frame, matrix, uv);
            Vector3 axis = (tip - CompQuasarHardwarePresentation.Anchor(frame, matrix, uv - new Vector2(.25f, 0))).Yto0();
            if (!QuasarPresentation.Finite(tip) || !QuasarPresentation.Finite(axis)
                || axis.sqrMagnitude < .0001f || (tip - owner.DrawPos).Yto0().sqrMagnitude > 6.25f) return;
            var pose = poses.GetValue(weapon, Create);
            pose.pawn = owner;
            pose.map = owner.Map;
            pose.tick = GenTicks.TicksGame;
            pose.tip = tip;
            pose.forward = axis.normalized;
            if (PilotGun.IsPilot(weapon))
                PilotMount.Overlay(weapon, pose, frame, mesh, matrix, axis.magnitude * 4f);
        }

        static MuzzlePose Create(Thing _) => new MuzzlePose();

        internal static bool TryGet(Thing weapon, Map map, out MuzzlePose pose)
        {
            pose = null;
            if (weapon == null || weapon.Destroyed || !poses.TryGetValue(weapon, out var found)) return false;
            int age = GenTicks.TicksGame - found.tick;
            if (age < 0 || age > 6 || found.map != map || found.pawn?.Spawned != true ||
                found.pawn.Map != map || found.pawn.equipment?.Primary != weapon) return false;
            pose = found;
            return true;
        }

        // Only the cosmetic start is adjusted. A contact behind the visible
        // muzzle keeps its impact but must not receive a backwards beam.
        internal static bool StartRay(Thing weapon, Map map, ref Vector3 start, Vector3 end)
        {
            if ((end - start).Yto0().sqrMagnitude < .0001f) return false;
            if (!TryGet(weapon, map, out var pose)) return true;
            if ((pose.tip - start).Yto0().sqrMagnitude > 6.25f) return true;
            if (Vector3.Dot((end - pose.tip).Yto0(), pose.forward) <= .01f) return false;
            start = pose.tip;
            return true;
        }

        // Confine the attachment to the nozzle. The lobes farther out still
        // follow the recorded path of each fuel packet, including sweep shots.
        internal Vector3 PlumePoint(Vector3 origin, Vector3 sample)
        {
            Vector3 offset = (tip - origin).Yto0();
            if (offset.sqrMagnitude > 4f) return sample;
            float distance = (sample - origin).Yto0().magnitude;
            return sample + offset * Mathf.Clamp01(1f - distance / 2.5f);
        }
    }

    // The frame in which a shot first becomes visible owns its departure.
    // Match the back of the body to the barrel, then blend back to the native
    // position. Later recoil, aiming and weapon changes cannot bend an old shot.
    internal struct MuzzleDeparture
    {
        Thing weapon;
        Vector3 origin, correction, muzzle, axis;
        int startTick;
        bool resolved, anchored;
        internal MuzzleDeparture(Thing weapon, Vector3 origin) : this()
        {
            this.weapon = weapon;
            this.origin = origin;
            startTick = GenTicks.TicksGame;
        }

        internal void Resolve(Map map, float halfLength)
        {
            if (resolved) return;
            resolved = true;
            if (GenTicks.TicksGame - startTick <= 6 && MuzzlePose.TryGet(weapon, map, out var pose)
                && (pose.tip - origin).Yto0().sqrMagnitude < 4f)
            {
                axis = pose.forward;
                muzzle = pose.tip.WithY(origin.y);
                correction = (muzzle - origin).Yto0() + axis * halfLength;
                anchored = true;
            }
            weapon = null;
        }

        internal Vector3 Point(Vector3 native, bool tail = false)
        {
            if (!anchored) return native;
            float distance = (native - origin).Yto0().magnitude;
            if (tail && distance < .001f) return muzzle;
            return native + correction * Mathf.Clamp01(1f - distance / 4.5f);
        }

        internal Vector3 Direction(Vector3 at, Vector3 native)
        {
            if (!anchored) return native;
            float blend = Mathf.Clamp01((at - origin).Yto0().magnitude / 2f);
            return blend >= 1 ? native : Vector3.Lerp(axis, native.normalized, blend);
        }

        internal bool Forwards(Vector3 from, Vector3 to)
            => !anchored || Vector3.Dot((to - from).Yto0(), axis) > .001f;

        internal void Flash(int now, Color tint, float width)
        {
            int age = now - startTick;
            if (!anchored || age < 0 || age >= 3) return;
            float strength = 1f - age / 3f;
            var at = muzzle.WithY(AltitudeLayer.MetaOverlays.AltitudeFor() + .003f);
            float size = width * (.6f + .4f * strength);
            tint.a = .32f * strength;
            FlightPreviewDrawing.Draw(PlasmaShapes.Disc, at, Quaternion.identity, new Vector3(size, 1, size), tint);
            FlightPreviewDrawing.Draw(PlasmaShapes.Disc, at.WithY(at.y + .001f), Quaternion.identity,
                new Vector3(size * .48f, 1, size * .48f), new Color(1, 1, .96f, .9f * strength));
        }
    }
}
