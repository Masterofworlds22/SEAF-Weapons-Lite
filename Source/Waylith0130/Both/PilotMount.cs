using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
#if LITE_CE
using CombatExtended;
#endif

namespace SEAFHD2.CE
{
    public sealed class CompProperties_PilotGun : CompProperties
    {
        public CompProperties_PilotGun() { compClass = typeof(PilotGun); }
    }

    // Only cosmetic temperature travels with a save. Existing gun
    // owners, ammo, guidance, hit resolution and thermal verbs are untouched.
    public sealed class PilotGun : ThingComp
    {
        internal const string MG = "SEAFHD2_Weapon_MG_43_Gun", AC = "SEAFHD2_Weapon_AC_8_Gun",
            EAT = "SEAFHD2_Weapon_EAT_17_Gun", MLS = "SEAFHD2_Weapon_MLS_4X_Gun";
        internal const string Stalwart = "SEAFHD2_Weapon_M_105_Gun", HMG = "SEAFHD2_Weapon_MG_206_Gun",
            AMR = "SEAFHD2_Weapon_APW_1_Gun", GR = "SEAFHD2_Weapon_GR_8_Gun",
            Missile = "SEAFHD2_Projectile_MLS_4X_HEAT";
        internal static bool Automatic(string name) => name is MG or Stalwart or HMG;
        internal static bool Firearm(string name) => Automatic(name) || name is AMR or AC || RifleFx.IsRifle(name) || CompactFx.IsGun(name) || ShotgunFx.IsGun(name);
        internal static bool IsPilot(Thing gun) => gun?.def?.defName is EAT or GR or MLS || Ordnance.IsGun(gun?.def?.defName) || Firearm(gun?.def?.defName);
        internal Vector3 GapPort, GapAxis, CasePort;
#if LITE_CE
        internal int SpentCases;
#endif
        internal Vector3 LowerFront, LowerBack, LaunchRear;
        internal int LaunchRow = -1;
        int Remaining()
        {
#if LITE_CE
            return parent.TryGetComp<CompAmmoUser>()?.CurMagCount ?? 4;
#else
            return parent.TryGetComp<CompSealedLauncher>()?.RemainingTubes ?? 4;
#endif
        }
        internal int Emissions, Muzzles, Registered, StrokeDraws, HeatDraws, LastRound = -1;
        internal int ShotTick = -1000;
        internal Vector3 Front, Back, Axis;
        internal float Scale, Stroke;
        int firedBy=-1, firedOn=-1;
        internal Vector3 LaunchPort;
        MuzzleDeparture departure;
        internal ShotShell Shell;
        internal int Pellets, Eligible, Grouped, MaxGroup, Amber, Singles;
        internal bool Located;
        internal int FlashMoves;
        Pawn Holder => (parent.ParentHolder as Pawn_EquipmentTracker)?.pawn;
        internal Map FiredMap => Holder?.Map;
        int heatTick = -1;
        float atShot;
        internal float Heat => heatTick < 0 ? 0 : RifleFx.Cycles(parent.def.defName)
            ? PilotTiming.RifleCool(atShot, GenTicks.TicksGame - heatTick)
            : PilotTiming.Cool(atShot, GenTicks.TicksGame - heatTick);
        internal int Age => GenTicks.TicksGame - ShotTick;
        internal bool StillHeld => Holder?.Spawned == true && Holder.thingIDNumber == firedBy &&
            Holder.Map.uniqueID == firedOn && Holder.equipment?.Primary == parent;

        public override void PostExposeData()
        {
            base.PostExposeData();
#if LITE_CE
            if (parent.def.defName==CompactFx.Senator)
                Scribe_Values.Look(ref SpentCases,"seafSenatorSpentCases",0);
#endif
            if (!Automatic(parent.def.defName) && !RifleFx.Cycles(parent.def.defName)) return;
            Scribe_Values.Look(ref heatTick, "seafBarrelLastFire", -1);
            Scribe_Values.Look(ref atShot, "seafBarrelGlow", 0f);
        }

