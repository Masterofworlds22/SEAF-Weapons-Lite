using RimWorld;
using UnityEngine;
using Verse;

namespace SEAFHD2.CE
{
    public sealed partial class Projectile_PlasmaCE : Bullet
    {
        public override int UpdateRateTicks => 1;

        protected override void TickInterval(int delta)
        {
            SampleFlight(true);
            base.TickInterval(delta);
            SampleFlight(false);
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false) => DrawFlight(destination - origin);
        protected override void Impact(Thing hitThing, bool blockedByShield = false) => CommitImpact(hitThing, blockedByShield);
        private void NativeImpact(Thing hitThing, bool shielded) => base.Impact(hitThing, shielded);
        private void ApplyRadial(Map map, Vector3 center, Thing source, PlasmaRadialExtension p, Thing hitThing)
            => FullEnergyRadial.Apply(map, center, source, def, p, hitThing);
    }

    // Vanilla's retained flame renderer supplies the same material as CE.
    // Build only the two missing radial meshes, with the donor proportions.
    [StaticConstructorOnStartup]
    internal static class PlasmaShapes
    {
        internal static Mesh Quad => MeshPool.plane10;
        internal static readonly Mesh Disc = MakeCircle(false);
        internal static readonly Mesh Ring = MakeCircle(true);

        private static Mesh MakeCircle(bool ring)
        {
            int sides = ring ? 24 : 12;
            var vertices = new Vector3[ring ? sides * 2 : sides + 1];
            var triangles = new int[sides * (ring ? 6 : 3)];
            for (int i = 0; i < sides; ++i)
            {
                float angle = i * Mathf.PI * 2 / sides;
                Vector3 direction = new Vector3(Mathf.Sin(angle), 0, Mathf.Cos(angle));
                vertices[i] = direction * .5f;
                if (ring) vertices[i + sides] = direction * .43f;
                int next = (i + 1) % sides;
                int offset = i * (ring ? 6 : 3);
                triangles[offset] = i;
                triangles[offset + 1] = next;
                triangles[offset + 2] = ring ? i + sides : sides;
                if (!ring) continue;
                triangles[offset + 3] = next;
                triangles[offset + 4] = next + sides;
                triangles[offset + 5] = i + sides;
            }
            var uv = new Vector2[vertices.Length];
            for (int i = 0; i < vertices.Length; ++i) uv[i] = new Vector2(vertices[i].x + .5f, vertices[i].z + .5f);
            var mesh = new Mesh { name = ring ? "SEAF plasma ring" : "SEAF plasma disc", vertices = vertices, triangles = triangles, uv = uv };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
