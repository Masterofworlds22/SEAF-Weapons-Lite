using System;
#if !LITE_CE
using HarmonyLib;
#endif
using UnityEngine;
using Verse;
using static SEAFHD2.CE.PilotTiming;

namespace SEAFHD2.CE
{
    // Enroll the carrier, never a child arc ray, fragment or unrelated gun
    // sharing the same ammo. Both retain their existing departure renderer.
    internal static class Ordnance
    {
        internal const string Jar="SEAFHD2_Weapon_JAR_5_Gun", GL="SEAFHD2_Weapon_GL_21_Gun";
        const string Jet="SEAFHD2_Projectile_15x100_jet_", GL40="SEAFHD2_Projectile_40mm_heat_";
        internal const string APHE=Jet+"APHE", HE=Jet+"HE", API=Jet+"API", FMJI=Jet+"FMJI",
            Grenade=GL40+"HE", Timed=GL40+"TFuzed", HEDP="SEAFHD2_Projectile_40mm_HEAT",
            Pulse=GL40+"EMP", Screen=GL40+"Smoke", Lightning=GL40+"Arc";
        internal const float HalfShell=.192f;
        internal static bool IsGun(string name) => name is Jar or GL;
        internal static bool Solid(string round) => round==Jet+"FMJ" || round==Jet+"AP" ||
            round==Jet+"HP" || round is API or FMJI;
        internal static bool Direct(string round) => round is Grenade or Timed or Pulse or Screen;
        internal static bool Carrier(string name,string round) => name==Jar ? Solid(round) || round is APHE or HE :
            name==GL && (Direct(round) || round is HEDP or Lightning);
        internal static int FlashLife(string name) => name==GL?3:4;
        internal static PilotEvent Blast(string round,PilotEvent fallback,bool high) => round switch
        {
            APHE or HE => PilotEvent.SmallBlast,
            Timed when high => PilotEvent.FuseBlast,
            Grenade or Timed => PilotEvent.GrenadeBlast,
            HEDP => PilotEvent.ShapedBlast,
            _ => fallback
        };
#if LITE_CE
        // Called only after flight.CommitImpact(Armed) succeeded. No second
        // search or damage path. The existing trace renderer owns actual arcs.
        internal static void Arc(Projectile_SharedArcShellCE shell,Map map,Vector3 center)
        {
            if(shell.def.defName!=Lightning || shell.equipmentDef?.defName!=GL)return;
            try { PilotFx.Discharge(map,center.Yto0(),shell.thingIDNumber,PilotEvent.ArcShell,1); }
            catch(Exception ex){PilotFx.Warn(ex);}
        }
#endif
    }

    // The standard muzzle bias fades over 4.5 cells. At close range it
    // can outlive the actual flight, drawing the jet through a solid wall.
    // Fit the presentation to the available gap. No collision or extra travel.
    internal struct OrdnanceBore
    {
        MuzzleDeparture normal;
        Vector3 origin,tip,axis;
        float range,room,first,last;

        internal OrdnanceBore(Thing gun,Vector3 from,Vector3 heading,Map map,LocalTargetInfo target) : this()
        {
            bool aligned=MuzzlePose.TryGet(gun,map,out var pose) && Vector3.Dot(pose.forward,heading)>.72f;
            normal=new MuzzleDeparture(aligned?gun:null,from);
            // Limit the trail to the space in front of this shot's muzzle.
            tip=aligned?pose.tip.WithY(from.y):from;
            axis=aligned?pose.forward:heading;
            if(!aligned || !target.IsValid || !target.Cell.InBounds(map))return;
            Vector3 lane=(target.Cell.ToVector3Shifted()-from).Yto0();
            if(lane.sqrMagnitude<.01f || lane.sqrMagnitude>=4.5f*4.5f ||
                Vector3.Dot(lane.normalized,heading)<.90f)return;
            origin=from;
            axis=lane.normalized;
            range=lane.magnitude;
            room=range-Vector3.Dot(tip-from,axis);
            if(target.Cell.Filled(map))
                room-=.5f/Mathf.Max(Mathf.Abs(axis.x),Mathf.Abs(axis.z));
        }

