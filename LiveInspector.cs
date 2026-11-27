using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace RightLoom
{
    internal sealed class LiveInspector : DockPanel
    {
        private readonly Button[] caps = new Button[26];
        private readonly HotkeyState?[] states = new HotkeyState?[26];
        private readonly TextBlock counts = Look.Text("", 12, "Quiet");
        private readonly StackPanel detail = new StackPanel();
        private readonly DispatcherTimer timer;
        private readonly Action<LiveMenuItem, string, char> act;
        private readonly Action<LiveMenuItem> select;
        private LiveMenuDocument document;
        private LiveMenuItem current;
        private bool suppressed;

        internal LiveInspector(Action<char> pick, Action<LiveMenuItem> select, Action<LiveMenuItem,string,char> act)
        {
            this.select = select;
            this.act = act;
            timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
            timer.Tick += delegate { timer.Stop(); Draw(); };
            Margin = new Thickness(18,0,0,0);
            var radar = new StackPanel();
            radar.Children.Add(StudioControls.Heading("A–Z 键位雷达", 19));
            counts.Margin = new Thickness(0,5,0,10);
            radar.Children.Add(counts);
            var keys = new UniformGrid { Columns = 7, HorizontalAlignment = HorizontalAlignment.Left };
            for (int i = 0; i < 26; i++)
            {
                char key = (char)('A' + i);
                Button cap = StudioControls.Cap(key.ToString(), () => pick(key));
                cap.Margin = new Thickness(0,0,5,5);
                cap.Width = 34;
                cap.Height = 30;
                caps[i] = cap;
                keys.Children.Add(cap);
            }
            radar.Children.Add(keys);
            var column = new StackPanel { Margin = new Thickness(1,1,2,3) };
            column.Children.Add(Look.ElevatedCard(radar,16));
            var card = Look.Surface(detail,"Surface",new Thickness(0));
            card.Padding = new Thickness(16,14,16,14);
            card.CornerRadius = new CornerRadius(10);
            card.Margin = new Thickness(0,12,0,0);
            column.Children.Add(card);
            Children.Add(new ScrollViewer { Content = column, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        }

        internal void Update(LiveMenuDocument doc, LiveMenuItem item, bool hidden, bool ready)
        {
            document = doc;
            current = item;
            suppressed = hidden;
            foreach (LiveHotkeySlot slot in doc.HotkeySlots)
            {
                Button cap = caps[slot.Key-'A'];
                cap.IsEnabled = ready;
                int index = slot.Key - 'A';
                if (states[index] != slot.State)
                    StudioControls.ColorKey(cap,slot.State);
                states[index] = slot.State;
                bool focus = item != null && !hidden && item.Mnemonic == slot.Key.ToString();
                cap.FontWeight = focus ? FontWeights.Bold : FontWeights.SemiBold;
                cap.BorderThickness = focus ? new Thickness(2,2,2,3) : new Thickness(1,1,1,2.5);
                cap.ToolTip = slot.Owners.Count == 0 ? "绑定动作到 " + slot.Key :
                    String.Join("、", slot.Owners.Select(r => r.DisplayName));
            }
            counts.Text = "独占 " + doc.HotkeySlots.Count(k => k.State == HotkeyState.Unique) +
                "   ·   冲突 " + doc.HotkeySlots.Count(k => k.State == HotkeyState.Conflict) +
                "   ·   空闲 " + doc.HotkeySlots.Count(k => k.State == HotkeyState.Free);
            if (!ready)
                counts.Text = "等待当前目标的菜单数据";
            // Stop accepting commands from the old selection during the debounce.
            detail.IsEnabled = false;
            timer.Stop();
            timer.Start();
        }

        private void Note(string text, string surface, string ink)
        {
            var box = Look.Surface(Look.Text(text,13,ink),surface,new Thickness(0));
            box.CornerRadius = new CornerRadius(6);
            box.Padding = new Thickness(10,8,10,8);
            box.Margin = new Thickness(0,10,0,2);
            detail.Children.Add(box);
        }

        private void Draw()
        {
            detail.Children.Clear();
            detail.IsEnabled = true;
            detail.Children.Add(Look.Text("选中项",12,"Quiet"));
            LiveMenuItem item = current;
            if (item == null)
            {
                detail.Children.Add(StudioControls.Heading("选择一个菜单项",19));
                return;
            }
            var title = StudioControls.Heading(item.DisplayName,21);
            title.Margin = new Thickness(0,5,0,4);
            detail.Children.Add(title);
            detail.Children.Add(Look.Text(item.VendorDisplay,13,"Quiet"));
            LiveHotkeySlot slot = String.IsNullOrEmpty(item.Mnemonic) ? null : document.HotkeySlots[item.Mnemonic[0]-'A'];
            detail.Children.Add(Look.Text(suppressed ? "已收起" : slot == null ? "未设置快捷键" :
                "快捷键 " + slot.Key + (slot.State == HotkeyState.Conflict ? " · 冲突" : " · 独占"),13,
                slot != null && slot.State == HotkeyState.Conflict ? "Danger" : "Quiet"));
            if (item.SiblingLabels.Length > 1)
                Note("同属「" + LiveMenuRow.Vendor(item) + "」扩展（共 " + item.SiblingLabels.Length + " 项）：" +
                    String.Join("、",item.SiblingLabels) + "。关闭开关将一并隐藏。","Selected","Ink");
            var commands = new WrapPanel { Margin = new Thickness(0,8,0,6) };
            if (!suppressed && slot != null && slot.State == HotkeyState.Conflict)
            {
                Note(slot.Key + " 键由 " + String.Join("、",slot.Owners.Select(r => r.DisplayName)) + " 共用。","ConflictSurface","Danger");
                foreach (LiveMenuItem owner in slot.Owners.Where(r => r != item))
                    commands.Children.Add(Look.ButtonFor("查看「" + owner.DisplayName + "」", () => select(owner)));
                var free = document.HotkeySlots.FirstOrDefault(k => k.State == HotkeyState.Free);
                if (item.CanEditKey && free != null)
                    commands.Children.Add(Look.ButtonFor("改为 " + free.Key, () => act(item,"key",free.Key)));
            }
            if (item.CanEditKey)
                commands.Children.Add(Look.ButtonFor("修改标题与快捷键", () => act(item,"caption",' ')));
            if (item.CanShift && !suppressed)
                commands.Children.Add(Look.ButtonFor("移入 Shift 菜单", () => act(item,"shift",' ')));
            if (item.CanToggle)
                commands.Children.Add(Look.ButtonFor(suppressed ? "恢复显示" : item.TargetClsid != null ? "屏蔽扩展" : "隐藏",
                    () => act(item,"toggle",' ')));
            foreach (Button button in commands.Children)
                button.Padding = new Thickness(8,5,8,5);
            detail.Children.Add(commands);
            var technical = new StackPanel();
            MenuEntry e = item.RegistryEntry;
            Add(technical,"注册表",e == null ? null : e.RegistryPath);
            Add(technical,"CLSID",item.TargetClsid);
            Add(technical,"DLL",item.ServerPath);
            Add(technical,"命令",e == null ? null : e.Command);
            if (technical.Children.Count > 0)
            {
                var more = new Expander { Header = "技术详情", Content = technical, FontSize = 12 };
                more.SetResourceReference(Control.ForegroundProperty,"Quiet");
                detail.Children.Add(more);
            }
        }

        private static void Add(StackPanel panel, string label, string value)
        {
            if (!String.IsNullOrWhiteSpace(value))
                panel.Children.Add(Look.Text(label + "  " + value,12,"Quiet"));
        }
    }
}
