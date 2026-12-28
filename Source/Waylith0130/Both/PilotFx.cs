using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
#if LITE_CE
using CombatExtended;
#endif

namespace SEAFHD2.CE
{
    internal enum PilotSurface { Ground, Stone, Water, Steel, Wood, Air }
    internal enum PilotEvent { Wake, Backblast, Bell, Tube, Gas, Vent, Impact, Rocket, Shell, RiflePuff, RifleDrift, Pressure, PressureHit, Pistol, Suppressor, Cylinder, ShotCloud, Pellets, Soft, Amber,
        JetGas, LauncherGas, SmallBlast, GrenadeBlast, ShapedBlast, FuseBlast, EMP, SmokeShell, ArcShell,
        Frag, HighExplosive, ImpactGrenade, Incendiary, SmokeVent, StunPulse }
    internal struct PilotMark
    {
        public Vector3 p, dir;
        public PilotEvent kind;
        public PilotSurface surface;
        public float power;
        public int seed, tick, life;
        public PilotMark(PilotEvent type, Vector3 pos, Vector3 axis,int id,int duration,float size=1, PilotSurface material=PilotSurface.Ground)
        {
            kind=type; p=pos; dir=axis; seed=id; life=duration;
            tick=GenTicks.TicksGame; power=size; surface=material;
        }
    }

    public sealed class PilotFx : MapComponent
    {
        struct Flight
        {
            public Thing shot;
            public PilotGun gun;
            public Vector3 start,axis;
            public int tick;
            public bool heavy, rifle;
        }
        struct PendingVent { public PilotGun gun; public PilotMark mark; }
        readonly List<Flight> streaks=new List<Flight>();
        readonly List<PendingVent> stops=new List<PendingVent>();
        readonly List<PilotMark> marks=new List<PilotMark>();
        readonly List<PilotMark> wisps=new List<PilotMark>();
        readonly List<PilotMark> wakes=new List<PilotMark>();
        readonly List<PilotMark> blasts=new List<PilotMark>();
        readonly List<PilotMark> contacts=new List<PilotMark>();
        internal JarPort Case;
        internal int Puffs, Utilities, Arcs, LastPulse;
        internal PilotEvent LastKind;
        internal int Shots, Vents, Backblasts, Motors, Segments, Blasts, HitCount, Tracers, Discards;
        internal Vector3 LastMotor, LastCenter;
        internal float LastRearReach;
        internal int WakeCount => wakes.Count;
        internal int LiveCount => marks.Count+wisps.Count+wakes.Count+blasts.Count+contacts.Count+stops.Count+streaks.Count;
        public PilotFx(Map map) : base(map) { }
        internal static void Warn(Exception e) => Log.WarningOnce("[SEAF Weapons Lite] Pilot effect skipped: "+e,1330043);

        internal static bool Visible(Map map, Vector3 v) => map!=null && map==Find.CurrentMap && QuasarPresentation.Finite(v)
            && v.InBounds(map) && !v.ToIntVec3().Fogged(map);

        static PilotSurface Surface(Map map,IntVec3 cell,Thing hit,bool elevated)
        {
            if (elevated) return PilotSurface.Air;
            if (hit is Pawn) return PilotSurface.Steel;
            if (hit is Plant) return PilotSurface.Wood;
            if (hit!=null)
            {
                ThingDef material = hit.Stuff ?? hit.def;
                if (material.stuffProps==null && hit.def.costList?.Count>0) material=hit.def.costList[0].thingDef;
                var categories=material?.stuffProps?.categories;
                if (categories?.Contains(StuffCategoryDefOf.Metallic)==true) return PilotSurface.Steel;
                if (categories?.Contains(StuffCategoryDefOf.Woody)==true) return PilotSurface.Wood;
                return PilotSurface.Stone;
            }
            var ground=cell.GetTerrain(map);
            if (ground==null || ground==TerrainDefOf.Space) return PilotSurface.Air;
            if (ground.IsWater) return PilotSurface.Water;
            if (ground.IsFloor || ground.IsRoad || ground.IsIce || ground.IsRock) return PilotSurface.Stone;
            return PilotSurface.Ground;
        }

