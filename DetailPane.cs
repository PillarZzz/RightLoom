using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace RightLoom
{
    internal enum EntryAction
    {
        Toggle, Shift, Caption, CopyPath
    }

    internal sealed class DetailPane : Border
    {
        private readonly StackPanel content = new StackPanel { Margin = new Thickness(16, 20, 16, 18) };
        private readonly StackPanel details = new StackPanel();
        private readonly TextBlock title = Look.Text("", 21, "Ink");
        private readonly TextBlock state = Look.Text("", 14, "Accent");
        private readonly Button toggle;
        private readonly Button shift;
        private readonly Button edit;
        private readonly FrameworkElement banner;
        private readonly Dictionary<string, TextBlock> values = new Dictionary<string, TextBlock>();
        private DispatcherTimer pending;
        private int version;
        private MenuEntry current;
        private MenuEntry requested;
        private readonly Action<MenuEntry, EntryAction> act;

        internal DetailPane(Action<MenuEntry, EntryAction> act, Action migrate)
        {
            this.act = act;
            BorderThickness = new Thickness(1, 0, 0, 0);
            SetResourceReference(BorderBrushProperty, "Line");
            SetResourceReference(BackgroundProperty, "Surface");
            Child = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            content.Children.Add(Look.Text("详情与操作", 14, "Quiet"));
            title.FontWeight = FontWeights.SemiBold;
            title.Margin = new Thickness(0, 12, 0, 4);
            content.Children.Add(title);
            content.Children.Add(details);
            details.Children.Add(state);
            WrapPanel actions = new WrapPanel { Margin = new Thickness(0, 12, 0, 10) };
            toggle = Command(actions, "", EntryAction.Toggle);
            shift = Command(actions, "", EntryAction.Shift);
            edit = Command(actions, "修改标题与快捷键", EntryAction.Caption);
            Command(actions, "复制注册表路径", EntryAction.CopyPath);
            details.Children.Add(actions);
            foreach (string label in new[] { "来源", "注册表路径", "快捷键", "命令", "委托执行", "CLSID",
                "DLL 路径", "厂商", "产品", "文件描述", "位置", "图标", "子命令", "多选模式", "限制" })
            {
                StackPanel pair = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
                pair.Children.Add(Look.Text(label, 12, "Quiet"));
                TextBlock value = Look.Text("", 14, "Ink");
                pair.Children.Add(value);
                details.Children.Add(pair);
                values.Add(label, value);
            }
            StackPanel legacy = new StackPanel();
            legacy.Children.Add(Look.Text("发现旧版复制路径菜单", 15, "Ink"));
            legacy.Children.Add(Look.Text("升级后支持多选复制。", 13, "Quiet"));
            legacy.Children.Add(Look.ButtonFor("升级复制路径菜单", migrate));
            banner = Look.ElevatedCard(legacy);
            banner.Margin = new Thickness(0, 10, 0, 0);
            banner.Visibility = Visibility.Collapsed;
            content.Children.Insert(1, banner);
            Render(null);
            Unloaded += delegate
            {
                CancelPending();
            };
        }

        private Button Command(Panel panel, string text, EntryAction action)
        {
            Button button = Look.ButtonFor(text, delegate
            {
                if (current != null && current == requested)
                    act(current, action);
            });
            button.Padding = new Thickness(8, 5, 8, 5);
            panel.Children.Add(button);
            return button;
        }

        internal void ShowLegacy(bool available)
        {
            banner.Visibility = available ? Visibility.Visible : Visibility.Collapsed;
        }

        private void CancelPending()
        {
            ++version;
            if (pending != null)
                pending.Stop();
            pending = null;
        }

        internal void SelectEntry(MenuEntry entry)
        {
            CancelPending();
            requested = entry;
            details.IsEnabled = false;
            int selection = version;
            DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
            pending = timer;
            timer.Tick += delegate
            {
                timer.Stop();
                if (selection == version)
                {
                    pending = null;
                    Render(entry);
                }
            };
            timer.Start();
        }

        internal void RefreshEntry(MenuEntry entry)
        {
            if (entry == current && entry == requested && pending == null)
                Render(entry);
        }

        private void Value(string label, string text)
        {
            TextBlock block = values[label];
            block.Text = text ?? "";
            ((StackPanel)block.Parent).Visibility = String.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        }

        private void Render(MenuEntry entry)
        {
            current = entry;
            details.IsEnabled = entry != null;
            details.Visibility = entry == null ? Visibility.Collapsed : Visibility.Visible;
            title.Text = entry == null ? "请选择菜单项" : entry.Title;
            if (entry == null)
                return;
            state.Text = entry.Status + (!entry.IsCom ? "" : entry.Vendor.Missing ? " · 扩展文件缺失" :
                entry.Vendor.InvalidLibrary ? " · 扩展文件无效" : entry.Vendor.Unreadable ? " · 无法读取扩展文件" : "");
            toggle.Content = entry.ToggleLabel;
            toggle.IsEnabled = entry.CanToggle;
            shift.Visibility = edit.Visibility = entry.IsCom ? Visibility.Collapsed : Visibility.Visible;
            shift.Content = entry.Shift ? "移出 Shift" : "移入 Shift";
            shift.IsEnabled = !entry.MachineShift;
            Value("来源", entry.Source + " · " + entry.Origin + " · " + SceneMap.Describe(entry.Scenes));
            Value("注册表路径", entry.RegistryPath + (entry.UserKey && entry.MachineKey ? "\n" + @"HKLM\Software\" + entry.Path : ""));
            Value("快捷键", entry.IsCom ? "由扩展生成" : entry.Badge == "—" ? "未设置" : entry.Badge);
            Value("命令", entry.Command == null ? null : (entry.MachineCommand ? "HKLM\n" : "HKCU\n") + entry.Command);
            Value("委托执行", entry.DelegateExecute);
            Value("CLSID", entry.IsCom ? entry.Com.Id : null);
            Value("DLL 路径", entry.IsCom ? entry.Vendor.Path : null);
            Value("厂商", entry.Vendor == null ? null : entry.Vendor.Company);
            Value("产品", entry.Vendor == null ? null : entry.Vendor.Product);
            Value("文件描述", entry.Vendor == null ? null : entry.Vendor.Description);
            Value("位置", entry.Position);
            Value("图标", entry.Icon);
            Value("子命令", entry.SubCommands == "" ? "级联菜单" : entry.SubCommands);
            Value("多选模式", entry.MultiSelectModel);
            Value("限制", entry.MachineHidden || entry.MachineShift || entry.MachineBlocked ? "计算机级设置仍然生效。" :
                entry.Programmatic ? "此项仅供程序调用。" : null);
        }
    }
}
