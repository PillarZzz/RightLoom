using System;
using System.Collections.Generic;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace RightLoom
{
    internal sealed class MainWindow : Window
    {
        private static readonly string[] Titles = { "工作台", "快捷动作", "操作历史" };
        private static readonly string[] Symbols = { "overview", "actions", "history" };
        private readonly Look look;
        private readonly Settings settings;
        private readonly TransactionStore store;
        private readonly LegacyMigration legacy;
        private readonly StackPanel workspace = new StackPanel { Margin = new Thickness(38) };
        private readonly List<Button> links = new List<Button>();
        private int page;

        internal MainWindow(Look look, Settings settings)
        {
            this.look = look;
            this.settings = settings;
            WindowsRegistryGateway gateway = WindowsRegistryGateway.ForSession();
            store = new TransactionStore(gateway, AppPaths.Data);
            store.Recover();
            legacy = new LegacyMigration(gateway, AppPaths.LocalData, Assembly.GetExecutingAssembly().Location);
            Title = App.FullTitle;
            Width = 930;
            Height = 620;
            MinWidth = 640;
            MinHeight = 420;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            look.Frame(this);
            Grid shell = new Grid();
            shell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(208) });
            shell.ColumnDefinitions.Add(new ColumnDefinition());
            shell.Children.Add(Sidebar());
            ScrollViewer scroll = new ScrollViewer { Content = workspace, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            Grid.SetColumn(scroll, 1);
            shell.Children.Add(scroll);
            Content = shell;
            Navigate(0);
            PreviewKeyDown += delegate (object sender, KeyEventArgs e)
            {
                if (e.Key == Key.F5)
                    Execute(delegate
                    {
                        Navigate(page);
                    });
                else if (e.Key == Key.Escape)
                {
                    if (page != 0)
                        Navigate(0);
                    else
                        Close();
                }
                else
                    return;
                e.Handled = true;
            };
        }

        private FrameworkElement Sidebar()
        {
            DockPanel rail = new DockPanel { Margin = new Thickness(16, 30, 16, 18) };
            StackPanel brand = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 0, 0, 34) };
            brand.Children.Add(new Image { Source = (System.Windows.Media.ImageSource)FindResource("AppMark"), Width = 40, Height = 40 });
            StackPanel wordmark = new StackPanel { Margin = new Thickness(10, 0, 0, 0) };
            wordmark.Children.Add(Look.Text(App.DisplayName, 19, "Ink"));
            wordmark.Children.Add(Look.Text(App.EnglishName, 12, "Quiet"));
            brand.Children.Add(wordmark);
            DockPanel.SetDock(brand, Dock.Top);
            rail.Children.Add(brand);
            string[] modes = { "system", "light", "dark" };
            Button theme = new Button();
            Action label = delegate
            {
                theme.Content = "外观 · " + (look.Mode == "system" ? "跟随系统" : look.Mode == "light" ? "浅色" : "深色");
            };
            label();
            theme.Click += delegate
            {
                Execute(delegate
                {
                    settings.Theme = modes[(Array.IndexOf(modes, look.Mode) + 1) % modes.Length];
                    settings.Save();
                    look.Apply(settings.Theme);
                    label();
                });
            };
            DockPanel.SetDock(theme, Dock.Bottom);
            rail.Children.Add(theme);
            StackPanel nav = new StackPanel();
            for (int i = 0; i < Titles.Length; ++i)
            {
                int index = i;
                StackPanel item = new StackPanel { Orientation = Orientation.Horizontal };
                item.Children.Add(Look.Icon(Symbols[i]));
                item.Children.Add(Look.Text(Titles[i], 14, "Ink"));
                Button link = new Button { Content = item, Margin = new Thickness(0, 0, 0, 6), HorizontalContentAlignment = HorizontalAlignment.Left };
                link.Click += delegate
                {
                    Execute(delegate
                    {
                        Navigate(index);
                    });
                };
                nav.Children.Add(link);
                links.Add(link);
            }
            rail.Children.Add(nav);
            Border border = new Border { Child = rail, BorderThickness = new Thickness(0, 0, 1, 0) };
            border.SetResourceReference(Border.BackgroundProperty, "Rail");
            border.SetResourceReference(Border.BorderBrushProperty, "Line");
            return border;
        }

        internal void Navigate(int index)
        {
            page = index;
            for (int i = 0; i < links.Count; ++i)
                links[i].SetResourceReference(Button.BackgroundProperty, i == index ? "Selected" : "Rail");
            workspace.Children.Clear();
            TextBlock title = Look.Text(Titles[index], 32, "Ink");
            title.FontWeight = FontWeights.SemiBold;
            title.Margin = new Thickness(0, 0, 0, 24);
            workspace.Children.Add(title);
            StackPanel card = new StackPanel();
            if (index == 0)
            {
                card.Children.Add(Look.Text("复制路径菜单", 20, "Ink"));
                bool available = legacy.Available();
                Paragraph(card, available ? "检测到旧版菜单或迁移包。迁移后可一次复制多个文件的路径。" : "当前没有待迁移的旧版复制路径菜单。");
                if (available)
                    Command(card, "迁移菜单", delegate
                    {
                        if (ModalDialog.Ask(this, look, "迁移复制路径菜单", "将旧菜单的执行命令指向右枢。你可以在操作历史中撤销这次迁移。", true))
                        {
                            legacy.Migrate(store);
                            NativeMethods.NotifyShell();
                            Navigate(2);
                        }
                    });
            }
            else if (index == 1)
            {
                card.Children.Add(Look.Text("内置动作", 20, "Ink"));
                Paragraph(card, "复制完整路径、正斜杠路径、文件名、无后缀文件名或文件 SHA256。多选结果每行一项。");
                Paragraph(card, "还可在所选目录打开 Windows Terminal，或使用自定义命令处理文件。");
            }
            else
            {
                List<Transaction> records = store.History();
                if (records.Count == 0)
                    card.Children.Add(Look.Text("暂无操作记录", 18, "Quiet"));
                records.Reverse();
                foreach (Transaction record in records)
                {
                    card.Children.Add(Look.Text(record.Summary, 17, "Ink"));
                    Paragraph(card, DateTime.Parse(record.TimestampUtc).ToLocalTime().ToString("yyyy-MM-dd HH:mm") +
                        (record.State == "active" ? "  ·  已生效" : "  ·  已撤销"));
                    if (record.State == "active")
                        Command(card, "撤销此操作", delegate
                        {
                            if (ModalDialog.Ask(this, look, "撤销操作", record.Summary, true))
                            {
                                store.Undo(record.TransactionId);
                                NativeMethods.NotifyShell();
                                Navigate(2);
                            }
                        });
                }
            }
            workspace.Children.Add(Look.ElevatedCard(card));
        }

        private static void Paragraph(Panel panel, string text)
        {
            TextBlock block = Look.Text(text, 14, "Quiet");
            block.Margin = new Thickness(0, 10, 0, 8);
            panel.Children.Add(block);
        }

        private void Command(Panel panel, string title, Action action)
        {
            Button button = new Button { Content = title, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 12) };
            button.SetResourceReference(Button.BackgroundProperty, "Selected");
            button.Click += delegate
            {
                Execute(action);
            };
            panel.Children.Add(button);
        }

        private void Execute(Action action)
        {
            try
            {
                action();
            }
            catch (Exception error)
            {
                ModalDialog.Ask(this, look, "操作未完成", error.Message, false);
            }
        }

        internal void Wake()
        {
            if (WindowState == WindowState.Minimized)
                WindowState = WindowState.Normal;
            Activate();
        }
    }
}
