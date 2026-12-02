using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Threading.Tasks;
using System.Windows;

namespace RightLoom
{
    internal sealed class LiveWorkspace
    {
        internal readonly LiveWorkbenchView View;
        private readonly Func<ProbeTarget,Task<LiveMenuDocument>> read;
        private readonly OverrideEngine engine;
        private readonly Func<MenuEntry,string> edit;
        private readonly Action<MenuEntry,string> caption;
        private readonly Action<LiveMenuItem,bool> changed;
        private readonly Action restart;
        private sealed class CachedTarget
        {
            internal readonly LiveMenuDocument Document;
            private readonly List<LiveMenuItem> Order;
            private readonly Dictionary<LiveMenuItem,List<LiveMenuItem>> Groups =
                new Dictionary<LiveMenuItem,List<LiveMenuItem>>();

            internal CachedTarget(LiveMenuDocument document)
            {
                Document = document;
                Order = document.VisibleItems.ToList();
            }

            internal bool Apply(MenuEntry entry, string clsid, bool hidden, bool rename, LiveMenuItem origin, out bool affected)
            {
                var doc = Document;
                var matches = doc.VisibleItems.Concat(doc.SuppressedItems).Where(row =>
                    (clsid != null && String.Equals(clsid,row.TargetClsid,StringComparison.OrdinalIgnoreCase)) ||
                    (entry != null && row.RegistryEntry != null &&
                     String.Equals(entry.Path,row.RegistryEntry.Path,StringComparison.OrdinalIgnoreCase))).ToList();
                affected = matches.Count > 0;
                if (!affected)
                    return true;
                foreach (var row in matches)
                {
                    if (entry != null && row.RegistryEntry != null &&
                        String.Equals(entry.Path,row.RegistryEntry.Path,StringComparison.OrdinalIgnoreCase))
                        row.RegistryEntry = entry;
                    else if (clsid != null && row.RegistryEntry != null && row.RegistryEntry.IsCom)
                        row.RegistryEntry.UserBlocked = hidden;
                    if (rename && row.TargetClsid == null)
                    {
                        row.DisplayName = entry.Title;
                        char? key = MnemonicParser.Extract(entry.Caption);
                        row.Mnemonic = key >= 'A' && key <= 'Z' ? key.ToString() : "";
                    }
                }
                var visible = matches.Where(doc.VisibleItems.Contains).ToList();
                if (hidden && visible.Count > 0)
                {
                    var representative = visible.Contains(origin) ? origin : visible[0];
                    Groups[representative] = visible;
                    foreach (var row in visible)
                        doc.VisibleItems.Remove(row);
                    doc.SuppressedItems.Add(representative);
                }
                else if (!hidden && !rename)
                {
                    foreach (var row in matches.Where(doc.SuppressedItems.Contains))
                    {
                        List<LiveMenuItem> group;
                        if (!Groups.TryGetValue(row,out group))
                        {
                            // Only a fresh Shell probe knows the original labels and positions.
                            return false;
                        }
                        doc.SuppressedItems.Remove(row);
                        var shown = new HashSet<LiveMenuItem>(doc.VisibleItems);
                        shown.UnionWith(group);
                        doc.VisibleItems.Clear();
                        doc.VisibleItems.AddRange(Order.Where(shown.Contains));
                        Groups.Remove(row);
                    }
                }
                doc.UpdateSlots();
                return true;
            }
        }

        private readonly Dictionary<string,CachedTarget> cache =
            new Dictionary<string,CachedTarget>(StringComparer.OrdinalIgnoreCase);
        private CachedTarget current;
        private string currentKey;
        private int version;
        private bool loading;

        internal LiveWorkspace(FrameworkElement advanced, Func<ProbeTarget,Task<LiveMenuDocument>> read,
            OverrideEngine engine, Func<MenuEntry,string> edit, Action<MenuEntry,string> caption,
            Action<LiveMenuItem,bool> changed, Action restart, Action<MenuScene,char> bind, Action<Action> execute, Action clearSearch)
        {
            this.read = read;
            this.engine = engine;
            this.edit = edit;
            this.caption = caption;
            this.changed = changed;
            this.restart = restart;
            View = new LiveWorkbenchView(advanced,t => Load(t),bind,(r,a,k) => execute(() => Act(r,a,k)),execute,clearSearch);
        }