        internal void Resolve(Map map,float half,float exhaust=0)
        {
            normal.Resolve(map,half+exhaust);
            if(range<=0)return;
            last=Mathf.Max(0,room-half);
            first=Mathf.Min(last,half+Mathf.Min(exhaust,Mathf.Max(0,room-2*half)*.22f));
        }
        internal Vector3 Point(Vector3 native,bool tail=false)
        {
            if(range<=0)return normal.Point(native,tail);
            Vector3 motion=(native-origin).Yto0();
            float along=Vector3.Dot(motion,axis);
            if(along>range+.5f)return native; // A pass-through continues on the real trajectory.
            if(tail && along<.001f)return tip;
            float t=Mathf.Clamp01(along/range);
            Vector3 lateral=motion-axis*along-(tip-origin).Yto0();
            lateral-=axis*Vector3.Dot(lateral,axis);
            return (tip+axis*Mathf.Lerp(first,last,t)+lateral*t).WithY(native.y);
        }
        internal Vector3 Direction(Vector3 native,Vector3 d) => normal.Direction(native,d);
        internal float Clearance(Vector3 nozzle) =>
            Vector3.Dot(nozzle-tip,axis);
    }

    public sealed partial class DominatorJetMapComponent
    {
#if !LITE_CE
        static readonly AccessTools.FieldRef<Projectile,Vector3> Origin=
            AccessTools.FieldRefAccess<Projectile,Vector3>("origin");
#endif
        // Establish one immutable departure per shot. A restored projectile
        // recovers its progress from the saved origin, never the shooter's
        // current location or the first frame visible to this camera.
        void Begin(Flight flight,Vector3 position)
        {
#if LITE_CE
            var shot=(CombatExtended.ProjectileCE)flight.Owner;
            var origin=new Vector3(shot.origin.x,position.y,shot.origin.y);
            var target=shot.intendedTarget;
            var gun=shot.equipment;
            flight.Bearing=shot.velocity.Yto0().normalized;
#else
            var shot=(Projectile)flight.Owner;
            var origin=Origin(shot).WithY(position.y);
            var target=shot.usedTarget;
            var gun=(shot.Launcher as Pawn)?.equipment?.Primary;
            flight.Bearing=(shot.ExactRotation * Vector3.forward).Yto0().normalized;
#endif
            if(flight.Bearing.sqrMagnitude<.001f)
                flight.Bearing=(position-origin).Yto0().normalized;
            flight.Departure=new OrdnanceBore(flight.Restored?null:gun,origin,flight.Bearing,map,target);
            flight.Departure.Resolve(map,Half(flight.Visual),PilotTiming.JetPlume(float.MaxValue,flight.Visual.exhaustLength));
            flight.Initialized=true;
        }

        static float Half(CompProperties_ProjectileFlightPresentation style) => style.bodyLength*.34f;
        static int Life(CompProperties_ProjectileFlightPresentation style) => Mathf.Clamp(style.trailTicks+6,1,30);

