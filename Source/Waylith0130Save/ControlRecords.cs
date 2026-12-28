using System.Collections.Generic;
using System.Linq;
using Verse;

namespace SEAFHD2.CE
{
    // Keep the original Pawn-reference / deep-record dictionary layout. A discarded
    // or destroyed pawn would be written as a null key before the next tick cleanup.
    internal static class ControlRecords
    {
        internal static void Look<T>(ref Dictionary<Pawn,T> records, string label,
            ref List<Pawn> keys, ref List<T> values) where T : class, IExposable
        {
            if (Scribe.mode == LoadSaveMode.Saving)
            {
                var snapshot = records;
                if (records != null && records.Keys.Any(p => p.Destroyed))
                    snapshot = records.Where(pair => !pair.Key.Destroyed)
                        .ToDictionary(pair => pair.Key, pair => pair.Value, records.Comparer);
                Scribe_Collections.Look(ref snapshot, label, LookMode.Reference, LookMode.Deep, ref keys, ref values);
                return;
            }

            // Older saves can already have literal null victim keys. RimWorld skips
            // each missing pair by index. Do not shift the next pawn's saved state.
            Scribe_Collections.Look(ref records, label, LookMode.Reference, LookMode.Deep,
                ref keys, ref values, logNullErrors: false);
        }
    }
}