        internal Vector3 Display(Thing shot,Vector3 native)
        {
            if (!Located || Age>6 || (LastRound!=shot.thingIDNumber &&
                (Shell==null || ShotShell.Of(shot)!=Shell))) return native;
            return departure.Point(native);
        }

        internal void Launched(Thing round, Pawn pawn, Vector3 origin, Vector3 axis)
        {
            int now = GenTicks.TicksGame;
            if (round.thingIDNumber == LastRound) return;
            string name = parent.def.defName;
            if(ShotgunFx.IsGun(name))
            {
                // CE launches all projectiles of a shell synchronously. Link
                // each one before the single muzzle/light event is deduplicated.
                if(ShotShell.Of(round)!=null)return;
                if(ShotTick!=now) Shell=new ShotShell(name,round.def.defName);
                Shell.Bind(round);
                Pellets++;
            }
            if (ShotTick == now) return;
            bool machine = Automatic(name), rocket = name is EAT or GR or MLS;
            if (machine)
            {
                atShot = PilotTiming.Charge(atShot, heatTick, now, name==HMG?.092f:name==Stalwart?.045f:.06f);
                heatTick = now;
            }
            else if (RifleFx.Cycles(name))
            {
                atShot = PilotTiming.RifleCharge(atShot, heatTick, now);
                heatTick = now;
            }
#if LITE_CE
            if(name==CompactFx.Senator) SpentCases=PilotTiming.FiredCase(SpentCases);
#endif
            LastRound = round.thingIDNumber;
            Emissions++;
            firedBy = pawn.thingIDNumber;
            firedOn = pawn.Map.uniqueID;
            ShotTick = now;
            bool posed = MuzzlePose.TryGet(parent, pawn.Map, out var pose) && Scale > .1f &&
                Vector3.Dot(pose.forward, axis) > .72f;
            if (posed) Registered++;
            Vector3 nose = posed ? pose.tip : origin + axis * (rocket ? .9f : .78f);
            Vector3 direction = posed ? pose.forward : axis;
            Vector3 aft = posed ? Back : origin - direction * .59f;
            if (name==MLS)
            {
                // Both native magazines decrement after the Launch hook. The
                // visible rows alternate top/bottom, then repeat for the far pair.
                LaunchRow = (4-Remaining()) & 1;
                if (posed && LaunchRow==1) { nose=LowerFront; aft=LowerBack; }
            }
            LaunchRear = aft;
            Located = posed;
            LaunchPort = nose;
            if (posed && !rocket && !Ordnance.IsGun(name))
            {
                departure=new MuzzleDeparture(parent,origin);
                departure.Resolve(pawn.Map,ShotgunFx.IsGun(name) ? .20f : CompactFx.IsGun(name) ? .18f : RifleFx.IsRifle(name) ? .27f : machine?.36f:.44f);
            }
            if (round is Projectile_PilotRocket body) body.Begin(nose, direction);
#if LITE_CE
            if (name==MLS && round is Projectile_GuidedMissileCE guided)
#else
            if (name==GR && round is Projectile_RecoillessFlight recoilless)
                recoilless.exhaust.Begin(round,nose,direction);
            if (name==MLS && round is Projectile_GuidedMissileVanilla guided)
#endif
                guided.exhaust.Begin(round,nose,direction);
            pawn.Map.GetComponent<PilotFx>()?.Report(this, round, nose, aft, direction);
        }
    }