        static void Add<T>(List<T> list,int max,T item)
        {
            if (list.Count>=max) list.RemoveAt(0);
            list.Add(item);
        }
        internal void Report(PilotGun gun,Thing shot,Vector3 point,Vector3 back,Vector3 dir)
        {
            Shots++;
            if(gun.parent.def.defName==Ordnance.Jar)
            {
                var port=gun.Located?gun.CasePort:point-dir*.46f;
                Case=new JarPort(port,dir,shot.thingIDNumber);
#if !LITE_CE
                if(Visible(map,port))Case.Eject(map);
#endif
            }
            if (!Visible(map,point)) return;
            int id=shot.thingIDNumber;
            string name=gun.parent.def.defName;
            if (Ordnance.IsGun(name))
            {
                if(gun.Located)
                {
                    bool jet=name==Ordnance.Jar;
                    Add(marks,96,new PilotMark(jet?PilotEvent.JetGas:PilotEvent.LauncherGas,point,dir,id,jet?12:20));
                    Puffs++;
                }
                return;
            }
            if (name is PilotGun.EAT or PilotGun.GR or PilotGun.MLS)
            {
                // Freeze launch bearing even after immediate CE disposal. Shorten
                // the visible fan where scenery blocks it, with no line damage.
                bool bell=name==PilotGun.GR, tube=name==PilotGun.MLS;
                float reach=bell ? 2.34f : tube ? 1.28f : 1.92f;
                for (float d=.1f;d<reach;d+=.1f)
                {
                    var c=(back-dir*d).ToIntVec3();
                    if (!c.InBounds(map) || c.Fogged(map) || c.Filled(map)) { reach=Math.Max(0,d-.1f);break; }
                }
                LastRearReach = reach;
                if (Visible(map,back) && reach>.09f)
                {
                    Add(marks,96,new PilotMark(bell?PilotEvent.Bell:tube?PilotEvent.Tube:PilotEvent.Backblast,
                        back,-dir,id,tube?26:35,reach,Surface(map,back.ToIntVec3(),null,false)));
                    Backblasts++;
                }
                Add(marks,96,new PilotMark(PilotEvent.Gas,point,dir,id,15,bell?.81f:tube?.37f:.60f));
                return;
            }

            if (ShotgunFx.IsGun(name))
            {
                if(gun.Located)Add(marks,96,gun.Shell.Cloud(name,point,dir,id));
                return;
            }

            if (CompactFx.IsGun(name))
            {
                if(!gun.Located)return;
                bool quiet=CompactFx.Quiet(name);
                float size=name==CompactFx.Senator?1.48f:name==CompactFx.Defender?1.03f:.72f;
                Add(marks,96,new PilotMark(quiet?PilotEvent.Suppressor:PilotEvent.Pistol,
                    point,dir,id,quiet?12:name==CompactFx.Senator?14:7,size));
                if(name==CompactFx.Senator)
                    Add(marks,96,new PilotMark(PilotEvent.Cylinder,gun.GapPort,gun.GapAxis,id,10));
                if(name==CompactFx.Defender)
                    ScheduleStop(gun,true,point,dir,id,.56f);
                return;
            }

            bool heavy=name is PilotGun.AC or PilotGun.AMR;
            bool rifle=RifleFx.IsRifle(name);
            if (rifle && !gun.Located) return;
            if (name==RifleFx.Concussive)
            {
                Add(marks,96,new PilotMark(PilotEvent.Pressure,point,dir,id,12));
                return;
            }
            int cadence=name==PilotGun.HMG?3:name==PilotGun.Stalwart?5:rifle?5:4;
            if (PilotTiming.Tracer(heavy,gun.Emissions,cadence))
                Add(streaks,64,new Flight { shot=shot, gun=gun, start=point,axis=dir,tick=GenTicks.TicksGame,heavy=heavy,rifle=rifle });
            if (rifle)
            {
                bool marksman=name is RifleFx.Diligence or RifleFx.Counter;
                float power=name==RifleFx.Counter?.84f:marksman?.65f:name==RifleFx.MA5C?.48f:.40f;
                Add(marks,96,new PilotMark(PilotEvent.RiflePuff,point,dir,id,
                    name==RifleFx.Counter?16:marksman?13:9,power));
                if(marksman) return;
            }
            else
            {
                if (heavy || gun.Emissions%2==1)
                    Add(marks,96,new PilotMark(PilotEvent.Gas,point,dir,id,heavy?19:10,heavy?1:name==PilotGun.HMG?.44f:name==PilotGun.Stalwart?.19f:.28f));
                if (heavy) return;
            }
            ScheduleStop(gun,rifle,point,dir,id,1f);
        }
        void ScheduleStop(PilotGun gun,bool rifle,Vector3 point,Vector3 dir,int id,float strength)
        {
            // The latest event for each weapon supersedes pending smoke in a
            // burst. Once released its wisp no longer follows the weapon.
            for (int i=stops.Count-1;i>=0;i--) if (stops[i].gun==gun) stops.RemoveAt(i);
            if (gun.Heat>(rifle?PilotTiming.RifleWarm:.12f))
                Add(stops,32,new PendingVent {gun=gun,mark=new PilotMark(
                    rifle?PilotEvent.RifleDrift:PilotEvent.Vent,point,dir,id,rifle?37:PilotTiming.WispTicks,gun.Heat*strength)});
        }

