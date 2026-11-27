using System;
using System.Reflection;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Win32;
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
        private readonly SnapshotGuard snapshots;
        private readonly ProfileExporter profiles;
        private readonly GuardView guard;
        private readonly HistoryView history;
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
            Func<MenuScene, Task<ProbeOutcome>> probe = null, IRegistryGateway source = null)
        {
            this.look = look;
            this.settings = settings;
            this.notifyShell = notifyShell;
            IRegistryGateway registry = source ?? WindowsRegistryGateway.ForSession();
            store = new TransactionStore(registry, AppPaths.Data);
            store.Recover();
            scanner = new RegistryScanner(registry);
            overrides = new OverrideEngine(registry, store, notifyShell);
            classic = new ClassicMenuService(registry, store, notifyShell);
            legacy = new LegacyMigration(registry, AppPaths.LocalData, Assembly.GetExecutingAssembly().Location);
            snapshots = new SnapshotGuard(AppPaths.Data, store);
            profiles = new ProfileExporter(registry, store, AppPaths.Data, typeof(App).Assembly.Location);
            Action export = () => Execute(ExportProfile);
            Action import = () => Execute(ImportProfile);
            guard = new GuardView(() => Execute(SaveBaseline), RefreshScan, findings => Execute(() => Block(findings)),
                tx => Execute(() => RestoreGuard(tx)), export, import);
            history = new HistoryView(tx => Execute(() => Undo(tx)), rows => Execute(() => UndoAll(rows)), export, import);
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

        private void RefreshScan()
        {
            RefreshScan(null);
        }

        private async void RefreshScan(Action afterScan, string message = null)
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
                PresentIndex(next, enabled, migration);
                if (afterScan != null)
                    afterScan();
                if (page == 3)
                    guard.Show(snapshots.Load(), index, snapshots.LastBlock());
                if (page == 4)
                    history.Show(store.History());
                ready = true;
                status.Text = "已读取 " + index.Entries.Count + " 个注册项" +
                    (index.Unreadable.Count == 0 ? "" : " · " + index.Unreadable.Count + " 处未能读取");
                if (page == 3)
                    status.Text += " · 巡检完成";
                if (!String.IsNullOrEmpty(message))
                    status.Text = message + "   ·   " + status.Text;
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

        internal void PresentIndex(MenuIndex next, bool enabled, bool migration)
        {
            index = next;
            cleaner.SetIndex(index);
            detail.ShowLegacy(migration);
            shortcuts.SetIndex(index, migration);
            ClassicLabel(enabled);
            status.Text = "已读取 " + index.Entries.Count + " 个注册项";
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
            if (page == 3)
            {
                guard.Show(snapshots.Load(), index, snapshots.LastBlock());
                other.Content = guard;
            }
            else
            {
                history.Show(store.History());
                other.Content = history;
            }
        }

        private void SaveBaseline()
        {
            if (snapshots.Load() != null && !ModalDialog.Ask(this, look, "更新菜单基线？",
                "将重新读取五个场景。以后的巡检会与这次保存的状态对比。", true))
                return;
            RefreshScan(() => snapshots.Save(index), "已保存新基线");
        }

        private void Block(List<GuardFinding> findings)
        {
            var selected = findings.Where(f => f.CanBlock).ToList();
            if (selected.Count == 0)
                return;
            if (selected.Count > 1 && !ModalDialog.Ask(this, look, "批量拦截异常项？",
                "将处理 " + selected.Select(f => f.Entry.Path).Distinct().Count() + " 个注册项。同一扩展只屏蔽一次，可在操作历史中整批撤销。", true))
                return;
            MenuIndex live = scanner.ScanSelected(selected.Select(f => f.Entry));
            var current = SnapshotGuard.Compare(snapshots.Load(), live);
            var matches = current.Where(f => f.CanBlock && selected.Any(s => s.Kind == f.Kind &&
                String.Equals(s.Entry.Path, f.Entry.Path, StringComparison.OrdinalIgnoreCase) &&
                (!f.Entry.IsCom || f.Entry.Com.Id == s.Entry.Com.Id))).ToList();
            if (snapshots.Block(matches) == null)
            {
                status.Text = "所选项已发生变化或无法读取，请重新巡检。";
                return;
            }
            var handled = new HashSet<string>(matches.Select(f => f.Entry.Path), StringComparer.OrdinalIgnoreCase);
            var changed = selected.Where(f => handled.Contains(f.Entry.Path)).SelectMany(f => index.Related(f.Entry)).Distinct().ToList();
            foreach (MenuEntry entry in changed)
            {
                if (entry.IsCom)
                    entry.UserBlocked = true;
                else
                {
                    entry.Hidden = true;
                    entry.UserKey = true;
                }
                entry.Changed();
                detail.RefreshEntry(entry);
            }
            cleaner.UpdateRows(changed);
            guard.MarkBlocked(changed, snapshots.LastBlock());
            notifyShell();
            status.Text = "已拦截 " + handled.Count + " 个注册项" +
                (live.Unreadable.Count == 0 ? "" : " · " + live.Unreadable.Count + " 处无法读取");
        }

        private void RestoreGuard(Transaction tx)
        {
            if (tx != null && store.Undo(tx.TransactionId))
            {
                notifyShell();
                RefreshScan(null, "已撤销巡检拦截");
            }
        }

        private void Undo(Transaction tx)
        {
            if (ModalDialog.Ask(this, look, "撤销这次操作？", tx.Summary, true))
            {
                store.Undo(tx.TransactionId);
                notifyShell();
                RefreshScan(null, "已撤销 · " + tx.Summary);
            }
        }

        private void UndoAll(List<Transaction> active)
        {
            string message = "即将按从新到旧的顺序撤销 " + active.Count + " 笔事务，涉及 " +
                active.Sum(t => t.RegistryOps.Count) + " 项注册表操作。相应的动作配置也会还原。";
            if (ModalDialog.Ask(this, look, "撤销全部生效中的操作？", message, true, "撤销 " + active.Count + " 笔操作"))
            {
                store.UndoAll(active.Select(t => t.TransactionId).ToList());
                notifyShell();
                RefreshScan(null, "已撤销 " + active.Count + " 笔操作");
            }
        }

        private void ExportProfile()
        {
            var dialog = new SaveFileDialog { Title = "导出配置", Filter = "右枢配置包 (*.json)|*.json",
                FileName = "RightLoom-profile.json", DefaultExt = ".json" };
            if (dialog.ShowDialog(this) == true)
            {
                profiles.Export(dialog.FileName);
                status.Text = "已导出配置 · " + dialog.FileName;
            }
        }

        private void ImportProfile()
        {
            var dialog = new OpenFileDialog { Title = "导入配置", Filter = "右枢配置包 (*.json)|*.json" };
            if (dialog.ShowDialog(this) != true)
                return;
            MenuProfile profile = ProfileExporter.Read(dialog.FileName);
            if (ModalDialog.Ask(this, look, "应用迁移配置？", profile.Summary(), true))
            {
                profiles.Import(profile);
                notifyShell();
                RefreshScan(null, "配置已导入，可在操作历史中撤销");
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