    // Register the white native bullet and the occasional tracer to the
    // same opening. No projectile position or collision ray is written.
#if LITE_CE
    [HarmonyPatch(typeof(ProjectileCE),"DrawAt")]
#else
    [HarmonyPatch(typeof(Projectile),"DrawAt")]
#endif
    static class PilotBulletDeparture
    {
#if LITE_CE
        static void Prefix(ProjectileCE __instance, ref Vector3 __0)
        {
            Thing gun=__instance.equipment;
#else
        static void Prefix(Projectile __instance, ref Vector3 __0,Thing ___equipment)
        {
            Thing gun=___equipment;
#endif
            if (PilotGun.Firearm(gun?.def?.defName) && gun.TryGetComp<PilotGun>() is PilotGun comp)
                __0=comp.Display(__instance,__0);
        }
    }

    // Keep the native flash, but move its diffuse light off the pawn's face.
    // Only the visual fleck changes. CE's lighting tracker reads the original
    // verb and projectile properties. A missing pose leaves native behavior.
    [HarmonyPatch(typeof(Verb), "TryCastNextBurstShot")]
    internal static class PilotShotLight
    {
        static void Shot(IntVec3 cell, Map map, FleckDef def, float scale, Verb verb)
        {
            ThingWithComps weapon = verb.EquipmentSource;
            if (def == FleckDefOf.ShotFlash && PilotGun.IsPilot(weapon) &&
                weapon.GetComp<PilotGun>() is PilotGun gun && gun.Age == 0 && gun.Located &&
                PilotFx.Visible(map,gun.LaunchPort))
            {
                string name = weapon.def.defName;
                float fraction = name==Ordnance.Jar ? .116f : name==Ordnance.GL ? .049f :
                    ShotgunFx.IsGun(name) ? ShotgunFx.Light(name) :
                    CompactFx.IsGun(name) ? CompactFx.Light(name) :
                    name==RifleFx.Concussive ? .05f : RifleFx.IsRifle(name) ? .125f : .27f;
                FleckMaker.Static(gun.LaunchPort.Yto0(),map,def,scale * fraction);
                gun.FlashMoves++;
                return;
            }
            FleckMaker.Static(cell,map,def,scale);
        }
        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var code = new List<CodeInstruction>(instructions);
            var native = AccessTools.DeclaredMethod(typeof(FleckMaker), nameof(FleckMaker.Static),
                new[]{typeof(IntVec3),typeof(Map),typeof(FleckDef),typeof(float)});
            if (native==null) return code;
            int i=code.FindIndex(op=>op.Calls(native));
            if (i<0 || i!=code.FindLastIndex(op=>op.Calls(native)) || code[i].labels.Count!=0 || code[i].blocks.Count!=0)
                return code;
            code[i] = CodeInstruction.Call(typeof(PilotShotLight), nameof(Shot));
            code.Insert(i,new CodeInstruction(OpCodes.Ldarg_0));
            return code;
        }
    }

    internal static class PilotMount
    {
        const float Split = 410f / 512f;
        // A maximum of 24 four-vertex-pair meshes. Clip moving UVs at the fixed
        // sleeve, rather than stretching the barrel or drawing it through the grip.
        static readonly Mesh[,] cycles = new Mesh[2, PilotTiming.StrokeTicks];
        static Mesh Cycle(Mesh original, int tick)
        {
            int row = ReferenceEquals(original, MeshPool.plane10Flip) ? 1 : 0;
            Mesh known = cycles[row, tick];
            if (known != null) return known;
            float retreat = PilotTiming.Offset(tick);
            var points = original.vertices;
            var uv = original.uv;
            var order = original.triangles;
            if (points.Length != 4 || uv.Length != 4 || order.Length != 6) return original;
            var vertices = new Vector3[8];
            var tex = new Vector2[8];
            var indices = new int[12];
            for (int i = 0; i < 4; i++)
            {
                int j = 0;
                while (j < 4 && (j == i || Math.Abs(uv[j].y - uv[i].y) > .001f)) j++;
                if (j == 4) return original;
                bool right = uv[i].x > .5f;
                var leftEnd = right ? points[j] : points[i];
                var rightEnd = right ? points[i] : points[j];
                var joint = Vector3.Lerp(leftEnd, rightEnd, Split);
                vertices[i] = right ? joint : leftEnd;
                vertices[i + 4] = right ? Vector3.Lerp(leftEnd, rightEnd, 1f - retreat) : joint;
                tex[i] = new Vector2(right ? Split : 0f, uv[i].y);
                tex[i + 4] = new Vector2(right ? 1f : Split + retreat, uv[i].y);
            }
            for (int i=0; i<6; i++) { indices[i]=order[i]; indices[i+6]=order[i]+4; }
            var result = new Mesh { name="SEAF AC-8 sliding sleeve", vertices=vertices, uv=tex, triangles=indices };
            result.RecalculateNormals();
            result.RecalculateBounds();
            return cycles[row,tick] = result;
        }