        internal void Wake(Vector3 a,Vector3 b,int source,int age,float width=1f)
        {
            if (!Visible(map,a) || !Visible(map,b)) return;
            Add(wakes,256,new PilotMark(PilotEvent.Wake,a,b-a,source+age*23,PilotTiming.WakeTicks,width));
            Segments++;
        }

        internal static void Discharge(Map map,Vector3 pos,int id,PilotEvent type,float size)
        {
            if (!Visible(map,pos)) return;
            var fx=map.GetComponent<PilotFx>();
            if(fx==null)return;
            int life=type==PilotEvent.EMP?16:type==PilotEvent.ArcShell?8:22;
            Add(fx.blasts,48,new PilotMark(type,pos,Vector3.forward,id,life,size));
            if(type==PilotEvent.ArcShell)fx.Arcs++;
            else fx.Utilities++;
            fx.LastCenter=pos;
            fx.LastPulse=id; fx.LastKind=type;
        }

        internal void ThrowBurst(PilotEvent kind,Vector3 at,int seed,float radius,int life,bool elevated,bool blast)
        {
            var cell=at.ToIntVec3();
            var surface=Surface(map,cell,cell.GetEdifice(map),elevated);
            // No retained launch axis. A grenade may have been at rest for seconds.
            Add(blasts,48,new PilotMark(kind,at,Vector3.zero,seed,life,radius,surface));
            LastPulse=seed; LastCenter=at; LastKind=kind;
            if(blast)Blasts++;
            else Utilities++;
        }

        internal static bool Blast(Map map,Vector3 center,Vector3 direction,ThingDef projectile,int id,float radius,bool elevated)
        {
            if (!Visible(map,center) || radius<=0 || !QuasarPresentation.Finite(radius)) return false;
            var fx=map.GetComponent<PilotFx>();
            if (fx==null) return false;
            IntVec3 cell=center.ToIntVec3();
            var surface=Surface(map,cell,cell.GetEdifice(map),elevated);
            var type=projectile.defName is "SEAFHD2_Projectile_EAT_17_HEAT" or PilotGun.Missile ||
                projectile.defName.StartsWith("SEAFHD2_Projectile_85mm_recoilless_",StringComparison.Ordinal)
                ? PilotEvent.Rocket : PilotEvent.Shell;
            type=Ordnance.Blast(projectile.defName,type,elevated);
            int duration=type==PilotEvent.Rocket?PilotTiming.BlastTicks:type==PilotEvent.Shell?45:
                type==PilotEvent.SmallBlast || type==PilotEvent.ShapedBlast?26:36;
            Add(fx.blasts,48,new PilotMark(type,center,direction,id,duration,radius,surface));
            fx.LastCenter=center; fx.Blasts++;
            fx.LastPulse=id; fx.LastKind=type;
            return true;
        }

