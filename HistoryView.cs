using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace RightLoom
{
    internal sealed class HistoryView : DockPanel
    {
        private readonly StackPanel list = new StackPanel();
        private readonly TextBlock summary = Look.Text("", 13, "Quiet");
        private readonly Dictionary<string, Border> rows = new Dictionary<string, Border>();
        private readonly TextBlock empty = Look.Text("暂无操作记录。修改菜单后，可以在这里撤销。", 15, "Quiet");
        private readonly Button undoAll;
        private readonly Action<Transaction> undo;
        private List<Transaction> active = new List<Transaction>();

        internal HistoryView(Action<Transaction> undo, Action<List<Transaction>> bulk, Action export, Action import)
        {
            this.undo = undo;
            Margin = new Thickness(24, 18, 22, 12);
            StackPanel top = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
            SetDock(top, Dock.Top);
            Children.Add(top);
            TextBlock title = Look.Text("历史与迁移", 26, "Ink");
            title.FontWeight = FontWeights.SemiBold;
            top.Children.Add(title);
            top.Children.Add(summary);
            WrapPanel actions = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            actions.Children.Add(Look.ButtonFor("导出配置", export));
            actions.Children.Add(Look.ButtonFor("导入配置", import));
            undoAll = Look.ButtonFor("撤销全部操作", () => bulk(active));
            undoAll.SetResourceReference(Control.ForegroundProperty, "Danger");
            actions.Children.Add(undoAll);
            top.Children.Add(actions);
            Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        }

        internal void Show(List<Transaction> history)
        {
            active = history.Where(t => t.State == "active").ToList();
            summary.Text = "共 " + history.Count + " 笔记录   ·   " + active.Count + " 笔生效中";
            undoAll.IsEnabled = active.Count > 0;
            var ids = new HashSet<string>(history.Select(t => t.TransactionId));
            foreach (string id in rows.Keys.Where(id => !ids.Contains(id)).ToList())
            {
                list.Children.Remove(rows[id]);
                rows.Remove(id);
            }
            list.Children.Remove(empty);
            if (history.Count == 0)
                list.Children.Add(empty);
            int position = 0;
            foreach (Transaction tx in history.AsEnumerable().Reverse())
            {
                Border card;
                if (rows.TryGetValue(tx.TransactionId, out card) && Object.Equals(card.Tag, tx.State))
                {
                    ++position;
                    continue;
                }
                if (card != null)
                    list.Children.Remove(card);
                card = CreateRow(tx);
                rows[tx.TransactionId] = card;
                list.Children.Insert(position++, card);
            }
        }

        private Border CreateRow(Transaction tx)
        {
            bool applied = tx.State == "active";
            var row = new DockPanel();
            Button button = Look.ButtonFor(applied ? "撤销此操作" : "已撤销", () => undo(tx));
            button.IsEnabled = applied;
            button.VerticalAlignment = VerticalAlignment.Center;
            SetDock(button, Dock.Right);
            row.Children.Add(button);
            StackPanel info = new StackPanel();
            info.Children.Add(Look.Text(tx.Summary, 16, "Ink"));
            var meta = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            meta.Children.Add(Look.Text(applied ? "●  已生效    " : "○  已撤销    ", 12, applied ? "Accent" : "Quiet"));
            meta.Children.Add(Look.Text(DateTimeOffset.Parse(tx.TimestampUtc).LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss") +
                "    ·    " + tx.RegistryOps.Count + " 项注册表操作", 12, "Quiet"));
            info.Children.Add(meta);
            row.Children.Add(info);
            Border card = GuardView.Card(row);
            card.Tag = tx.State;
            return card;
        }
    }
}
