using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace RightLoom
{
    internal sealed class SnapshotItem
    {
        public string Path { get; set; }
        public string RegistryPath { get; set; }
        public MenuScene Scenes { get; set; }
        public string Name { get; set; }
        public string Clsid { get; set; }
        public string Dll { get; set; }
        public bool Hidden { get; set; }
        public bool Blocked { get; set; }
        public bool Shift { get; set; }
        public bool Programmatic { get; set; }
    }

    internal sealed class MenuSnapshot
    {
        public string TimestampUtc { get; set; }
        public List<SnapshotItem> Items { get; set; }
    }

    internal enum FindingKind { New, Revived, Ghost }

    internal sealed class GuardFinding
    {
        internal MenuEntry Entry;
        internal FindingKind Kind;
        internal bool CanBlock
        {
            get { return Entry.CanToggle && !Entry.Blocked && !Entry.Hidden; }
        }
    }

    internal sealed class SnapshotGuard
    {
        private readonly string file;
        private readonly TransactionStore store;

        internal SnapshotGuard(string directory, TransactionStore store)
        {
            file = Path.Combine(directory, "snapshot.json");
            this.store = store;
        }

        internal MenuSnapshot Load()
        {
            if (!File.Exists(file))
                return null;
            MenuSnapshot result = AtomicJson.Read<MenuSnapshot>(file);
            if (result == null || result.Items == null || String.IsNullOrEmpty(result.TimestampUtc))
                throw new InvalidDataException("无法读取菜单基线。");
            return result;
        }

        internal MenuSnapshot Save(MenuIndex current)
        {
            if (current.Unreadable.Count != 0)
                throw new IOException("部分注册项无法读取，已保留原基线。");
            var baseline = new MenuSnapshot
            {
                TimestampUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                Items = current.Entries.Select(e => new SnapshotItem
                {
                    Path = e.Path, RegistryPath = e.RegistryPath, Scenes = e.Scenes, Name = e.Title,
                    Clsid = e.IsCom ? e.Com.Id : null, Dll = e.IsCom ? e.Vendor.Path : null,
                    Hidden = e.Hidden, Blocked = e.Blocked, Shift = e.Shift, Programmatic = e.Programmatic
                }).ToList()
            };
            AtomicJson.Save(file, baseline);
            return baseline;
        }

        internal static List<GuardFinding> Compare(MenuSnapshot baseline, MenuIndex current)
        {
            var findings = new List<GuardFinding>();
            var prior = baseline == null ? null : baseline.Items.ToDictionary(i => i.Path, StringComparer.OrdinalIgnoreCase);
            foreach (MenuEntry entry in current.Entries)
            {
                SnapshotItem old;
                if (prior != null)
                {
                    if (!prior.TryGetValue(entry.Path, out old) || !String.Equals(old.Clsid,
                        entry.IsCom ? entry.Com.Id : null, StringComparison.OrdinalIgnoreCase))
                        findings.Add(new GuardFinding { Entry = entry, Kind = FindingKind.New });
                    else if ((old.Hidden || old.Blocked) && entry.Active)
                        findings.Add(new GuardFinding { Entry = entry, Kind = FindingKind.Revived });
                }
                if (entry.Ghost)
                    findings.Add(new GuardFinding { Entry = entry, Kind = FindingKind.Ghost });
            }
            return findings;
        }

        internal Transaction LastBlock()
        {
            return store.History().LastOrDefault(tx => tx.State == "active" && tx.Category == "guard");
        }

        internal string Block(IEnumerable<GuardFinding> findings)
        {
            var ops = new List<RegistryOp>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (MenuEntry entry in findings.Where(f => f.CanBlock).Select(f => f.Entry))
            {
                if (!seen.Add(entry.IsCom ? entry.Com.Id : entry.Path))
                    continue;
                ops.Add(entry.IsCom ? RegistryOp.Set(WindowsRegistryGateway.Blocked, entry.Com.Id,
                    "RightLoom: " + entry.Title, RegistryValueKind.String) :
                    RegistryOp.Set(entry.Path, "LegacyDisable", "", RegistryValueKind.String));
            }
            return ops.Count == 0 ? null : store.Apply("巡检拦截 · " + ops.Count + " 条规则", ops, "guard");
        }
    }
}