        public override void MapComponentUpdate()
        {
            if(flights.Count==0 || !MuzzlePose.Drawing(map) || Find.CameraDriver==null)return;
            try
            {
                var view=Find.CameraDriver.CurrentViewRect.ExpandedBy(7);
                int now=GenTicks.TicksGame;
                foreach(var flight in flights)
                {
                    var pts=flight.Points;
                    if(pts.Count==0)continue;
                    var style=flight.Visual;
                    bool live=IsLive(flight);
                    float half=Half(style);
                    var native=live?flight.Owner.DrawPos:pts[pts.Count-1].Position;
                    var head=flight.Departure.Point(native);
                    if(!PilotFx.Visible(map,head) || !view.Contains(head.ToIntVec3()))continue;
                    var dir=flight.Bearing;
                    for(int i=pts.Count-1;i>=0;--i)
                    {
                        var motion=(native-pts[i].Position).Yto0();
                        if(motion.sqrMagnitude<.00001f)continue;
                        dir=motion.normalized;
                        break;
                    }
                    if(dir.sqrMagnitude<.00001f)continue;
                    dir=flight.Departure.Direction(native,dir).Yto0().normalized;
                    var nozzle=head-dir*half;
                    float gap=flight.Departure.Clearance(nozzle);
                    float plume=PilotTiming.JetPlume(gap,style.exhaustLength);
                    if(live)
                    {
                        PilotArt.JetRound(flight.Owner,head,dir,nozzle,plume);
                        BodyDrawCount++;
                    }
                    if(gap<=0)continue;
                    // Smoke follows the sampled path from launch. Clip
                    // the oldest segment to the muzzle, including
                    // after impact when the body and motor have disappeared.
                    Vector3 newer=live?nozzle-dir*(plume*.67f):nozzle;
                    float left=style.trailLength*4.6f;
                    int life=Life(style);
                    for(int i=pts.Count-1;i>=0 && left>.001f;--i)
                    {
                        Vector3 at=flight.Departure.Point(pts[i].Position,true)-dir*half;
                        var step=(newer-at).Yto0();
                        if(Vector3.Dot(step,dir)<.001f)continue;
                        int age=now-pts[i].Tick;
                        if(age<0 || age>=life)continue;
                        float a=flight.Departure.Clearance(at);
                        if(a<0)
                        {
                            float b=flight.Departure.Clearance(newer);
                            if(b<=.001f)break;
                            step*=b/(b-a);
                        }
                        if(!PilotFx.Visible(map,newer-step))break;
                        float length=Mathf.Min(left,step.magnitude);
                        if(length<.001f)break;
                        PilotArt.JetVapor(newer,step.normalized,length,style,age,life,pts[i].Tick,
                            left-length*.5f,a<=.001f || i==0 || age==life-1,dir);
                        TrailDrawCount++;
                        if(a<=0)break;
                        newer=at;
                        left-=length;
                    }
                }
            }
            catch(Exception ex){PilotFx.Warn(ex);}
            finally{PilotArt.Flush();}
        }
    }

    internal static partial class PilotArt
    {
        // Narrow jacket with a darker base, a driving band, curved shoulder
        // and steel tip. The 40 mm silhouette is deliberately blunter.
        static readonly Material dart=Mask("Jacket",72,7,(x,z)=>Metal(x,z,false));
        static readonly Material grenade=Mask("Shell",72,7,(x,z)=>Metal(x,z,true));
        static readonly Material band=Mask("Band",36,8,(x,z)=>
            new Color(1,1,1,Fade((Mathf.Abs(x)-.80f)*6f)*Fade((Mathf.Abs(z)-.73f)*4)));
        static readonly Material shade=Mask("FlightShadow",48,0,(x,z)=>
            new Color(0,0,0,Fade((Mathf.Sqrt(x*x+z*z)-.44f)*1.83f)));

        static Color Metal(float x,float z,bool shell)
        {
            float t=(z+1)*.5f;
            float nose=Sat((t-(shell?.59f:.61f))/(shell?.41f:.39f));
            float w=.94f*Mathf.Sqrt(Sat(1-nose*nose));
            if(!shell)w*=1-.53f*nose;
            if(t<.09f)w*=.80f;
            float edge=Mathf.Abs(x)/Mathf.Max(.003f,w);
            float alpha=Fade((edge-.91f)*11f)*Fade((Mathf.Abs(z)-.95f)*22);
            float light=.44f+.54f*Bell((x+.28f)*2f);
            Color c=shell?new Color(.59f,.62f,.49f):new Color(.80f,.84f,.89f);
            if(t<.17f)c=new Color(.88f,.59f,.26f);
            if(t>.63f)c=shell?new Color(.83f,.82f,.77f):new Color(.98f,.92f,.77f);
            if(t<.055f || t>.948f || edge>.76f || t>.56f && t<.63f || t>.15f && t<.22f)
                c=new Color(.078f,.075f,.082f);
            c*=light;
            c.a=alpha;
            return c;
        }

