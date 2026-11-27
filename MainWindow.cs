using System;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace RightLoom
{
    internal sealed class MainWindow : Window
    {
        private readonly Look look;
        private readonly Settings settings;
        private readonly TransactionStore store;
        private readonly Action notifyShell;
        private readonly LegacyMigration legacy;
        private readonly RegistryScanner scanner;
        private readonly OverrideEngine overrides;
        private readonly ClassicMenuService classic;
        private readonly SidebarView sidebar;
        private readonly CleanerView cleaner;
        private readonly DetailPane detail;
        private readonly ShortcutWorkspace shortcuts;
        private readonly Grid pages = new Grid();
        private readonly ContentControl other = new ContentControl();
        private readonly TextBox search = new TextBox();
        private readonly Button classicButton;
        private readonly Button themeButton;
        private readonly TextBlock status = Look.Text("", 12, "Quiet");
        private MenuIndex index = new MenuIndex();
        private int page;
        private bool scanning;
        private bool classicEnabled;
        private bool closed;

        internal MainWindow(Look look, Settings settings) : this(look, settings, NativeMethods.NotifyShell)
        {
        }

        internal MainWindow(Look look, Settings settings, Action notifyShell,
            Func<MenuScene, Task<ProbeOutcome>> probe = null)
        {
            this.look = look;
            this.settings = settings;
            this.notifyShell = notifyShell;
            IRegistryGateway registry = WindowsRegistryGateway.ForSession();
            store = new TransactionStore(registry, AppPaths.Data);
            store.Recover();
            scanner = new RegistryScanner(registry);
            overrides = new OverrideEngine(registry, store, notifyShell);
            classic = new ClassicMenuService(registry, store, notifyShell);
            legacy = new LegacyMigration(registry, AppPaths.LocalData, Assembly.GetExecutingAssembly().Location);
            Title = App.FullTitle;
            Width = 1190;
            Height = 760;
            MinWidth = 880;
            MinHeight = 480;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            look.Frame(this);
            Grid shell = new Grid();
            shell.SetResourceReference(Panel.BackgroundProperty, "Page");
            shell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(158) });
            shell.ColumnDefinitions.Add(new ColumnDefinition());
            Content = shell;
            sidebar = new SidebarView(i => Execute(delegate { Navigate(i); }));
            shell.Children.Add(sidebar);
            DockPanel body = new DockPanel();
            Grid.SetColumn(body, 1);
            shell.Children.Add(body);
            DockPanel header = new DockPanel { Margin = new Thickness(16, 9, 12, 9) };
            classicButton = Look.ButtonFor("读取经典菜单状态…", delegate
            {
                Execute(ToggleClassic);
            });
            classicButton.SetResourceReference(Control.TemplateProperty, "PillButton");
            header.Children.Add(classicButton);
            Button restart = Look.ButtonFor("重启资源管理器", delegate
            {
                Execute(RestartExplorer);
            });
            header.Children.Add(restart);
            themeButton = Look.ButtonFor("", delegate
            {
                Execute(ChangeTheme);
            });
            ThemeLabel();
            DockPanel.SetDock(themeButton, Dock.Right);
            header.Children.Add(themeButton);
            Button refresh = Look.ButtonFor("刷新", RefreshScan);
            refresh.ToolTip = "刷新菜单（F5）";
            DockPanel.SetDock(refresh, Dock.Right);
            header.Children.Add(refresh);
            search.VerticalContentAlignment = VerticalAlignment.Center;
            search.Padding = new Thickness(8, 4, 8, 4);
            search.SetResourceReference(TextBox.BackgroundProperty, "Page");
            search.SetResourceReference(TextBox.ForegroundProperty, "Ink");
            search.SetResourceReference(TextBox.BorderBrushProperty, "Line");
            search.Margin = new Thickness(8, 2, 12, 2);
            search.ToolTip = "搜索所有场景（Ctrl+K / Ctrl+F）";
            System.Windows.Automation.AutomationProperties.SetName(search, "搜索所有场景");
            Grid searchArea = new Grid();
            searchArea.Children.Add(search);
            TextBlock hint = Look.Text("搜索所有场景   Ctrl+K", 13, "Quiet");
            hint.Margin = new Thickness(18, 0, 12, 0);
            hint.VerticalAlignment = VerticalAlignment.Center;
            hint.IsHitTestVisible = false;
            searchArea.Children.Add(hint);
            header.Children.Add(searchArea);
            Border bar = Look.Surface(header, "Surface", new Thickness(0, 0, 0, 1));
            DockPanel.SetDock(bar, Dock.Top);
            body.Children.Add(bar);
            status.Margin = new Thickness(18, 5, 0, 5);
            DockPanel.SetDock(status, Dock.Bottom);
            body.Children.Add(status);
            body.Children.Add(pages);
            Grid split = new Grid();
            split.ColumnDefinitions.Add(new ColumnDefinition());
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(264) });
            detail = new DetailPane((entry, action) => Execute(delegate { Act(entry, action); }),
                delegate
                {
                    Execute(Migrate);
                });
            cleaner = new CleanerView(detail.SelectEntry, entry => Execute(delegate { Act(entry, EntryAction.Toggle); }),
                search.Clear);
            split.Children.Add(cleaner);
            Grid.SetColumn(detail, 1);
            split.Children.Add(detail);
            pages.Children.Add(split);
            pages.Children.Add(other);
            shortcuts = new ShortcutWorkspace(this, look, registry, store, overrides, scanner, notifyShell, Navigate,
                Execute, () => Execute(Migrate), rows =>
                {
                    cleaner.UpdateRows(rows);
                    foreach (MenuEntry row in rows)
                        detail.RefreshEntry(row);
                }, probe ?? new ProbeClient(typeof(App).Assembly.Location).ReadAsync);
            search.TextChanged += delegate
            {
                hint.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                if (page != 0)
                    Navigate(0);
                cleaner.Search(search.Text);
            };
            Navigate(0);
            Loaded += delegate
            {
                RefreshScan();
            };
            Closed += delegate
            {
                closed = true;
                shortcuts.Activate(-1);
            };
            PreviewKeyDown += Keys;
        }

        private async void RefreshScan()
        {
            if (scanning || closed)
                return;
            scanning = true;
            classicButton.IsEnabled = false;
            pages.IsEnabled = false;
            status.Text = "正在读取菜单…";
            bool ready = false;
            try
            {
                MenuIndex next = await scanner.ScanAsync();
                bool enabled = await Task.Run(new Func<bool>(classic.Enabled));
                bool migration = await Task.Run(() => shortcuts.HasLegacy(legacy));
                if (closed)
                    return;
                index = next;
                cleaner.SetIndex(index);
                detail.ShowLegacy(migration);
                shortcuts.SetIndex(index, migration);
                ClassicLabel(enabled);
                ready = true;
                status.Text = "已读取 " + index.Entries.Count + " 个注册项" +
                    (index.Unreadable.Count == 0 ? "" : " · " + index.Unreadable.Count + " 处未能读取");
                status.ToolTip = String.Join("\n", index.Unreadable);
            }
            catch (Exception error)
            {
                status.Text = "读取失败 · " + error.Message;
            }
            finally
            {
                scanning = false;
                pages.IsEnabled = true;
                classicButton.IsEnabled = ready;
            }
        }

        private void ClassicLabel(bool enabled)
        {
            classicEnabled = enabled;
            classicButton.Content = enabled ? "●  经典菜单已启用" : "○  启用经典菜单";
        }

        private void ToggleClassic()
        {
            classic.SetEnabled(!classicEnabled);
            ClassicLabel(classic.Enabled());
            status.Text = "菜单设置已保存。重启资源管理器后生效。";
        }

        private void RestartExplorer()
        {
            classic.RestartExplorer(delegate
            {
                return ModalDialog.Ask(this, look, "重启资源管理器？",
                    "桌面和任务栏会暂时消失。请先完成文件复制、移动等操作。", true);
            });
        }

        private void Migrate()
        {
            if (ModalDialog.Ask(this, look, "升级复制路径菜单", "在动作库启用复制路径，并收起原菜单。可在操作历史中一并撤销。", true))
            {
                shortcuts.ImportLegacy(legacy);
                RefreshScan();
            }
        }

        private void Act(MenuEntry entry, EntryAction action)
        {
            if (scanning)
                return;
            switch (action)
            {
                case EntryAction.CopyPath:
                    NativeMethods.CopyText(entry.RegistryPath);
                    status.Text = "已复制注册表路径";
                    return;
                case EntryAction.Caption:
                    string caption = ModalDialog.EditCaption(this, look, entry);
                    if (caption == null)
                        return;
                    overrides.SetStaticCaption(entry, caption);
                    break;
                case EntryAction.Shift:
                    overrides.SetStaticShiftOnly(entry, !entry.Shift);
                    break;
                case EntryAction.Toggle:
                    if (entry.IsCom)
                        overrides.SetComBlocked(entry, !entry.Blocked);
                    else
                        overrides.SetStaticHidden(entry, !entry.Hidden);
                    break;
            }
            var related = index.Related(entry);
            foreach (MenuEntry row in related)
            {
                if (row != entry && entry.IsCom)
                {
                    row.UserBlocked = entry.UserBlocked;
                    row.MachineBlocked = entry.MachineBlocked;
                    row.Changed();
                }
                detail.RefreshEntry(row);
            }
            cleaner.UpdateRows(related);
            status.Text = "已更新 · " + entry.Title;
        }

        internal void Navigate(int target)
        {
            page = target;
            shortcuts.Activate(page);
            sidebar.SelectPage(page);
            pages.Children[0].Visibility = page == 0 ? Visibility.Visible : Visibility.Collapsed;
            other.Visibility = page == 0 ? Visibility.Collapsed : Visibility.Visible;
            if (page == 0)
            {
                detail.SelectEntry(cleaner.Selected);
                return;
            }
            if (page == 1 || page == 2)
            {
                status.Text = "已读取 " + index.Entries.Count + " 个注册项";
                other.Content = page == 1 ? (UIElement)shortcuts.Studio : shortcuts.Actions;
                return;
            }
            StackPanel panel = new StackPanel { Margin = new Thickness(28) };
            TextBlock title = Look.Text(SidebarView.Titles[page], 28, "Ink");
            title.Margin = new Thickness(0, 0, 0, 18);
            panel.Children.Add(title);
            if (page == 4)
            {
                var history = store.History();
                history.Reverse();
                if (history.Count == 0)
                    panel.Children.Add(Look.Text("暂无操作记录", 15, "Quiet"));
                foreach (Transaction tx in history)
                {
                    StackPanel record = new StackPanel();
                    record.Children.Add(Look.Text(tx.Summary, 16, "Ink"));
                    record.Children.Add(Look.Text(DateTime.Parse(tx.TimestampUtc).ToLocalTime().ToString("g") +
                        (tx.State == "active" ? "  ·  已生效" : "  ·  已撤销"), 13, "Quiet"));
                    if (tx.State == "active")
                    {
                        Button undo = Look.ButtonFor("撤销此操作", delegate
                        {
                            Execute(delegate
                            {
                                Undo(tx);
                            });
                        });
                        undo.HorizontalAlignment = HorizontalAlignment.Left;
                        record.Children.Add(undo);
                    }
                    Grid card = Look.ElevatedCard(record);
                    card.Margin = new Thickness(0, 0, 0, 8);
                    panel.Children.Add(card);
                }
            }
            else
            {
                panel.Children.Add(Look.ElevatedCard(Look.Text("菜单快照与变更对比将在第四阶段开放。", 16, "Quiet")));
            }
            other.Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        }

        private void Undo(Transaction tx)
        {
            if (ModalDialog.Ask(this, look, "撤销这次操作？", tx.Summary, true))
            {
                store.Undo(tx.TransactionId);
                notifyShell();
                Navigate(page);
                RefreshScan();
            }
        }

        private void ChangeTheme()
        {
            settings.Theme = look.Mode == "system" ? "light" : look.Mode == "light" ? "dark" : "system";
            settings.Save();
            ApplyTheme(settings.Theme);
        }

        internal void ApplyTheme(string mode)
        {
            look.Apply(mode);
            ThemeLabel();
        }

        private void ThemeLabel()
        {
            themeButton.Content = look.Mode == "system" ? "跟随系统" : look.Mode == "light" ? "浅色" : "深色";
            themeButton.ToolTip = "切换外观";
        }

        private void Keys(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.F5)
                RefreshScan();
            else if (Keyboard.Modifiers == ModifierKeys.Control && (e.Key == Key.K || e.Key == Key.F))
            {
                Navigate(0);
                search.Focus();
                search.SelectAll();
            }
            else if (e.Key == Key.Escape && search.Text.Length > 0)
                search.Clear();
            else if (e.Key == Key.Escape && page != 0)
                Navigate(0);
            else
                return;
            e.Handled = true;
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
