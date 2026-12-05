using System;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace RightLoom
{
    internal sealed partial class MainWindow : Window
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
        private readonly LiveWorkspace live;
        private ProbeClient client = new ProbeClient(typeof(App).Assembly.Location);
        private readonly JunkPanel junk;
        private readonly Border restartNotice;
        private bool liveDirty;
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
        private readonly TextBlock warmStatus = Look.Text("", 12, "Quiet");
        private MenuIndex index = new MenuIndex();
        private int page;
        private bool scanning;
        private bool classicEnabled;
        private bool closed;

        internal MainWindow(Look look, Settings settings) : this(look, settings, NativeMethods.NotifyShell)
        {
        }

        internal MainWindow(Look look, Settings settings, Action notifyShell,
            Func<MenuScene, Task<ProbeOutcome>> probe = null, IRegistryGateway source = null,
            Func<ProbeTarget,Task<LiveMenuDocument>> readMenu = null)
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
            junk = new JunkPanel(new SafeJunkCleaner(registry,store,notifyShell),store,JunkChanged,Execute);
            guard = new GuardView(() => Execute(SaveBaseline), RefreshScan, findings => Execute(() => Block(findings)),
                tx => Execute(() => RestoreGuard(tx)), junk);
            history = new HistoryView(tx => Execute(() => Undo(tx)), rows => Execute(() => UndoAll(rows)), export, import);
            Title = App.FullTitle;
            Width = 1280;
            Height = 800;
            MinWidth = 880;
            MinHeight = 480;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            look.Frame(this);
            Grid shell = new Grid();
            shell.SetResourceReference(Panel.BackgroundProperty, "Page");
            shell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(158) });
            shell.ColumnDefinitions.Add(new ColumnDefinition());
            Content = shell;
            AllowDrop = true;
            PreviewDragOver += delegate(object sender, DragEventArgs e)
            {
                e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            };
            PreviewDrop += delegate(object sender, DragEventArgs e)
            {
                var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (paths != null && paths.Length > 0)
                    Execute(delegate { Navigate(0); search.Clear(); live.View.OpenPath(paths[0]); });
                e.Handled = true;
            };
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
            DockPanel.SetDock(classicButton,Dock.Right);
            header.Children.Add(classicButton);
            search.VerticalContentAlignment = VerticalAlignment.Center;
            search.Padding = new Thickness(8, 4, 8, 4);
            search.Background = System.Windows.Media.Brushes.Transparent;
            search.SetResourceReference(TextBox.ForegroundProperty, "Ink");
            search.SetResourceReference(TextBox.BorderBrushProperty, "Line");
            search.BorderThickness = new Thickness(0);
            search.Margin = new Thickness(0);
            search.ToolTip = "搜索菜单（Ctrl+K / Ctrl+F）";
            System.Windows.Automation.AutomationProperties.SetName(search, "搜索菜单");
            Grid searchArea = new Grid { MinWidth = 160, MaxWidth = 440, HorizontalAlignment = HorizontalAlignment.Stretch };
            searchArea.Children.Add(search);
            TextBlock hint = Look.Text("搜索菜单   Ctrl+K", 13, "Quiet");
            hint.Margin = new Thickness(18, 0, 12, 0);
            hint.VerticalAlignment = VerticalAlignment.Center;
            hint.IsHitTestVisible = false;
            searchArea.Children.Add(hint);
            var searchFrame = Look.Surface(searchArea,"SurfaceSubtle",new Thickness(0));
            searchFrame.CornerRadius = new CornerRadius(9);
            searchFrame.HorizontalAlignment = HorizontalAlignment.Left;
            searchFrame.Width = 320;
            header.Children.Add(searchFrame);
            Border bar = Look.Surface(header, "Surface", new Thickness(0, 0, 0, 1));
            DockPanel.SetDock(bar, Dock.Top);
            body.Children.Add(bar);
            var restartTools = new WrapPanel();
            var saved = Look.Text("更改已保存，若右键尚未生效可",13,"Ink");
            saved.VerticalAlignment = VerticalAlignment.Center;
            restartTools.Children.Add(saved);
            restartTools.Children.Add(Look.ButtonFor("重启资源管理器", async () => await RestartExplorer()));
            restartTools.Children.Add(Look.ButtonFor("稍后", () => restartNotice.Visibility = Visibility.Collapsed));
            restartNotice = Look.Surface(restartTools,"Selected",new Thickness(0));
            restartNotice.Padding = new Thickness(16,4,12,4);
            restartNotice.Visibility = Visibility.Collapsed;
            StudioControls.Top(body,restartNotice);
            status.Margin = new Thickness(18, 5, 0, 5);
            var footer = new StackPanel { Orientation = Orientation.Horizontal };
            warmStatus.VerticalAlignment = VerticalAlignment.Center;
            footer.Children.Add(status);
            footer.Children.Add(warmStatus);
            DockPanel.SetDock(footer, Dock.Bottom);
            body.Children.Add(footer);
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
            var builder = new LiveMenuBuilder(registry);
            Func<ProbeTarget,Task<LiveMenuDocument>> loader = readMenu ?? (target => builder.ReadAsync(client,target));
            live = new LiveWorkspace(split,loader,overrides,e => ModalDialog.EditCaption(this,look,e),
                (e,text) => shortcuts.SetCaption(e,text,overrides),LiveChanged,ShowRestart,
                (scene,key) => shortcuts.Bind(scene,key),Execute,search.Clear,
                text => warmStatus.Text = text.Length == 0 ? "" : " · " + text, ResetProbe);
            pages.Children.Add(live.View);
            pages.Children.Add(other);
            shortcuts = new ShortcutWorkspace(this, look, registry, store, (scene,key) => live.View.OpenKey(scene,key), scanner, notifyShell, Navigate,
                Execute, () => Execute(Migrate), (rows,structureChanged) =>
                {
                    if (structureChanged)
                        InvalidateLive();
                    cleaner.UpdateRows(rows);
                    foreach (MenuEntry row in rows)
                    {
                        detail.RefreshEntry(row);
                        if (!structureChanged)
                            live.ApplyRegistration(row,true);
                    }
                }, probe ?? (scene => client.ReadAsync(scene)));
            search.TextChanged += delegate
            {
                hint.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                if (page != 0)
                    Navigate(0);
                cleaner.Search(search.Text);
                live.View.Search(search.Text);
            };
            Navigate(0);
            Loaded += delegate
            {
                RefreshScan();
            };
            Closing += delegate(object sender, System.ComponentModel.CancelEventArgs e)
            {
                if (!restartNotice.IsEnabled)
                    e.Cancel = true;
            };
            Closed += delegate
            {
                closed = true;
                shortcuts.Activate(-1);
                live.Cancel();
            };
            PreviewKeyDown += Keys;
        }

        internal LiveWorkbenchView Workbench { get { return live.View; } }
        internal bool ScanningJunk { get { return junk.Scanning; } }

        private void ResetProbe()
        {
            client.Dispose();
            if (!closed)
                client = new ProbeClient(typeof(App).Assembly.Location);
        }

        private void InvalidateLive()
        {
            live.InvalidateAll();
            liveDirty = true;
        }

        private void RefreshScan()
        {
            RefreshScan(null);
        }

        private async void RefreshScan(Action afterScan, string message = null)
        {
            if (closed)
                return;
            InvalidateLive();
            live.Load(live.View.Target);
            liveDirty = false;
            if (scanning)
                return;
            scanning = true;
            classicButton.IsEnabled = false;
            other.IsEnabled = false;
            live.View.IndexBusy(true);
            status.Text = "正在读取菜单…";
            bool ready = false;
            try
            {
                MenuIndex next = await scanner.ScanAsync();
                bool enabled = await Task.Run(new Func<bool>(classic.Enabled));
                bool migration = await Task.Run(() => shortcuts.HasLegacy(legacy));
                if (closed)
                    return;
                PresentIndex(next, enabled, migration, false);
                if (afterScan != null)
                    afterScan();
                if (page == 2)
                {
                    guard.Show(snapshots.Load(), index, snapshots.LastBlock());
                    junk.Scan();
                }
                if (page == 3)
                    history.Show(store.History());
                ready = true;
                status.Text = "已读取 " + index.Entries.Count + " 个注册项" +
                    (index.Unreadable.Count == 0 ? "" : " · " + index.Unreadable.Count + " 处未能读取");
                if (page == 2)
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
                other.IsEnabled = true;
                live.View.IndexBusy(false);
                classicButton.IsEnabled = ready;
            }
        }

        internal void PresentIndex(MenuIndex next, bool enabled, bool migration, bool loadMenu = true)
        {
            index = next;
            cleaner.SetIndex(index);
            detail.ShowLegacy(migration);
            shortcuts.SetIndex(index, migration);
            if (loadMenu)
                live.Load(live.View.Target);
            liveDirty = false;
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
            ShowRestart();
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
                    shortcuts.SetCaption(entry, caption, overrides);
                    break;
                case EntryAction.Shift:
                    overrides.SetStaticShiftOnly(entry, !entry.Shift);
                    break;
                case EntryAction.Toggle:
                    if (entry.IsCom)
                    {
                        overrides.SetComBlocked(entry, !entry.Blocked);
                        ShowRestart();
                    }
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
            live.ApplyRegistration(entry,action == EntryAction.Caption);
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
                if (liveDirty)
                {
                    liveDirty = false;
                    live.Load(live.View.Target);
                }
                return;
            }
            if (page == 1)
            {
                other.Content = shortcuts.Actions;
                return;
            }
            if (page == 2)
            {
                junk.Scan();
                guard.Show(snapshots.Load(), index, snapshots.LastBlock());
                other.Content = guard;
            }
            else
            {
                history.Show(store.History());
                other.Content = history;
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
            themeButton.Content = "外观";
            themeButton.ToolTip = "切换外观 · " + look.Mode;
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
