using System;
using System.Collections.Generic;
using System.Linq;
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
        private readonly List<LiveMenuItem> order = new List<LiveMenuItem>();
        private readonly Dictionary<LiveMenuItem,List<LiveMenuItem>> groups = new Dictionary<LiveMenuItem,List<LiveMenuItem>>();
        private LiveMenuDocument document = new LiveMenuDocument();
        private int version;
        private ProbeTarget currentTarget;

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
            View = new LiveWorkbenchView(advanced,Load,bind,(r,a,k) => execute(() => Act(r,a,k)),execute,clearSearch);
        }

        internal void Cancel()
        {
            ++version;
        }

        internal async void Load(ProbeTarget target)
        {
            int request = ++version;
            bool preserve = currentTarget == target;
            currentTarget = target;
            View.Busy(true);
            try
            {
                var next = await read(target);
                if (request == version)
                    Present(next,preserve,"");
            }
            catch (Exception error)
            {
                if (request == version)
                {
                    Present(new LiveMenuDocument(),false,"无法读取此目标的右键菜单。可刷新重试，或查看高级注册表。\n" + error.Message);
                }
            }
            finally { if (request == version) View.Busy(false); }
        }

        private void Present(LiveMenuDocument next, bool preserve, string notice)
        {
            document = next;
            order.Clear();
            order.AddRange(next.VisibleItems);
            groups.Clear();
            View.Present(next,notice,preserve);
        }

        private void Act(LiveMenuItem item, string action, char key)
        {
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
                item.DisplayName = entry.Title;
                char? mnemonic = MnemonicParser.Extract(entry.Caption);
                item.Mnemonic = mnemonic >= 'A' && mnemonic <= 'Z' ? mnemonic.ToString() : "";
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
                if (!hidden)
                    Suppress(item);
                else if (entry == null || (!entry.Hidden && !entry.Shift && !entry.Blocked))
                    Restore(item);
            }
            changed(item, item.TargetClsid != null && action == "toggle" ? !hidden : entry != null && (entry.Hidden || entry.Shift || entry.Blocked));
            UpdateSlots();
        }

        private void Suppress(LiveMenuItem item)
        {
            var related = document.VisibleItems.Where(r => Same(r,item)).ToList();
            groups[item] = related;
            foreach (var row in related)
                document.VisibleItems.Remove(row);
            document.SuppressedItems.RemoveAll(r => Same(r,item));
            document.SuppressedItems.Add(item);
        }

        private void Restore(LiveMenuItem item)
        {
            List<LiveMenuItem> related;
            if (!groups.TryGetValue(item,out related))
            {
                // An item hidden before this session has no observed Shell position or labels.
                var target = View.Target;
                View.Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (View.Target == target && document.SuppressedItems.Contains(item))
                        Load(target);
                }));
                return;
            }
            document.SuppressedItems.Remove(item);
            foreach (var row in related)
            {
                int pos = order.TakeWhile(r => r != row).Count(document.VisibleItems.Contains);
                document.VisibleItems.Insert(pos,row);
            }
            groups.Remove(item);
        }

        private static bool Same(LiveMenuItem left, LiveMenuItem right)
        {
            return left == right || (left.TargetClsid != null && String.Equals(left.TargetClsid,right.TargetClsid,StringComparison.OrdinalIgnoreCase)) ||
                (left.RegistryEntry != null && right.RegistryEntry != null &&
                 String.Equals(left.RegistryEntry.Path,right.RegistryEntry.Path,StringComparison.OrdinalIgnoreCase));
        }

        private void UpdateSlots()
        {
            document.UpdateSlots();
            View.Sync();
        }

        internal void ApplyRegistration(MenuEntry entry, bool captionChanged = false)
        {
            var match = document.VisibleItems.Concat(document.SuppressedItems).FirstOrDefault(r =>
                (r.RegistryEntry != null && String.Equals(entry.Path,r.RegistryEntry.Path,StringComparison.OrdinalIgnoreCase)) ||
                (entry.IsCom && entry.Com.Id != null && String.Equals(entry.Com.Id,r.TargetClsid,StringComparison.OrdinalIgnoreCase)));
            if (match == null)
                return;
            match.RegistryEntry = entry;
            bool hidden = entry.Hidden || entry.Shift || entry.Blocked;
            if (hidden && document.VisibleItems.Contains(match))
                Suppress(match);
            else if (!hidden && document.SuppressedItems.Contains(match))
                Restore(match);
            if (captionChanged && !entry.IsCom && match.TargetClsid == null)
            {
                match.DisplayName = entry.Title;
                char? key = MnemonicParser.Extract(entry.Caption);
                match.Mnemonic = key >= 'A' && key <= 'Z' ? key.ToString() : "";
            }
            UpdateSlots();
        }
    }
}
