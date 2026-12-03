using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace RightLoom
{
    internal sealed class LiveMenuBuilder
    {
        private readonly IRegistryGateway gateway;
        private readonly MenuIconExtractor icons = new MenuIconExtractor();
        private readonly Dictionary<string, Dictionary<string, LiveMenuItem>> observed =
            new Dictionary<string, Dictionary<string, LiveMenuItem>>(StringComparer.OrdinalIgnoreCase);

        internal LiveMenuBuilder(IRegistryGateway gateway)
        {
            this.gateway = gateway;
        }

        internal Task<LiveMenuDocument> ReadAsync(ProbeClient client, ProbeTarget target)
        {
            return Task.Run(delegate
            {
                var outcome = client.Read(target);
                return outcome.Live ? Build(target, outcome.Result) : BuildRegistryFallback(target, outcome.Message);
            });
        }

        internal LiveMenuDocument BuildRegistryFallback(ProbeTarget target, string reason)
        {
            var index = new FileTypeScanner(gateway).ForTarget(target);
            var resolver = new ClsidResolver(new MergedRegistry(gateway), new VendorIdentifier());
            var doc = new LiveMenuDocument { Notice = (reason ?? "").Contains("超时") ?
                "实时探测超时，已显示注册表完整项" : "实时探测未完成，已显示注册表完整项", ProbeError = reason };
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in index.Entries)
            {
                string modern = NormalizeId(entry.ExplorerCommandHandler);
                var row = RegistrationRow(entry, modern, resolver);
                if (entry.Hidden || entry.Shift || entry.Programmatic || entry.Blocked || (modern != null && Blocked(modern)))
                {
                    doc.SuppressedItems.Add(row);
                    if (row.TargetClsid != null)
                        seen.Add(row.TargetClsid);
                }
                else
                    doc.AddVisible(row);
            }
            IncludeBlocked(target, doc, seen, resolver);
            return doc;
        }

        private LiveMenuItem RegistrationRow(MenuEntry entry, string modern, ClsidResolver resolver)
        {
            var row = MakeRow(ProbeItem.Create(entry.Caption ?? "", "", false, 0), entry, modern, null, resolver);
            if (entry.MachineHidden || entry.MachineShift || entry.Programmatic)
                row.CanToggle = false;
            if (entry.IsCom && entry.Com.Id == null)
            {
                row.Kind = LiveMenuKind.ClassicComHandler;
                row.VendorDisplay = entry.Source;
                row.CanToggle = row.CanEditKey = row.CanShift = false;
            }
            return row;
        }

        internal LiveMenuDocument Build(ProbeTarget target, ProbeResult probe)
        {
            MenuIndex index = new FileTypeScanner(gateway).ForTarget(target);
            var resolver = new ClsidResolver(new MergedRegistry(gateway), new VendorIdentifier());
            var doc = new LiveMenuDocument();
            var active = index.Entries.Where(e => e.Active).ToList();
            var labels = (probe.Attributions ?? new List<ProbeAttribution>()).Where(a => a != null && a.Labels != null)
                .SelectMany(a => a.Labels.Select(label => new { Label = label, Id = NormalizeId(a.Clsid) }))
                .Where(a => a.Id != null).ToLookup(a => a.Label, a => a.Id, StringComparer.CurrentCultureIgnoreCase);
            var verbMatches = new Dictionary<ProbeItem, MenuEntry>();
            var items = MenuSequence.Clean(probe.Items, i => i.IsSeparator, i => i.DisplayName);
            foreach (ProbeItem item in items.Where(i => !i.IsSeparator && !String.IsNullOrEmpty(i.Verb) &&
                !IsSystemItem(i) && NormalizeId(i.Verb) == null))
            {
                MenuEntry match = Unique(active.Where(e => !e.IsCom && Equal(WindowsRegistryGateway.RegistryLeaf(e.Path), item.Verb)));
                if (match != null)
                    verbMatches[item] = match;
            }
            var titleCounts = items.ToLookup(i => i.DisplayName, StringComparer.CurrentCultureIgnoreCase);
            var unclaimed = items.Where(i => !i.IsSeparator && !verbMatches.ContainsKey(i) &&
                !IsSystemItem(i) && NormalizeId(i.Verb) == null && i.OwnerClsid == null)
                .ToLookup(i => i.DisplayName, StringComparer.CurrentCultureIgnoreCase);
            foreach (ProbeItem item in items)
            {
                string modern = IsSystemItem(item) ? null : NormalizeId(item.OwnerClsid) ?? NormalizeId(item.Verb);
                string[] owners = labels[item.DisplayName].Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                MenuEntry entry = null;
                string classic = null;
                if (!item.IsSeparator && modern == null && !IsSystemItem(item) &&
                    !verbMatches.TryGetValue(item, out entry))
                {
                    if (owners.Length == 1 && unclaimed[item.DisplayName].Count() == 1)
                    {
                        classic = owners[0];
                        entry = active.FirstOrDefault(e => e.IsCom && Equal(e.Com.Id, classic));
                    }
                    else if (owners.Length == 0 && titleCounts[item.DisplayName].Count() == 1 &&
                        !String.IsNullOrWhiteSpace(item.DisplayName))
                        entry = Unique(active.Where(e => !verbMatches.ContainsValue(e) && Equal(e.Title, item.DisplayName)));
                }
                if (modern != null)
                    entry = Unique(active.Where(e => Equal(NormalizeId(e.ExplorerCommandHandler), modern)));
                var row = MakeRow(item, entry, modern, classic, resolver);
                doc.AddVisible(row);
            }
            foreach (var group in doc.VisibleItems.Where(r => r.TargetClsid != null).GroupBy(r => r.TargetClsid))
            {
                var reported = (probe.Attributions ?? new List<ProbeAttribution>()).Where(a =>
                    a != null && a.Labels != null && Equal(NormalizeId(a.Clsid), group.Key)).SelectMany(a => a.Labels);
                string[] siblings = group.Select(r => r.DisplayName).Concat(reported).Where(s => !String.IsNullOrWhiteSpace(s)).Distinct().ToArray();
                foreach (LiveMenuItem row in group)
                    row.SiblingLabels = siblings;
            }
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (MenuEntry entry in index.Entries)
            {
                string modern = NormalizeId(entry.ExplorerCommandHandler);
                if (!(entry.Hidden || entry.Shift || entry.Blocked || (modern != null && Blocked(modern))))
                    continue;
                var row = RegistrationRow(entry, modern, resolver);
                if (row.TargetClsid == null || seen.Add(row.TargetClsid))
                    doc.SuppressedItems.Add(row);
            }
            IncludeBlocked(target, doc, seen, resolver);
            // Explorer can still enumerate a blocked extension until it restarts.
            var blockedIds = new HashSet<string>(doc.SuppressedItems.Where(r => r.TargetClsid != null && Blocked(r.TargetClsid))
                .Select(r => r.TargetClsid),StringComparer.OrdinalIgnoreCase);
            if (doc.VisibleItems.RemoveAll(r => r.TargetClsid != null && blockedIds.Contains(r.TargetClsid)) > 0)
            {
                var visible = MenuSequence.Clean(doc.VisibleItems, r => r.IsSeparator, r => r.DisplayName);
                doc.VisibleItems.Clear();
                doc.VisibleItems.AddRange(visible);
                doc.UpdateSlots();
            }
            return doc;
        }

        private void IncludeBlocked(ProbeTarget target, LiveMenuDocument doc, HashSet<string> seen, ClsidResolver resolver)
        {
            string scope = target.Scene + "|" + (target.CustomPath ?? target.Extension);
            lock (observed)
            {
                Dictionary<string, LiveMenuItem> prior;
                if (!observed.TryGetValue(scope, out prior))
                    observed[scope] = prior = new Dictionary<string, LiveMenuItem>();
                if (doc.Notice == null)
                    foreach (LiveMenuItem row in doc.VisibleItems.Where(r => r.TargetClsid != null))
                        prior[row.TargetClsid] = row;
                foreach (string id in new[] { false, true }.SelectMany(m => gateway.ValueNames(m, WindowsRegistryGateway.Blocked))
                    .Select(NormalizeId).Where(s => s != null).Distinct())
                {
                    LiveMenuItem row;
                    if (!prior.TryGetValue(id, out row))
                    {
                        ComRegistration com = resolver.Resolve(id);
                        if (!PackageMenuScopes.Applies(gateway, target, com))
                            continue;
                        var data = new MergedRegistry(gateway).Text(WindowsRegistryGateway.Blocked, id);
                        string label = data != null && data.StartsWith("RightLoom: ", StringComparison.Ordinal) ?
                            data.Substring(11) : com.FriendlyName ?? com.PackageName;
                        row = MakeRow(ProbeItem.Create(label ?? id, id, false, 0), null, id, null, resolver);
                    }
                    LiveMenuItem registered = doc.SuppressedItems.Find(r => r.TargetClsid == id);
                    if (registered != null)
                    {
                        registered.DisplayName = row.DisplayName;
                        registered.MenuCaption = row.MenuCaption;
                        registered.Mnemonic = row.Mnemonic;
                        registered.Icon = row.Icon ?? registered.Icon;
                        registered.IsDefault = row.IsDefault;
                        registered.IsSubMenu = row.IsSubMenu;
                        registered.SiblingLabels = row.SiblingLabels;
                        continue;
                    }
                    if (seen.Add(id))
                    {
                        var hidden = row.Copy();
                        hidden.CanToggle = gateway.Read(true, WindowsRegistryGateway.Blocked, id) == null;
                        doc.SuppressedItems.Add(hidden);
                    }
                }
            }
        }

        private LiveMenuItem MakeRow(ProbeItem item, MenuEntry entry, string modern, string classic, ClsidResolver resolver)
        {
            string id = modern ?? classic ?? (entry != null && entry.IsCom ? entry.Com.Id : null);
            var row = new LiveMenuItem { IsSeparator = item.IsSeparator,
                IsSubMenu = item.IsSubMenu, RegistryEntry = entry, TargetClsid = id };
            row.SetCaption(item.DisplayName, item.Mnemonic, item.RawText);
            row.IsDefault = item.IsDefault;
            row.Icon = MenuIconExtractor.Decode(item.IconPng);
            if (row.Icon == null && entry != null && !IsSystemItem(item) && !Equal(item.Verb, "open") &&
                !HotkeyMatrixBuilder.IsSystemVerb(WindowsRegistryGateway.RegistryLeaf(entry.Path)) && !Equal(WindowsRegistryGateway.RegistryLeaf(entry.Path), "open"))
                row.Icon = icons.FromRegistration(entry);
            if (id != null)
            {
                ComRegistration com = resolver.Resolve(id);
                row.ServerPath = (com.Implementation ?? com.Server).Path;
                row.Kind = modern == null ? LiveMenuKind.ClassicComHandler : LiveMenuKind.Win11ModernExtension;
                row.CanToggle = gateway.Read(true, WindowsRegistryGateway.Blocked, id) == null;
                row.VendorDisplay = com.VendorName + (modern == null ? " · COM 扩展" : " · Win11 现代扩展");
                row.SiblingLabels = new[] { row.DisplayName };
            }
            else if (entry != null)
            {
                row.Kind = entry.BuiltInAction ? LiveMenuKind.RightLoomAction : LiveMenuKind.StaticCommand;
                row.VendorDisplay = entry.BuiltInAction ? "右枢 · 内置动作" : Vendor(entry.Vendor) + " · 静态命令";
                row.CanToggle = entry.CanToggle;
                row.CanShift = !entry.Programmatic && !entry.MachineShift;
                row.CanEditKey = !entry.Programmatic;
            }
            else
            {
                row.Kind = LiveMenuKind.SystemBuiltin;
                row.VendorDisplay = item.IsSeparator ? "" : (IsSystemItem(item) || Equal(item.Verb,"open")) ? "Windows 内置" : "来源未确认";
            }
            return row;
        }

        internal static bool IsSystemItem(ProbeItem item)
        {
            return HotkeyMatrixBuilder.IsSystemVerb(item.Verb) || Equal(item.Verb,"extract") || Equal(item.Verb,"openas") ||
                Equal(item.Verb,"Windows.Share") || Equal(item.Verb,"Windows.ModernShare") ||
                Equal(item.Verb,"PreviousVersions") || Equal(item.Verb,"sendto") ||
                (item.IsSubMenu && (Equal(item.DisplayName,"发送到") || Equal(item.DisplayName,"Send to")));
        }

        private bool Blocked(string id)
        {
            return gateway.Read(false, WindowsRegistryGateway.Blocked, id) != null ||
                gateway.Read(true, WindowsRegistryGateway.Blocked, id) != null;
        }

        private static string Vendor(VendorInfo vendor)
        {
            if (vendor != null)
            {
                if (vendor.Microsoft)
                    return "Microsoft";
                if (!String.IsNullOrWhiteSpace(vendor.Company))
                    return vendor.Company;
                if (!String.IsNullOrWhiteSpace(vendor.Product))
                    return vendor.Product;
            }
            return "来源未确认";
        }

        private static string NormalizeId(string value)
        {
            Guid id;
            return Guid.TryParseExact(value, "B", out id) ? id.ToString("B").ToUpperInvariant() : null;
        }

        private static bool Equal(string a, string b)
        {
            return String.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        private static MenuEntry Unique(IEnumerable<MenuEntry> entries)
        {
            MenuEntry[] candidates = entries.Take(2).ToArray();
            return candidates.Length == 1 ? candidates[0] : null;
        }
    }
}