        internal static void Draw(Mesh mesh, Matrix4x4 matrix, Material material, int layer, Thing equipment)
        {
            if (equipment?.def?.defName == PilotGun.AC && UnityData.IsInMainThread &&
                QuasarExcludeDynamicCacheBake.Depth == 0 && equipment.TryGetComp<PilotGun>() is PilotGun g &&
                g.StillHeld && MuzzlePose.Drawing(g.FiredMap) && g.Age >= 0 && g.Age < PilotTiming.StrokeTicks &&
                CompQuasarHardwarePresentation.Frame(mesh, out _))
            {
                try { mesh = Cycle(mesh, g.Age); g.StrokeDraws++; }
                catch (Exception e) { PilotFx.Warn(e); }
            }
            Graphics.DrawMesh(mesh, matrix, material, layer);
        }

        internal static void Overlay(Thing item, MuzzlePose pose, ThermalBarUv frame, Mesh mesh, Matrix4x4 matrix, float scale)
        {
            var gun = item.TryGetComp<PilotGun>();
            if (gun == null || scale < .1f || scale > 6f) return;
            Vector3 At(float x, float y) => CompQuasarHardwarePresentation.Anchor(frame, matrix, new Vector2(x/512f,y/512f));
            string name = item.def.defName;
            bool mg = PilotGun.Automatic(name), ac = name == PilotGun.AC;
            int age = gun.Age;
            gun.Scale = scale;
            gun.Axis = pose.forward;
            gun.Back = At(16.5f,name==PilotGun.GR?226.5f:name==PilotGun.MLS?200f:270.5f);
            if (name==PilotGun.MLS)
            {
                gun.LowerFront = At(495.5f,243f);
                gun.LowerBack = At(16.5f,240f);
            }
            gun.Stroke = ac && gun.StillHeld ? PilotTiming.Offset(age)*scale : 0;
            pose.tip -= pose.forward * gun.Stroke;
            gun.Front = pose.tip;
            if (name==Ordnance.Jar) gun.CasePort=At(274f,239f);
            if (!PilotFx.Visible(Find.CurrentMap, gun.Front)) return;
            if (Ordnance.IsGun(name))
            {
                if (age>=0 && age<Ordnance.FlashLife(name) && gun.StillHeld && gun.Located)
                {
                    PilotArt.Impulse(name,pose.tip,pose.forward,age,gun.LastRound);
                    gun.Muzzles++;
                }
                return;
            }
            if (!PilotGun.Firearm(name)) return;
            if (ShotgunFx.IsGun(name))
            {
                float pulse=PilotTiming.ShellPulse(age,ShotgunFx.Quick(name));
                if(pulse>0 && gun.Shell!=null && gun.StillHeld && gun.Located)
                {
                    PilotArt.ShotFlash(name,gun,pose.tip,pose.forward,pulse);
                    gun.Muzzles++;
                }
                return;
            }
            if (CompactFx.IsGun(name))
            {
                if (name==CompactFx.Senator)
                {
                    gun.GapPort=At(241f,195f);
                    gun.GapAxis=(At(241f,150f)-gun.GapPort).Yto0().normalized;
                }
                if (PilotTiming.CompactPulse(age,name==CompactFx.Senator)>0 && gun.StillHeld && gun.Located)
                {
                    PilotArt.CompactFlash(name,gun,pose.tip,pose.forward,age);
                    gun.Muzzles++;
                }
                return;
            }
            if (RifleFx.IsRifle(name))
            {
                if ((name is RifleFx.Penetrator or RifleFx.MA5C) && gun.Heat>PilotTiming.RifleWarm)
                {
                    PilotArt.RifleHeat(mesh,matrix,name,gun.Heat);
                    gun.HeatDraws++;
                }
                if (age>=0 && age<3 && gun.StillHeld && gun.Located)
                {
                    PilotArt.RifleFlash(name,pose.tip,pose.forward,age,gun.LastRound,scale);
                    gun.Muzzles++;
                }
                return;
            }
            if (mg && gun.Heat > PilotTiming.Warm)
            {
                PilotArt.Barrel(mesh,matrix,name,gun.Heat,gun.Front,pose.forward,scale);
                gun.HeatDraws++;
            }
            if (age >= 0 && age < (mg ? 3 : 7) && gun.StillHeld)
            {
                if(name==PilotGun.AMR)
                    PilotArt.Brake(At(477,248),pose.tip,pose.forward,age,gun.LastRound);
                else PilotArt.Flash(pose.tip,pose.forward,ac,age,gun.LastRound,
                    name==PilotGun.Stalwart?.78f:name==PilotGun.HMG?1.32f:1f);
                gun.Muzzles++;
            }
        }
    }

