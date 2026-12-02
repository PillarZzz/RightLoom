using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace RightLoom
{
    // Only the resident worker owns this cache. Custom paths and non-file
    // scenes receive a fresh instance for each request.
    internal sealed class HandlerHints
    {
        private readonly Dictionary<string, string[]> shared = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);

        internal void Collect(List<MenuEntry> candidates, HashSet<string> labels, ProbeResult result,
            Func<string, ProbeAttribution> query)
        {
            var common = new HashSet<string>(candidates.Where(e => e.Scope == "*" ||
                String.Equals(e.Scope, "AllFilesystemObjects", StringComparison.OrdinalIgnoreCase))
                .Select(e => e.Com.Id), StringComparer.OrdinalIgnoreCase);
            var pending = new HashSet<string>(candidates.Select(e => e.Com.Id), StringComparer.OrdinalIgnoreCase);
            var claimed = new HashSet<string>(labels.Comparer);
            foreach (string id in common)
            {
                string[] known;
                if (!shared.TryGetValue(id, out known))
                    continue;
                var matches = known.Where(labels.Contains).ToArray();
                if (matches.Length == 0)
                    continue;
                result.Attributions.Add(new ProbeAttribution { Clsid = id, Labels = matches });
                claimed.UnionWith(matches);
                pending.Remove(id);
            }
            if (claimed.IsSupersetOf(labels))
                return;
            var ids = pending.ToArray();
            var found = new ProbeAttribution[ids.Length];
            Parallel.For(0, ids.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 },
                i => found[i] = query(ids[i]));
            foreach (var attribution in found.Where(a => a != null))
            {
                result.Attributions.Add(attribution);
                if (common.Contains(attribution.Clsid))
                {
                    string[] prior;
                    shared.TryGetValue(attribution.Clsid, out prior);
                    shared[attribution.Clsid] = attribution.Labels.Where(labels.Contains)
                        .Union(prior ?? new string[0], labels.Comparer).ToArray();
                }
            }
        }
    }
}
