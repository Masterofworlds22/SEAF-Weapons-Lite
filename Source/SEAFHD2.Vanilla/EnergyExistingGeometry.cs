using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Verse;

namespace SEAFHD2.CE
{
    public sealed class FullEnergyMapComponent : MapComponent
    {
        private readonly HashSet<CompFullEnergyCharge> charges = new HashSet<CompFullEnergyCharge>();
        private readonly List<CompFullEnergyCharge> expiredCharges = new List<CompFullEnergyCharge>();
        private readonly List<FullEnergyImpact> impacts = new List<FullEnergyImpact>();
        public int ChargeDraws { get; private set; }
        public int ImpactDraws { get; private set; }
        public FullEnergyMapComponent(Map map) : base(map) { }
        public void Register(CompFullEnergyCharge charge) { if (charge != null) charges.Add(charge); }
        public void Impact(Vector3 center, float radius, bool rupture)
        {
            if (radius <= 0) return;
            if (impacts.Count >= 128) impacts.RemoveAt(0);
            impacts.Add(new FullEnergyImpact { Center = center, Radius = radius, Rupture = rupture, Tick = GenTicks.TicksGame });
        }
        public override void MapComponentTick()
        {
            expiredCharges.Clear();
            foreach (CompFullEnergyCharge charge in charges)
            { charge.UpdateSession(); if (charge.parent.Destroyed || !charge.PresentationActive) expiredCharges.Add(charge); }
            foreach (CompFullEnergyCharge charge in expiredCharges) charges.Remove(charge);
            impacts.RemoveAll(i => GenTicks.TicksGame - i.Tick > 24);
        }
        public override void MapComponentDraw()
        {
            foreach (CompFullEnergyCharge charge in charges) { charge.DrawCharge(); ++ChargeDraws; }
            foreach (FullEnergyImpact impact in impacts) { FullEnergyDrawing.Impact(impact.Center, impact.Radius, GenTicks.TicksGame - impact.Tick, impact.Rupture); ++ImpactDraws; }
        }
        private void Clear()
        {
            foreach (CompFullEnergyCharge charge in charges) charge.Cancel(false);
            charges.Clear(); impacts.Clear();
        }
        public override void MapRemoved() { Clear(); base.MapRemoved(); }
        public override void ExposeData() { if (Scribe.mode == LoadSaveMode.LoadingVars) Clear(); }
    }
    internal sealed class FullEnergyImpact { public Vector3 Center; public float Radius; public bool Rupture; public int Tick; }
    [StaticConstructorOnStartup]
    internal static class FullEnergyDrawing
    {
        private static readonly Material material = new Material(ShaderDatabase.TransparentPostLight)
            { name = "SEAF energy charge and plasma", mainTexture = BaseContent.WhiteTex, color = Color.white };
        private static readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        private static readonly Mesh disc = Polygon(Enumerable.Range(0, 24).Select(i => new Vector3(Mathf.Sin(i * Mathf.PI / 12) * .5f, 0, Mathf.Cos(i * Mathf.PI / 12) * .5f)).ToArray());
        private static readonly Mesh shard = Polygon(new[] { new Vector3(0, 0, -.5f), new Vector3(-.5f, 0, .2f), new Vector3(0, 0, .5f), new Vector3(.5f, 0, .2f) });
        private static readonly Mesh arc = ArcMesh();
        private static Mesh Polygon(Vector3[] vertices)
        {
            var mesh = new Mesh { name = "SEAF finished energy particle", vertices = vertices };
            var indices = new List<int>(); for (int i = 1; i < vertices.Length - 1; i++) { indices.Add(0); indices.Add(i); indices.Add(i + 1); }
            mesh.triangles = indices.ToArray(); mesh.RecalculateBounds(); mesh.RecalculateNormals(); return mesh;
        }
        private static Mesh ArcMesh()
        {
            var points = new List<Vector3>(); var indices = new List<int>();
            for (int i = 0; i <= 14; i++)
            {
                float a = i / 14f * Mathf.PI * 1.35f;
                points.Add(new Vector3(Mathf.Sin(a) * .5f, 0, Mathf.Cos(a) * .5f));
                points.Add(new Vector3(Mathf.Sin(a) * .46f, 0, Mathf.Cos(a) * .46f));
                if (i == 0) continue; int at = i * 2;
                indices.AddRange(new[] { at - 2, at, at - 1, at, at + 1, at - 1 });
            }
            var mesh = new Mesh { name = "SEAF plasma charge segmented arc", vertices = points.ToArray(), triangles = indices.ToArray() };
            mesh.RecalculateBounds(); mesh.RecalculateNormals(); return mesh;
        }
        private static void Draw(Mesh mesh, Vector3 pos, float angle, float width, float length, Color color)
        {
            block.SetColor(ShaderPropertyIDs.Color, color);
            Graphics.DrawMesh(mesh, Matrix4x4.TRS(pos, Quaternion.AngleAxis(angle, Vector3.up), new Vector3(width, 1, length)), material, 0, null, 0, block);
        }
        internal static void Bolt(Vector3 pos, Vector3 motion, float diameter)
        {
            pos.y = AltitudeLayer.MoteOverhead.AltitudeFor();
            float angle = motion.sqrMagnitude > .00001f ? motion.AngleFlat() : 0;
            Draw(shard, pos, angle, diameter * .6f, diameter * 2.7f, new Color(.1f, .52f, 1, .24f));
            Draw(disc, pos, 0, diameter * 1.65f, diameter * 1.65f, new Color(.15f, .55f, 1, .15f));
            pos.y += .002f; Draw(disc, pos, 0, diameter, diameter, new Color(.12f, .57f, 1, .9f));
            pos.y += .002f; Draw(disc, pos, 0, diameter * .36f, diameter * .5f, new Color(.8f, .96f, 1, .98f));
        }
        internal static void HotShot(Vector3 pos, Vector3 motion, float diameter)
        {
            pos.y = AltitudeLayer.MoteOverhead.AltitudeFor();
            float angle = motion.Yto0().sqrMagnitude > .0001f ? motion.Yto0().AngleFlat() : 0;
            Draw(shard, pos, angle, diameter * .9f, diameter * 3.6f, new Color(1, .24f, .08f, .24f));
            pos.y += .002f; Draw(shard, pos, angle, diameter * .36f, diameter * 2.8f, new Color(1, .46f, .16f, .94f));
            pos.y += .002f; Draw(shard, pos, angle, diameter * .10f, diameter * 2.4f, new Color(1, .95f, .78f, 1));
        }
        internal static void Charge(Vector3 muzzle, Vector3 heading, float progress, bool active, bool cooling, bool warning, bool severe, int tick, int ventAge, bool quasar)
        {
            float phase = tick * (severe ? 18 : warning ? 10 : 4);
            if (active)
            {
                Color edge = warning ? new Color(1, .42f, .12f, severe ? .9f : .6f) : new Color(.15f, .66f, 1, .6f);
                float size = (quasar ? .42f : .26f) + progress * (quasar ? .46f : .34f);
                Draw(arc, muzzle, phase, size, size, edge);
                Draw(arc, muzzle + heading * .03f, -phase + 180, size * .65f, size * .65f, new Color(.52f, .86f, 1, .65f));
                Draw(disc, muzzle, 0, size * .30f, size * .30f, new Color(.7f, .93f, 1, .72f));
                for (int i = 0; i < 3; i++)
                {
                    float f = ((tick + i * 7) % 21) / 21f;
                    float a = i * Mathf.PI * 2 / 3 + phase * Mathf.Deg2Rad;
                    Vector3 offset = new Vector3(Mathf.Sin(a), 0, Mathf.Cos(a)) * size * (.75f - f * .5f);
                    Draw(shard, muzzle + offset, -a * Mathf.Rad2Deg, .035f, .10f + progress * .08f, edge);
                }
                if (warning)
                    Draw(arc, muzzle, -phase * .7f, size * (severe ? 1.5f : 1.25f), size * (severe ? 1.5f : 1.25f), new Color(1, .32f, .08f, .28f + .2f * Mathf.Sin(tick * .7f)));
            }
            if (cooling || ventAge >= 0 && ventAge < 15)
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    Vector3 lateral = Vector3.Cross(heading, Vector3.up) * side;
                    float f = cooling ? (tick % 30) / 30f : ventAge / 15f;
                    Vector3 pos = muzzle - heading * .30f + lateral * (.08f + f * .22f);
                    Draw(shard, pos, lateral.AngleFlat(), .09f * (1 - f), .28f + f * .15f, new Color(.52f, .82f, 1, .24f * (1 - f)));
                }
            }
        }
        internal static void Impact(Vector3 pos, float radius, int age, bool rupture)
        {
            if (age < 0 || age > 24) return;
            pos.y = AltitudeLayer.MoteOverhead.AltitudeFor();
            float f = age / 24f, growth = Mathf.Min(1, age / 5f);
            float diameter = radius * 2;
            Draw(disc, pos, 0, diameter * growth, diameter * growth, new Color(.12f, .49f, 1, (rupture ? .28f : .18f) * (1 - f)));
            Draw(arc, pos, age * 3, diameter * growth, diameter * growth, new Color(.3f, .72f, 1, .7f * (1 - f)));
            Draw(arc, pos, age * -3 + 160, diameter * growth * .98f, diameter * growth * .98f, new Color(.3f, .72f, 1, .7f * (1 - f)));
            if (age < 8) Draw(disc, pos, 0, diameter * .3f * (1 - age / 8f), diameter * .3f * (1 - age / 8f), new Color(.78f, .95f, 1, .9f * (1 - age / 8f)));
            for (int i = 0; i < 7; i++)
            {
                float angle = (i * 137.5f + 17) * Mathf.Deg2Rad;
                Vector3 off = new Vector3(Mathf.Sin(angle), 0, Mathf.Cos(angle)) * radius * growth * .75f;
                Draw(shard, pos + off, -angle * Mathf.Rad2Deg, .035f * (1 - f), .18f * (1 - f), new Color(.45f, .83f, 1, .8f * (1 - f)));
            }
        }
    }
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