        internal static void Contact(Thing shot,Thing gun,Thing hit,Vector3 point,Vector3 direction)
        {
            Map m=shot.Map;
            bool jet=gun?.def?.defName==Ordnance.Jar && Ordnance.Solid(shot.def.defName);
            if ((!jet && !PilotGun.Firearm(gun?.def?.defName)) || m==null || !shot.Spawned ||
                shot.def.defName is "SEAFHD2_Projectile_20mm_autocannon_AP_HE" or "SEAFHD2_Projectile_20mm_autocannon_Flak" ||
                hit is Pawn pawn && pawn.RaceProps.IsFlesh) return;
            if (hit?.Spawned==true && hit.Map==m)
            {
                if (hit is Pawn) point=hit.DrawPos;
                else
                {
                    var r=hit.OccupiedRect();
                    point.x=Mathf.Clamp(point.x,r.minX+.01f,r.maxX+.99f);
                    point.z=Mathf.Clamp(point.z,r.minZ+.01f,r.maxZ+.99f);
                }
            }
            if (!Visible(m,point) || point.ToIntVec3().GetRoof(m)?.isThickRoof==true) return;
            var fx=m.GetComponent<PilotFx>();
            if (fx==null) return;
            string name=gun.def.defName;
            if(ShotgunFx.IsGun(name))
            {
                var group=ShotShell.Of(shot);
                var comp=gun.TryGetComp<PilotGun>();
                if(group==null || comp==null)return;
                var surface=Surface(m,point.ToIntVec3(),hit,false);
                if(surface==PilotSurface.Air)return;
                comp.Eligible++;
                if(!group.Allow(point)) { comp.Grouped++; return; }
                comp.MaxGroup=Math.Max(comp.MaxGroup,group.Group.Count);
                bool hot=group.Hot && hit?.Spawned==true && hit.Map==m;
                if(hot)comp.Amber++;
                if(group.Slug)comp.Singles++;
                var kind=group.Slug?PilotEvent.Impact:group.Soft?PilotEvent.Soft:
                         hot?PilotEvent.Amber:PilotEvent.Pellets;
                float power=group.Slug?1.02f:name==ShotgunFx.Spray?.62f:name==ShotgunFx.M90?1.08f:.88f;
                Add(fx.contacts,128,new PilotMark(kind,point,direction.Yto0().normalized,
                    shot.thingIDNumber,group.Slug?23:hot?16:12,power,surface));
                fx.HitCount++;
                return;
            }
            float size=jet?1.12f:CompactFx.IsGun(name) ? CompactFx.StrikeScale(name) :
                RifleFx.IsRifle(name) ? RifleFx.ContactScale(name) :
                name switch { PilotGun.AC=>1.4f,PilotGun.AMR=>1.35f,PilotGun.HMG=>1.21f,PilotGun.Stalwart=>.81f,_=>1 };
            var type=name==RifleFx.Concussive?PilotEvent.PressureHit:PilotEvent.Impact;
            if (jet && hit?.Spawned==true && shot.def.defName is Ordnance.API or Ordnance.FMJI)
                type=PilotEvent.Amber;
            Add(fx.contacts,128,new PilotMark(type,point,direction.Yto0().normalized,
                shot.thingIDNumber,23,size,Surface(m,point.ToIntVec3(),hit,false)));
            fx.HitCount++;
        }

        static void Prune(List<PilotMark> items,int tick)
        {
            for(int i=items.Count-1;i>=0;i--)
                if(tick-items[i].tick>=items[i].life) items.RemoveAt(i);
        }
        public override void MapComponentTick()
        {
            int now=GenTicks.TicksGame;
            for(int i=stops.Count-1;i>=0;i--)
            {
                var e=stops[i];
                if(now-e.mark.tick < PilotTiming.StopDelay) continue;
                if(e.mark.tick==e.gun.ShotTick && Visible(map,e.mark.p))
                {
                    e.mark.tick=now;
                    if(e.gun.StillHeld && MuzzlePose.TryGet(e.gun.parent,map,out var pose) &&
                        Vector3.Dot(pose.forward,e.mark.dir)>.97f && (pose.tip-e.mark.p).Yto0().sqrMagnitude<.05f)
                        e.mark.p=pose.tip;
                    Add(wisps,32,e.mark);
                    Vents++;
                }
                stops.RemoveAt(i);
            }
            for(int i=streaks.Count-1;i>=0;i--)
                if(streaks[i].shot.Destroyed || !streaks[i].shot.Spawned || now-streaks[i].tick>=60) streaks.RemoveAt(i);
            Prune(marks,now); Prune(wisps,now); Prune(wakes,now); Prune(blasts,now); Prune(contacts,now);
        }

