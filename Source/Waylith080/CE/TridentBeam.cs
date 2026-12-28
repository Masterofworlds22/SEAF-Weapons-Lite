using CombatExtended.Lasers;
using UnityEngine;
using Verse;

namespace SEAFHD2.CE
{
    public sealed class TridentBeamCE : LaserBeamCE
    {
        private bool presented;
        public override void SpawnBeam(Vector3 a, Vector3 b)
        {
            if (presented) return;
            presented = true;
            (Map ?? launcher?.Map)?.GetComponent<TridentFlashMap>()?.Add(a, b, equipment);
        }
    }
}
