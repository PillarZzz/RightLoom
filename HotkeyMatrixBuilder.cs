using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace RightLoom
{
    internal enum HotkeyState { Free, Unique, Conflict }
    internal enum HotkeySource { RightLoomAction, RegistryStatic, ThirdPartyCom, SystemBuiltin, Unidentified }

    internal sealed class HotkeyOwner
    {
        internal MenuEntry Entry;
        internal HotkeySource Source;
        internal ProbeItem Item;
        internal string OriginalCaption;

        private bool Edited
        {
            get { return Entry != null && OriginalCaption != Entry.Caption; }
        }
        internal string Title
        {
            get { return Item == null || Edited ? Entry.Title : Item.DisplayName; }
        }
        internal string Key
        {
            get { return Item == null || Edited ? MnemonicParser.Extract(Entry.Caption).ToString() : Item.Mnemonic; }
        }
        internal string Label
        {
            get
            {
                switch (Source)
                {
                    case HotkeySource.SystemBuiltin: return "系统保留键";
                    case HotkeySource.RegistryStatic: return "静态菜单";
                    case HotkeySource.RightLoomAction: return "右枢动作";
                    default: return Entry == null ? "来源未确认 · 只读" : "COM 扩展";
                }
            }
        }
    }

    internal sealed class HotkeySlot
    {
        internal readonly char Key;
        internal readonly List<HotkeyOwner> Owners = new List<HotkeyOwner>();
        internal HotkeyState State
        {
            get { return Owners.Count == 0 ? HotkeyState.Free : Owners.Count == 1 ? HotkeyState.Unique : HotkeyState.Conflict; }
        }
        internal HotkeySlot(char key)
        {
            Key = key;
        }
    }

    internal sealed class HotkeyMatrixBuilder
    {
        private static readonly HashSet<string> SystemVerbs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "cut", "copy", "paste", "delete", "rename", "properties", "link", "pastelink", "copyaspath", "refresh"
        };
        private readonly List<HotkeyOwner> owners = new List<HotkeyOwner>();

        internal static bool IsSystemVerb(string verb)
        {
            return SystemVerbs.Contains(verb);
        }

        internal HotkeyMatrixBuilder(MenuScene scene, ProbeOutcome probe, MenuIndex index)
        {
            var entries = index.Entries.Where(e => (e.Scenes & scene) != 0 && e.Active).ToList();
            if (!probe.Live)
            {
                foreach (MenuEntry entry in entries.Where(e => !e.IsCom))
                    Add(entry, null);
                return;
            }
            // Reserve verb matches first so an earlier title-only row cannot steal one.
            var reserved = new Dictionary<ProbeItem, MenuEntry>();
            var items = probe.Result.Items.Where(i => !i.IsSeparator).ToList();
            foreach (ProbeItem item in items)
            {
                if (item.IsModernCommand || String.IsNullOrEmpty(item.Verb) || SystemVerbs.Contains(item.Verb))
                    continue;
                MenuEntry entry = Only(entries.Where(e => String.Equals(WindowsRegistryGateway.RegistryLeaf(e.Path), item.Verb,
                    StringComparison.OrdinalIgnoreCase)));
                if (entry != null)
                    reserved.Add(item, entry);
            }
            var attributed = (probe.Result.Attributions ?? new List<ProbeAttribution>()).Where(a => a != null && a.Labels != null)
                .SelectMany(a => a.Labels.Select(label => new { Label = label, a.Clsid }))
                .ToLookup(a => a.Label, a => a.Clsid, StringComparer.CurrentCultureIgnoreCase);
            var unmatchedTitles = items.Where(i => !i.IsModernCommand && !reserved.ContainsKey(i) && !SystemVerbs.Contains(i.Verb))
                .ToLookup(i => Normalize(i.DisplayName));
            foreach (ProbeItem item in items)
            {
                MenuEntry entry;
                if (!reserved.TryGetValue(item, out entry) && !item.IsModernCommand && !SystemVerbs.Contains(item.Verb))
                {
                    string title = Normalize(item.DisplayName);
                    if (title.Length != 0 && unmatchedTitles[title].Count() == 1)
                    {
                        string[] ids = attributed[item.DisplayName].Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                        if (ids.Length == 1)
                            entry = entries.FirstOrDefault(e => e.IsCom && String.Equals(e.Com.Id, ids[0], StringComparison.OrdinalIgnoreCase));
                        else if (ids.Length == 0)
                            entry = Only(entries.Where(e => !reserved.ContainsValue(e) && Normalize(e.Title) == title));
                    }
                }
                Add(entry, item);
            }
        }

        private static MenuEntry Only(IEnumerable<MenuEntry> matches)
        {
            MenuEntry[] found = matches.Take(2).ToArray();
            return found.Length == 1 ? found[0] : null;
        }

        private static string Normalize(string title)
        {
            return String.Concat((title ?? "").Normalize(NormalizationForm.FormKC).Trim().TrimEnd('.').Where(c =>
                !Char.IsWhiteSpace(c))).ToUpperInvariant();
        }

        private void Add(MenuEntry entry, ProbeItem item)
        {
            HotkeySource source;
            if (entry == null)
                source = SystemVerbs.Contains(item.Verb) ? HotkeySource.SystemBuiltin : HotkeySource.Unidentified;
            else if (entry.IsCom)
                source = entry.Vendor != null && entry.Vendor.Microsoft ? HotkeySource.SystemBuiltin : HotkeySource.ThirdPartyCom;
            else
                source = entry.BuiltInAction ? HotkeySource.RightLoomAction : HotkeySource.RegistryStatic;
            owners.Add(new HotkeyOwner { Entry = entry, Item = item, Source = source,
                OriginalCaption = entry == null ? null : entry.Caption });
        }

        internal HotkeySlot[] Build()
        {
            var slots = Enumerable.Range('A', 26).Select(k => new HotkeySlot((char)k)).ToArray();
            foreach (HotkeyOwner owner in owners)
            {
                if (owner.Entry != null && !owner.Entry.Active)
                    continue;
                string key = owner.Key;
                if (key != null && key.Length == 1 && key[0] >= 'A' && key[0] <= 'Z')
                    slots[key[0] - 'A'].Owners.Add(owner);
            }
            return slots;
        }
    }
}