        internal void Cancel()
        {
            ++version;
        }

        internal void InvalidateAll()
        {
            Cancel();
            cache.Clear();
            current = null;
            loading = false;
            View.Busy(false);
        }

        private static string TargetKey(ProbeTarget target)
        {
            return target.CustomPath == null ? "preset:" + target.Scene + target.Extension :
                "path:" + Path.GetFullPath(target.CustomPath).TrimEnd(Path.DirectorySeparatorChar);
        }

        internal async void Load(ProbeTarget target, bool force = false)
        {
            int request = ++version;
            string key = TargetKey(target);
            bool preserve = String.Equals(currentKey,key,StringComparison.OrdinalIgnoreCase);
            currentKey = key;
            if (!force && cache.TryGetValue(key,out current))
            {
                loading = false;
                View.Busy(false);
                View.Present(current.Document,"",preserve);
                return;
            }
            cache.Remove(key);
            current = null;
            loading = true;
            if (!preserve)
                View.Present(new LiveMenuDocument(),"正在读取右键菜单…");
            View.Busy(true);
            try
            {
                var next = await read(target);
                if (request != version)
                    return;
                if (next == null)
                    throw new InvalidDataException("未收到菜单数据。");
                current = new CachedTarget(next);
                View.Present(next,"",preserve);
                cache[key] = current;
            }
            catch (Exception error)
            {
                if (request == version)
                    View.Present(new LiveMenuDocument(),"无法读取此目标的右键菜单。可刷新重试，或查看高级注册表。\n" + error.Message);
            }
            finally
            {
                if (request == version)
                {
                    loading = false;
                    View.Busy(false);
                }
            }
        }

        private void Act(LiveMenuItem item, string action, char key)
        {
            if (current == null)
                return;
            var document = current.Document;
            bool hidden = document.SuppressedItems.Contains(item);
            if (!hidden && !document.VisibleItems.Contains(item))
                return;
            MenuEntry entry = item.RegistryEntry;
            if (action == "caption" || action == "key")
            {
                if (!item.CanEditKey)
                    return;
                string text = action == "caption" ? edit(entry) : MnemonicParser.Rewrite(entry.Caption,key);
                if (text == null)
                    return;
                caption(entry,text);
            }
            else
            {
                if (hidden && action == "toggle" && item.CanToggle)
                {
                    if (engine.RestoreMenuItem(item))
                        restart();
                }
                else if (action == "shift" && item.CanShift)
                    engine.SetStaticShiftOnly(entry,true);
                else if (action == "toggle" && item.TargetClsid != null && item.CanToggle)
                {
                    engine.SetClsidBlocked(item.TargetClsid,item.DisplayName,!hidden);
                    if (entry != null && entry.IsCom)
                        entry.UserBlocked = !hidden;
                    restart();
                }
                else if (action == "toggle" && item.CanToggle)
                    engine.SetStaticHidden(entry,!hidden);
                else
                    return;
            }
            bool suppressed = item.TargetClsid != null && action == "toggle" ? !hidden :
                entry != null && (entry.Hidden || entry.Shift || entry.Blocked);
            Synchronize(entry,item.TargetClsid,suppressed,action == "caption" || action == "key",item);
            changed(item,suppressed);
        }

        internal void ApplyRegistration(MenuEntry entry, bool captionChanged = false)
        {
            Synchronize(entry,entry.IsCom ? entry.Com.Id : null,entry.Hidden || entry.Shift || entry.Blocked,
                captionChanged,null);
        }

        private void Synchronize(MenuEntry entry, string clsid, bool hidden, bool rename, LiveMenuItem origin)
        {
            bool reload = loading;
            foreach (var pair in cache.ToArray())
            {
                var state = pair.Value;
                bool affected;
                if (!state.Apply(entry,clsid,hidden,rename,origin,out affected))
                {
                    cache.Remove(pair.Key);
                    if (state == current)
                        reload = true;
                }
                else if (affected && state == current && !reload)
                    View.Sync();
            }
            if (reload)
                Load(View.Target,true);
        }
    }
}