        public override void MapComponentUpdate()
        {
            if(!MuzzlePose.Drawing(map) || Find.CameraDriver==null) return;
            try
            {
                int now=GenTicks.TicksGame;
                var view=Find.CameraDriver.CurrentViewRect.ExpandedBy(4);
                float sun=.30f+.70f*map.skyManager.CurSkyGlow;
                void Draw(List<PilotMark> list)
                {
                    for (int i=0;i<list.Count;i++)
                    {
                        var e=list[i];
                        if (!view.Contains(e.p.ToIntVec3()) || !Visible(map,e.p) ||
                            (e.kind==PilotEvent.Wake && !Visible(map,e.p+e.dir))) continue;
                        int age=now-e.tick;
                        if(age>=0 && age<e.life) PilotArt.Render(e,age,sun);
                    }
                }
                Draw(wakes); Draw(marks); Draw(wisps); Draw(contacts); Draw(blasts);
                foreach (Flight f in streaks)
                {
                    if (!f.shot.Spawned || f.shot.Map!=map || f.shot.Destroyed) continue;
                    var p=f.gun.Display(f.shot,f.shot.DrawPos);
                    if (!Visible(map,p) || !view.Contains(p.ToIntVec3()) || Vector3.Dot((p-f.start).Yto0(),f.axis)<.63f) continue;
                    PilotArt.Tracer(p,f.axis,f.heavy,f.rifle);
                    Tracers++;
                }
            }
            catch (Exception e) { Warn(e); }
            finally { PilotArt.Flush(); }
        }

        public override void MapRemoved()
        {
            stops.Clear();streaks.Clear();contacts.Clear();wakes.Clear();marks.Clear();wisps.Clear();blasts.Clear();
            base.MapRemoved();
        }
    }

#if LITE_CE
    [HarmonyPatch(typeof(BulletCE),nameof(BulletCE.Impact))]
#else
    [HarmonyPatch(typeof(Bullet),"Impact")]
#endif
    internal static class PilotStrike
    {
#if LITE_CE
        static void Prefix(BulletCE __instance, Thing __0)
        {
            if (!PilotGun.IsPilot(__instance.equipment) || __instance.landed && __0==null && __instance.ExactPosition.y>.15f) return;
            try { PilotFx.Contact(__instance,__instance.equipment,__0,__instance.ExactPosition,__instance.velocity); }
            catch(Exception e) { PilotFx.Warn(e); }
        }
#else
        static void Prefix(Bullet __instance, Thing __0, bool __1, Thing ___equipment,Vector3 ___origin,Vector3 ___destination)
        {
            if (__1 || !PilotGun.IsPilot(___equipment)) return;
            try { PilotFx.Contact(__instance,___equipment,__0,__instance.ExactPosition,___destination-___origin); }
            catch(Exception e) { PilotFx.Warn(e); }
        }
#endif
    }

    // Read-only, called by the private capture harness. Production rendering
    // does not allocate strings or require the harness.
    public static class PilotDiagnostics
    {
        public static string Summary(Thing gun,Map map)
        {
            var g=gun?.TryGetComp<PilotGun>(); var e=map?.GetComponent<PilotFx>();
            if(g==null || e==null) return "";
            string Pt(Vector3 p) => FormattableString.Invariant($"{p.x:F4},{p.z:F4}");
            string shells=ShotgunFx.IsGun(gun.def.defName)
                ? $"|pellets={g.Pellets}|eligible={g.Eligible}|grouped={g.Grouped}|groupMax={g.MaxGroup}|amber={g.Amber}|slugs={g.Singles}" : "";
            if(Ordnance.IsGun(gun.def.defName))
                shells=$"|puffs={e.Puffs}|utilities={e.Utilities}|arcs={e.Arcs}|lastPulse={e.LastPulse}|payloadKind={(e.LastPulse==0?"none":e.LastKind.ToString())}";
            return FormattableString.Invariant($"shot={g.Emissions}|registered={g.Registered}|heat={g.Heat:F5}|stroke={g.Stroke:F5}|flash={g.Muzzles}|moved={g.FlashMoves}|slide={g.StrokeDraws}|barrel={g.HeatDraws}|front={Pt(g.Front)}|back={Pt(g.Back)}|axis={Pt(g.Axis)}|launch={Pt(g.LaunchPort)}|rearPort={Pt(g.LaunchRear)}|row={g.LaunchRow}|vent={e.Vents}|rear={e.Backblasts}|reach={e.LastRearReach:F3}|motors={e.Motors}|motor={Pt(e.LastMotor)}|segments={e.Segments}|wake={e.WakeCount}|blast={e.Blasts}|center={Pt(e.LastCenter)}|hit={e.HitCount}|tracers={e.Tracers}|active={e.LiveCount}|discard={e.Discards}{shells}");
        }
    }
}
