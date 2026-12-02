using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace RightLoom
{
    internal sealed class LiveWorkbenchView : DockPanel
    {
        internal static readonly string[] Presets = { "txt", "png", "zip", "pdf", "folder", "dir-bg", "drive" };
        private static readonly string[] Names = { "文本 .txt", "图片 .png", "压缩包 .zip", "PDF .pdf", "文件夹", "空白处", "驱动器" };
        private readonly Action<ProbeTarget> load;
        private readonly Action<MenuScene,char> bind;
        private readonly Action clearSearch;
        private readonly Segments types, tabs;
        private readonly Button custom;
        private readonly TextBlock fileName = Look.Text("",13,"Accent");
        private readonly TextBlock title = StudioControls.Heading("",23);
        private readonly TextBlock total = Look.Text("",12,"Quiet");
        private readonly TextBlock fallback = Look.Text("",12,"Quiet");
        private readonly TextBlock empty = Look.Text("",14,"Quiet");
        private readonly Grid body = new Grid();
        private readonly FrameworkElement advanced;
        private readonly ListBox list = new ListBox();
        private readonly LiveInspector inspector;
        private readonly Dictionary<LiveMenuItem,LiveMenuRow> rows = new Dictionary<LiveMenuItem,LiveMenuRow>();
        private readonly Action<LiveMenuItem,string,char> act;
        private LiveMenuDocument document = new LiveMenuDocument();
        private LiveMenuItem selected;
        private bool updating;
        private bool indexBusy, probeBusy;
        private int tab;
        private char pendingKey;
        private string query = "";
        private string message = "";
        internal ProbeTarget Target { get; private set; }

        internal LiveWorkbenchView(FrameworkElement advanced, Action<ProbeTarget> load, Action<MenuScene,char> bind,
            Action<LiveMenuItem,string,char> act, Action<Action> execute, Action clearSearch)
        {
            this.clearSearch = clearSearch;
            this.advanced = advanced;
            this.load = load;
            this.bind = bind;
            this.act = act;
            Margin = new Thickness(20,14,20,12);
            var probe = new DockPanel();
            var choose = Look.ButtonFor("+ 选择/拖入文件", () => execute(delegate
            {
                var dialog = new OpenFileDialog { Title = "选择要查看右键菜单的文件", CheckFileExists = true };
                if (dialog.ShowDialog(Window.GetWindow(this)) == true)
                    OpenPath(dialog.FileName);
            }));
            DockPanel.SetDock(choose,Dock.Right);
            probe.Children.Add(choose);
            types = new Segments(Names, i => OpenPreset(i));
            probe.Children.Add(types);
            StudioControls.Top(this,probe);
            custom = Look.ButtonFor("", () => OpenPreset(0));
            custom.HorizontalAlignment = HorizontalAlignment.Left;
            custom.SetResourceReference(Control.BackgroundProperty,"Selected");
            var chip = new StackPanel { Orientation = Orientation.Horizontal };
            fileName.TextWrapping = TextWrapping.NoWrap;
            fileName.TextTrimming = TextTrimming.CharacterEllipsis;
            fileName.MaxWidth = 350;
            chip.Children.Add(fileName);
            chip.Children.Add(Look.Text("   ×",14,"Accent"));
            custom.Content = chip;
            custom.MaxWidth = 420;
            StudioControls.Top(this,custom);
            var heading = new DockPanel { Margin = new Thickness(0,16,0,9) };
            total.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(total,Dock.Right);
            heading.Children.Add(total);
            title.TextWrapping = TextWrapping.NoWrap;
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            heading.Children.Add(title);
            StudioControls.Top(this,heading);
            fallback.Visibility = Visibility.Collapsed;
            fallback.Margin = new Thickness(0,0,0,8);
            StudioControls.Top(this,fallback);
            tabs = new Segments(new[] { "真实菜单", "已收起 (0)", "高级注册表" }, Mode);
            tabs.Margin = new Thickness(0,0,0,12);
            StudioControls.Top(this,tabs);
            var host = new Grid();
            Children.Add(host);
            host.Children.Add(body);
            host.Children.Add(advanced);
            body.ColumnDefinitions.Add(new ColumnDefinition());
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(350) });
            list.BorderThickness = new Thickness(0);
            list.Background = Brushes.Transparent;
            list.Tag = LiveMenuRow.Header();
            list.SetResourceReference(Control.TemplateProperty, "MenuCanvasList");
            list.SetResourceReference(Control.ForegroundProperty,"Ink");
            ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
            ScrollViewer.SetCanContentScroll(list,false);
            list.SelectionChanged += delegate
            {
                var row = list.SelectedItem as LiveMenuRow;
                if (!updating && row != null && !row.Item.IsSeparator)
                {
                    selected = row.Item;
                    Inspect();
                }
            };
            var stage = new Grid();
            stage.Children.Add(list);
            empty.Margin = new Thickness(12,40,12,12);
            empty.IsHitTestVisible = false;
            stage.Children.Add(empty);
            body.Children.Add(Look.ElevatedCard(stage,8));
            inspector = new LiveInspector(Pick,Select,act);
            Grid.SetColumn(inspector,1);
            body.Children.Add(inspector);
            SetTarget(ProbeTarget.Preset("txt"),0,false);
        }

        internal void OpenPreset(int i)
        {
            SetTarget(ProbeTarget.Preset(Presets[i]),i,true);
        }

        internal void OpenPath(string path)
        {
            SetTarget(ProbeTarget.FromPath(path),-1,true);
        }

        internal void OpenKey(MenuScene scene, char key)
        {
            if (Target.Scene == scene && document.HotkeySlots[key-'A'].Owners.Count > 0)
            {
                Mode(0);
                Select(document.HotkeySlots[key-'A'].Owners[0]);
                return;
            }
            int preset = Array.FindIndex(Presets,p => ProbeTarget.Preset(p).Scene == scene);
            SetTarget(ProbeTarget.ForScene(scene),preset,false);
            pendingKey = key;
            load(Target);
        }

        private void SetTarget(ProbeTarget target, int preset, bool read)
        {
            Target = target;
            pendingKey = '\0';
            types.Select(preset);
            string label = target.CustomPath == null ? (preset >= 0 ? Names[preset] : SceneMap.Describe(target.Scene)) :
                Path.GetFileName(target.CustomPath.TrimEnd('\\'));
            if (String.IsNullOrEmpty(label))
                label = target.CustomPath;
            title.Text = "右键「" + label + "」的真实菜单";
            fileName.Text = label;
            title.ToolTip = target.CustomPath;
            custom.ToolTip = target.CustomPath + " · 退出自选文件";
            custom.Visibility = target.CustomPath == null ? Visibility.Collapsed : Visibility.Visible;
            SetMode(0);
            if (read)
                load(Target);
        }

        internal void Mode(int value)
        {
            SetMode(value);
            if (tab != 2)
                Sync();
        }

        private void SetMode(int value)
        {
            if (tab != value && value != 2 && !(value == 1 ? document.SuppressedItems : document.VisibleItems).Contains(selected))
                selected = null;
            tab = value;
            tabs.Select(tab);
            body.Visibility = tab == 2 ? Visibility.Collapsed : Visibility.Visible;
            advanced.Visibility = tab == 2 ? Visibility.Visible : Visibility.Collapsed;
        }

        internal void Search(string text)
        {
            query = text.Trim();
            if (tab != 2)
                Sync();
        }

        internal void Busy(bool loading)
        {
            probeBusy = loading;
            body.IsEnabled = !indexBusy && !probeBusy;
        }

        internal void IndexBusy(bool loading)
        {
            indexBusy = loading;
            advanced.IsEnabled = !loading;
            body.IsEnabled = !indexBusy && !probeBusy;
        }

        private static string Identity(LiveMenuItem item)
        {
            if (item.IsSeparator)
                return "separator";
            if (item.TargetClsid == null && item.RegistryEntry != null)
                return item.RegistryEntry.Path;
            return item.Kind + "|" + item.TargetClsid + "|" + item.DisplayName;
        }

        internal void Present(LiveMenuDocument doc, string notice, bool preserve = false)
        {
            var cached = rows.Values.GroupBy(r => Identity(r.Item)).ToDictionary(g => g.Key,g => new Queue<LiveMenuRow>(g));
            var previous = selected;
            rows.Clear();
            selected = null;
            document = doc;
            fallback.Text = doc.Notice;
            fallback.ToolTip = doc.ProbeError;
            fallback.Visibility = String.IsNullOrEmpty(doc.Notice) ? Visibility.Collapsed : Visibility.Visible;
            message = notice;
            if (preserve)
            {
                foreach (var item in doc.VisibleItems.Concat(doc.SuppressedItems))
                {
                    Queue<LiveMenuRow> queue;
                    if (!cached.TryGetValue(Identity(item),out queue) || queue.Count == 0)
                        continue;
                    var row = queue.Dequeue();
                    if (row.Item == previous)
                        selected = item;
                    row.Item = item;
                    rows.Add(item,row);
                }
            }
            Sync();
            if (pendingKey != '\0' && doc.HotkeySlots[pendingKey-'A'].Owners.Count > 0)
            {
                Select(doc.HotkeySlots[pendingKey-'A'].Owners[0]);
                pendingKey = '\0';
            }
        }

        internal void Sync()
        {
            updating = true;
            try
            {
                var source = tab == 1 ? document.SuppressedItems : document.VisibleItems;
                var desired = MenuSequence.Clean(source.Where(Matches), r => r.IsSeparator, r => r.DisplayName);
                var wanted = new HashSet<LiveMenuItem>(desired);
                foreach (LiveMenuRow old in list.Items.Cast<LiveMenuRow>().Where(r => !wanted.Contains(r.Item)).ToArray())
                    list.Items.Remove(old);
                for (int i = 0; i < desired.Count; i++)
                {
                    LiveMenuItem item = desired[i];
                    LiveMenuRow row;
                    if (!rows.TryGetValue(item,out row))
                    {
                        row = new LiveMenuRow(item, r => act(r,"toggle",' '), r =>
                        {
                            Select(r);
                            if (r.CanEditKey)
                                act(r,"caption",' ');
                        });
                        rows.Add(item,row);
                    }
                    if (i >= list.Items.Count || list.Items[i] != row)
                    {
                        list.Items.Remove(row);
                        list.Items.Insert(i,row);
                    }
                    HotkeyState state = String.IsNullOrEmpty(item.Mnemonic) ? HotkeyState.Free :
                        document.HotkeySlots[item.Mnemonic[0]-'A'].State;
                    row.Update(tab != 1,state);
                }
                if (selected != null && selected.TargetClsid != null && !document.VisibleItems.Contains(selected) && !document.SuppressedItems.Contains(selected))
                    selected = document.SuppressedItems.FirstOrDefault(r => r.TargetClsid == selected.TargetClsid);
                if (selected == null || !Matches(selected) || (!document.VisibleItems.Contains(selected) && !document.SuppressedItems.Contains(selected)))
                    selected = desired.FirstOrDefault(r => !r.IsSeparator);
                list.SelectedItem = selected != null && wanted.Contains(selected) ? rows[selected] : null;
                empty.Text = String.IsNullOrEmpty(message) ? (tab == 1 ? "没有已收起的菜单项" : "没有符合条件的菜单项") : message;
                empty.Visibility = desired.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                tabs.Label(1,"已收起 (" + document.SuppressedItems.Count + ")");
                total.Text = !String.IsNullOrEmpty(message) ? "" : document.VisibleItems.Count(r => !r.IsSeparator) + " 项   ·   " +
                    document.HotkeySlots.Count(s => s.State == HotkeyState.Conflict) + " 处撞键";
            }
            finally { updating = false; }
            Inspect();
        }

        private bool Matches(LiveMenuItem item)
        {
            return query.Length == 0 || (!item.IsSeparator && new[] { item.DisplayName,item.VendorDisplay,item.TargetClsid }
                .Any(s => s != null && s.IndexOf(query,StringComparison.CurrentCultureIgnoreCase) >= 0));
        }

        private void Inspect()
        {
            inspector.Update(document,selected,document.SuppressedItems.Contains(selected),String.IsNullOrEmpty(message));
        }

        private void Pick(char key)
        {
            var owners = document.HotkeySlots[key-'A'].Owners;
            if (owners.Count == 0)
                bind(Target.Scene,key);
            else
            {
                Mode(0);
                Select(owners[(owners.IndexOf(selected)+1) % owners.Count]);
            }
        }

        internal void Select(LiveMenuItem item)
        {
            if (item != null && !Matches(item))
                clearSearch();
            LiveMenuRow row;
            if (item == null || !rows.TryGetValue(item,out row) || !list.Items.Contains(row))
                return;
            selected = item;
            list.SelectedItem = row;
            list.ScrollIntoView(row);
            Inspect();
        }
    }
}
