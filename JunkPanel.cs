using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace RightLoom
{
    internal sealed class JunkPanel : StackPanel
    {
        private readonly SafeJunkCleaner cleaner;
        private readonly TransactionStore store;
        private readonly Action<Transaction,bool> changed;
        private readonly Action<Action> execute;
        private readonly Button clean, undo;
        private readonly TextBlock message = Look.Text("",12,"Quiet");
        private readonly StackPanel list = new StackPanel();
        private readonly Dictionary<SafeJunkItem,FrameworkElement> rows = new Dictionary<SafeJunkItem,FrameworkElement>();
        private Transaction last;
        private int version;
        internal bool Scanning { get; private set; }

        internal JunkPanel(SafeJunkCleaner cleaner, TransactionStore store, Action<Transaction,bool> changed, Action<Action> execute)
        {
            this.cleaner = cleaner;
            this.store = store;
            this.changed = changed;
            this.execute = execute;
            Children.Add(StudioControls.Heading("安全注册表残留",22));
            Children.Add(Look.Text("仅清理目标已不存在或损坏的残留项；系统组件与健康扩展受白名单保护，可随时一键撤销",13,"Quiet"));
            var commands = new WrapPanel { Margin = new Thickness(0,10,0,8) };
            clean = Look.ButtonFor("", () => execute(() => Clean(rows.Keys.ToList())));
            StudioControls.Primary(clean);
            commands.Children.Add(clean);
            commands.Children.Add(Look.ButtonFor("重新扫描",Scan));
            undo = Look.ButtonFor("撤销上次清理", () => execute(Undo));
            commands.Children.Add(undo);
            Children.Add(commands);
            Children.Add(message);
            Children.Add(list);
            Count();
        }

        internal async void Scan()
        {
            int request = ++version;
            Scanning = true;
            message.Visibility = Visibility.Visible;
            message.Text = "正在检查残留项…";
            try
            {
                var found = await Task.Run(() => cleaner.Scan());
                if (request == version)
                    Display(found);
            }
            catch (Exception error)
            {
                if (request == version)
                    message.Text = "扫描未完成 · " + error.Message;
            }
            finally { if (request == version) Scanning = false; }
        }

        private void Display(List<SafeJunkItem> items)
        {
            rows.Clear();
            list.Children.Clear();
            foreach (var item in items)
            {
                var row = new DockPanel { Margin = new Thickness(0,4,0,3) };
                var single = Look.ButtonFor("清理",() => execute(() => Clean(new List<SafeJunkItem> { item })));
                single.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(single,Dock.Right);
                row.Children.Add(single);
                var info = new StackPanel();
                var name = new WrapPanel();
                name.Children.Add(StudioControls.Heading(item.Entry.Title,15));
                string type = item.Kind == SafeJunkKind.OrphanedStaticCommand ? "程序已卸载" :
                    item.Kind == SafeJunkKind.DanglingClsidHandler ? "悬挂 CLSID" : item.Entry.Vendor.InvalidLibrary ? "DLL 损坏" : "DLL 缺失";
                var badge = Look.Surface(Look.Text(type,11,"Amber"),"AmberSurface",new Thickness(0));
                badge.Padding = new Thickness(6,1,6,1);
                badge.Margin = new Thickness(9,0,0,0);
                badge.CornerRadius = new CornerRadius(4);
                name.Children.Add(badge);
                info.Children.Add(name);
                info.Children.Add(Look.Text(item.Reason,12,"Quiet"));
                row.Children.Add(info);
                rows.Add(item,row);
                list.Children.Add(row);
            }
            Count();
        }

        private void Count()
        {
            last = store.History().LastOrDefault(t => t.State == "active" &&
                (t.Category == "safe-junk" || (t.Category == null && t.Summary.StartsWith("一键清理安全残留（",StringComparison.Ordinal))));
            undo.IsEnabled = last != null;
            clean.Content = "一键清理安全残留（" + rows.Count + " 项）";
            clean.IsEnabled = rows.Count > 0;
            message.Text = rows.Count == 0 ? "未发现安全残留。" : "";
            message.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void Clean(List<SafeJunkItem> selected)
        {
            ++version;
            Scanning = false;
            string id = cleaner.CleanAll(selected);
            var tx = id == null ? null : store.History().Single(t => t.TransactionId == id);
            // Also retire aliases disabled by the same CLSID and stale evidence rechecked by CleanAll.
            foreach (var item in rows.Keys.Where(i => selected.Contains(i) || (tx != null && i.Entry.IsCom &&
                tx.RegistryOps.Any(op => String.Equals(op.Name,i.Entry.Com.Id,StringComparison.OrdinalIgnoreCase)))).ToList())
            {
                list.Children.Remove(rows[item]);
                rows.Remove(item);
            }
            Count();
            if (tx != null)
                changed(tx,false);
            else
            {
                message.Visibility = Visibility.Visible;
                message.Text = "所选项已发生变化，此次未写入。";
            }
        }

        private void Undo()
        {
            if (last == null || !store.Undo(last.TransactionId))
                return;
            changed(last,true);
        }
    }
}