    // CE's longer launch overload forwards here. CAN launches 50 pellets on
    // the same tick. The owning gun commits its muzzle/backblast only once.
#if LITE_CE
    [HarmonyPatch(typeof(ProjectileCE), nameof(ProjectileCE.Launch), new[] { typeof(Thing), typeof(Vector2), typeof(Thing) })]
#else
    [HarmonyPatch(typeof(Projectile), nameof(Projectile.Launch), new[] { typeof(Thing), typeof(Vector3),
        typeof(LocalTargetInfo), typeof(LocalTargetInfo), typeof(ProjectileHitFlags), typeof(bool), typeof(Thing), typeof(ThingDef) })]
#endif
    internal static class PilotLaunch
    {
#if LITE_CE
        static void Postfix(ProjectileCE __instance, Thing __0, Thing __2)
        {
            if (!Relevant(__2)) return;
            Observe(__instance,__0,__2,new Vector3(__instance.origin.x,0,__instance.origin.y),__instance.velocity.Yto0());
        }
#else
        static void Postfix(Projectile __instance, Thing __0, Vector3 __1, Thing __6, Vector3 ___destination)
        {
            if (!Relevant(__6)) return;
            Observe(__instance,__0,__6,__1,(___destination-__1).Yto0());
        }
#endif
        static bool Relevant(Thing item) => PilotGun.IsPilot(item);
        static void Observe(Thing round, Thing source, Thing item, Vector3 origin, Vector3 direction)
        {
            if (Ordnance.IsGun(item.def.defName) && !Ordnance.Carrier(item.def.defName,round.def.defName)) return;
            if (!(source is Pawn pawn) || !pawn.Spawned || pawn.equipment?.Primary != item ||
                !round.Spawned || round.Map != pawn.Map || !QuasarPresentation.Finite(direction)) return;
            try
            {
                if (item.def.defName is PilotGun.EAT or PilotGun.MLS)
                    item.TryGetComp<SpentTube>()?.Observe(pawn,round,direction);
                if (direction.sqrMagnitude > .00001f)
                    item.TryGetComp<PilotGun>()?.Launched(round, pawn, origin, direction.normalized);
            }
            catch (Exception e) { PilotFx.Warn(e); }
        }
    }
}
