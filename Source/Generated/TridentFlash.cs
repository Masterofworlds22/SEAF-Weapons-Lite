using System.Collections.Generic;
using UnityEngine;
using Verse;
using G = SEAFHD2.CE.EffectPreviewBeamGeometry;

namespace SEAFHD2.CE
{
    // Short-lived visuals only. Both backends supply the actual collision point
    // of each individual ray, including rays intercepted by terrain or shields.
    public sealed class TridentFlashMap : MapComponent
    {
        private const int Lifetime = 7;
        private readonly List<(Thing gun, Vector3 start, Vector3 end, int expiry, bool resolved, bool visible)> traces = new();
        public TridentFlashMap(Map map) : base(map) { }
        internal void Add(Vector3 a, Vector3 b, Thing gun)
        {
            Vector3 delta = (b - a).Yto0();
            if (delta.sqrMagnitude < .0001f) return;
            traces.Add((gun, a, b, Find.TickManager.TicksGame + Lifetime, false, false));
        }
        public override void MapComponentTick()
        {
            if (traces.Count == 0) return;
            int now = Find.TickManager.TicksGame;
            for (int i = traces.Count - 1; i >= 0; --i)
                if (traces[i].expiry <= now) traces.RemoveAt(i);
        }
        public override void MapComponentUpdate()
        {
            if (traces.Count == 0 || !MuzzlePose.Drawing(map)) return;
            for (int i = 0; i < traces.Count; i++)
            {
                var ray = traces[i];
                if (!ray.resolved)
                {
                    ray.visible = MuzzlePose.StartRay(ray.gun, map, ref ray.start, ray.end);
                    ray.gun = null;
                    ray.resolved = true;
                    traces[i] = ray;
                }
                int alpha = Mathf.Clamp(ray.expiry - Find.TickManager.TicksGame, 0, Lifetime);
                Vector3 a = ray.start, b = ray.end;
                if (ray.visible)
                {
                    G.Ribbon(a, b, .11f, G.Halo[alpha], .001f);
                    G.Ribbon(a, b, .064f, G.Inner[alpha], .002f);
                    G.Ribbon(a, b, .035f, G.Core[alpha], .003f);
                }
                G.Disk(b, .26f, G.Halo[alpha], .004f);
                G.Disk(b, .13f, G.Core[alpha], .005f);
            }
        }
    }
}