        internal static void JetRound(Thing shot,Vector3 at,Vector3 d,Vector3 nozzle,float length)
        {
            float yaw=d.AngleFlat();
            int seed=shot.thingIDNumber+GenTicks.TicksGame*31;
            float power=.87f+.13f*Noise(seed);
            var style=shot.TryGetComp<CompProjectileFlightPresentation>().Props;
            Paint(dart,at,style.bodyWidth*.46f,style.bodyLength*.68f,yaw,Color.white,1);
            if(length<.01f)return;
            float l=length*power;
            Paint(flame,nozzle-d*(.46f*l),style.exhaustWidth*.78f,l*1.02f,yaw+180,Color.white,.99f);
            Paint(streak,nozzle-d*(.37f*l),.044f,l*.80f,yaw,hot,1);
            Paint(glow,nozzle-d*(.45f*l),.195f,l*1.28f,yaw,style.exhaustColor,1.28f);
            Bloom(nozzle,Mathf.Min(.132f,length),hot,1.06f);
        }
        // Tile consecutive slices of the same noise field along the sampled
        // path. Adjacent ends share their profile, so variations in native
        // projectile speed do not turn the exhaust into a row of puffs.
        static readonly Material[] jetVapor=VaporRibbon();
        static Material[] VaporRibbon()
        {
            var slices=new Material[32];
            for(int i=0;i<slices.Length;++i)
            {
                int index=i&15;
                bool tail=i>=16;
                slices[i]=Mask("JetVapor"+i,72,2,(x,z)=>{
                    float angle=(index+.5f+.5f*z)*(Mathf.PI/8);
                    float u=Mathf.Sin(angle),v=Mathf.Cos(angle);
                    float curl=Field(2.1f*u,2.1f*v);
                    float eddy=Field(8*u+3*x,8*v-2*x);
                    float fleck=Field(17*u-6*x,17*v+7*x);
                    float q=(x-.31f*curl-.105f*eddy)/(1.02f+.46f*eddy+.26f*fleck);
                    float density=.68f*Bell(q*5.45f)+(.36f+.32f*eddy+.26f*fleck)*Bell(q*2.15f);
                    float soften=tail?Fade((.27f-z-.23f*eddy)/1.20f):1;
                    return new Color(1,1,1,Sat(density)*Fade((Mathf.Abs(x)-.76f)/.24f)*soften);
                });
            }
            return slices;
        }

        internal static void JetVapor(Vector3 newer,Vector3 d,float length,
            CompProperties_ProjectileFlightPresentation style,int age,int life,int sample,float remaining,bool tail,Vector3 axis)
        {
            float t=age/(float)life;
            float width=style.trailWidth*(3.12f+5.75f*t);
            float alpha=.96f*Fade(t)*Fade(1-remaining*.46f);
            if(length<.002f || alpha<.006f)return;
            // All slices within a flight share one transverse direction.
            // Shear the quad along the actual step so adjacent end planes
            // meet, even where the corrected launch path bends. Overlapping
            // transparent quads would leave a bright line at every joint.
            Vector3 mid=newer-d*(length*.5f);
            var m=Matrix4x4.identity;
            m.m00=axis.z*width; m.m20=-axis.x*width;
            m.m02=d.x*length; m.m22=d.z*length;
            m.m03=mid.x; m.m13=Height; m.m23=mid.z;
            tint.Clear();
            tint.SetColor(ShaderPropertyIDs.Color,new Color(1,.99f,.968f,alpha));
            Graphics.DrawMesh(MeshPool.plane10,m,jetVapor[(sample&15)+(tail?16:0)],0,null,0,tint);
        }

        internal static void LauncherRound(Thing shot,Vector3 at,Vector3 d,Vector3 foot,float lift)
        {
            float yaw=d.AngleFlat();
            Color mark=shot.def.defName switch {
                Ordnance.Timed => new Color(.98f,.69f,.13f),
                Ordnance.HEDP => new Color(.98f,.31f,.08f),
                Ordnance.Pulse => new Color(.30f,.75f,1),
                Ordnance.Screen => new Color(.93f,.95f,1),
                Ordnance.Lightning => new Color(.52f,1,.97f),
                _ => new Color(.78f,.13f,.08f)
            };
            if(lift>.03f && PilotFx.Visible(shot.Map,foot))
                Paint(shade,foot,.167f+.05f*lift,.34f,yaw,Color.black,.44f-.22f*lift);
            Paint(grenade,at,.172f,2*Ordnance.HalfShell,yaw,Color.white,1);
            Paint(band,at+d*.003f,.134f,.067f,yaw,mark,.95f);
        }
    }
}
