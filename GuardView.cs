using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace RightLoom
{
    internal sealed class GuardView : DockPanel
    {
        private static readonly string[] Names = { "新增陌生项", "复活项", "失效残留项" };
        private readonly TextBlock baseline = Look.Text("", 13, "Quiet");
        private readonly TextBlock[] counts = new TextBlock[3];
        private readonly StackPanel list = new StackPanel();
        private readonly TextBlock[] headings = new TextBlock[3];
        private readonly Dictionary<GuardFinding, Border> rows = new Dictionary<GuardFinding, Border>();
        private readonly Button blockAll;
        private readonly Button undoLast;
        private Transaction last;
        private readonly Action<List<GuardFinding>> block;
        private List<GuardFinding> findings = new List<GuardFinding>();

        internal GuardView(Action save, Action inspect, Action<List<GuardFinding>> block, Action<Transaction> undo,
            JunkPanel junk)
        {
            this.block = block;
            Margin = new Thickness(24, 18, 22, 12);
            StackPanel top = new StackPanel();
            var content = new StackPanel();
            Children.Add(new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
            content.Children.Add(StudioControls.Heading("清理与巡检",26));
            var hero = Look.ElevatedCard(junk);
            hero.Margin = new Thickness(0,12,2,18);
            content.Children.Add(hero);
            content.Children.Add(top);
            DockPanel heading = new DockPanel();
            TextBlock title = Look.Text("快照防复活巡检", 20, "Ink");
            title.FontWeight = FontWeights.SemiBold;
            heading.Children.Add(title);
            top.Children.Add(heading);
            top.Children.Add(baseline);
            UniformGrid cards = new UniformGrid { Columns = 3, Margin = new Thickness(0, 14, 0, 9) };
            for (int i = 0; i < Names.Length; ++i)
            {
                StackPanel body = new StackPanel { Orientation = Orientation.Horizontal };
                body.Children.Add(Look.Text(Names[i], 13, "Quiet"));
                counts[i] = Look.Text("   —", 16, i == 1 ? "Danger" : "Ink");
                body.Children.Add(counts[i]);
                cards.Children.Add(body);
            }
            top.Children.Add(cards);
            var tools = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            tools.Children.Add(Look.ButtonFor("保存当前为基线", save));
            tools.Children.Add(Look.ButtonFor("立即巡检", inspect));
            blockAll = Look.ButtonFor("一键批量拦截异常项", () => block(findings));
            tools.Children.Add(blockAll);
            undoLast = Look.ButtonFor("撤销上次拦截", () => undo(last));
            tools.Children.Add(undoLast);
            top.Children.Add(tools);
            content.Children.Add(list);
        }

        internal static Border Card(UIElement body)
        {
            Border card = Look.Surface(body, "Surface", new Thickness(0));
            card.CornerRadius = new CornerRadius(8);
            card.Padding = new Thickness(14, 9, 14, 9);
            card.Margin = new Thickness(0, 0, 6, 5);
            return card;
        }

        internal void Show(MenuSnapshot saved, MenuIndex index, Transaction lastBlock)
        {
            last = lastBlock;
            undoLast.IsEnabled = last != null;
            findings = SnapshotGuard.Compare(saved, index);
            baseline.Text = saved == null ? "尚无基线。保存后即可对比新增和复活的菜单项。" :
                "基线保存于 " + DateTimeOffset.Parse(saved.TimestampUtc).LocalDateTime.ToString("yyyy-MM-dd HH:mm") +
                "   ·   " + saved.Items.Count + " 个注册项";
            blockAll.IsEnabled = findings.Any(f => f.CanBlock);
            list.Children.Clear();
            rows.Clear();
            for (int i = 0; i < Names.Length; ++i)
            {
                var group = findings.Where(f => (int)f.Kind == i).ToList();
                counts[i].Text = "   " + group.Count;
                if (group.Count == 0)
                    continue;
                var title = Look.Text(Names[i], 16, "Ink");
                title.Margin = new Thickness(0, 7, 0, 6);
                headings[i] = title;
                list.Children.Add(title);
                foreach (GuardFinding finding in group)
                {
                    Border row = Row(finding);
                    rows.Add(finding, row);
                    list.Children.Add(row);
                }
            }
            if (findings.Count == 0)
                list.Children.Add(Look.Text(saved == null ? "未发现失效扩展。" : "本次巡检未发现异常。", 15, "Quiet"));
        }

        internal void MarkBlocked(IEnumerable<MenuEntry> changed, Transaction lastBlock)
        {
            last = lastBlock;
            undoLast.IsEnabled = last != null;
            var affected = new HashSet<MenuEntry>(changed);
            foreach (GuardFinding finding in findings.Where(f => affected.Contains(f.Entry)).ToList())
            {
                Border old = rows[finding];
                if (finding.Kind == FindingKind.Revived)
                {
                    findings.Remove(finding);
                    list.Children.Remove(old);
                    rows.Remove(finding);
                }
                else
                {
                    Button button = (Button)old.Tag;
                    button.Content = finding.Entry.Status;
                    button.IsEnabled = false;
                }
            }
            for (int i = 0; i < Names.Length; ++i)
            {
                int count = findings.Count(f => (int)f.Kind == i);
                counts[i].Text = "   " + count;
                if (count == 0 && headings[i] != null)
                    headings[i].Visibility = Visibility.Collapsed;
            }
            blockAll.IsEnabled = findings.Any(f => f.CanBlock);
            if (findings.Count == 0)
                list.Children.Add(Look.Text("本次巡检未发现异常。", 15, "Quiet"));
        }

        private Border Row(GuardFinding finding)
        {
            MenuEntry e = finding.Entry;
            var row = new DockPanel();
            var action = Look.ButtonFor(finding.CanBlock ? (e.IsCom ? "屏蔽扩展" : "隐藏菜单") : e.IsCom && e.Com.Id == null ? "无有效标识" : e.Status,
                () => block(new List<GuardFinding> { finding }));
            action.IsEnabled = finding.CanBlock;
            SetDock(action, Dock.Right);
            row.Children.Add(action);
            StackPanel info = new StackPanel();
            info.Children.Add(Look.Text(e.Title, 15, "Ink"));
            string context = SceneMap.Describe(e.Scenes) + "   ·   " + (e.IsCom ? "COM 扩展" : "静态菜单");
            if (finding.Kind == FindingKind.Ghost)
                context += e.Vendor.InvalidLibrary ? "   ·   DLL 格式无效" : "   ·   找不到 DLL";
            info.Children.Add(Look.Text(context, 12, "Quiet"));
            info.ToolTip = e.RegistryPath + (e.IsCom ? "\n" + e.Vendor.Path : "");
            row.Children.Add(info);
            Border card = Card(row);
            card.Tag = action;
            return card;
        }
    }
}
