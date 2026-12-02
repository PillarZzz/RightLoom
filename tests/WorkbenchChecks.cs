using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace RightLoom.Tests
{
    // Exercise the shipping visual tree without showing a window or taking desktop focus.
    internal static class WorkbenchChecks
    {
        internal static void Run(MenuFixture fixture)
        {
            System.Threading.SynchronizationContext.SetSynchronizationContext(
                new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            string[] examples = { "复制文件名(&N)", "计算 SHA256", "添加到收藏夹", "发送到归档目录", "打印(&P)" };
            fixture.User.Apply("scroll fixtures", Enumerable.Range(0, 65).Select(i =>
                MenuFixture.Set(@"Classes\*\shell\Row" + i, "", i < examples.Length ? examples[i] : "项目工具 " + i.ToString("D2"))));
            fixture.User.Apply("example states", new[] { MenuFixture.Set(@"Classes\*\shell\Row1", "Extended", ""),
                MenuFixture.Set(@"Classes\*\shell\Row3", "LegacyDisable", "") });
            Application app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            using (Look look = new Look(app, "light"))
            {
                StudioChecks.Frames(look);
                var builder = new LiveMenuBuilder(fixture.Gateway);
                int probes = 0;
                MainWindow window = new MainWindow(look,new Settings(),delegate { },scene => Task.FromResult(HotkeyChecks.Preview()),
                    fixture.Gateway,target =>
                    {
                        probes++;
                        return Task.FromResult(builder.Build(target,StudioChecks.Menu(target)));
                    });
                FrameworkElement root = (FrameworkElement)window.Content;
                window.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
                Layout(root);
                StudioChecks.Canvas(window,root,fixture,() => probes);
                window.Workbench.Mode(2);
                Layout(root);
                CleanerView cleaner = Elements<CleanerView>(root).Single();
                ListBox list = Elements<ListBox>(cleaner).Single();
                WaitFor(delegate
                {
                    return list.Items.Count == 68;
                });
                Layout(root);
                MenuEntry expected = (MenuEntry)list.Items[35];
                list.SelectedIndex = 36;
                list.SelectedItem = expected;
                list.ScrollIntoView(expected);
                Layout(root);
                DetailPane detail = Elements<DetailPane>(root).Single();
                WaitFor(delegate
                {
                    return Elements<TextBlock>(detail).Any(t => t.Text == expected.Title);
                });
                var container = (ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(expected);
                ScrollViewer scrolling = Elements<ScrollViewer>(list).First();
                var source = list.ItemsSource;
                double offset = scrolling.VerticalOffset;
                int resets = 0;
                ((INotifyCollectionChanged)source).CollectionChanged += delegate (object sender, NotifyCollectionChangedEventArgs e)
                {
                    if (e.Action == NotifyCollectionChangedAction.Reset)
                        ++resets;
                };
                Click(Elements<CheckBox>(container).Single());
                Layout(root);
                TestHarness.Require(expected.Hidden && expected == list.SelectedItem && source == list.ItemsSource && resets == 0 &&
                    container == list.ItemContainerGenerator.ContainerFromItem(expected) && offset > 0 &&
                    Math.Abs(scrolling.VerticalOffset - offset) < 1, "row toggle preserves selection, container and pixel scroll offset");
                Click(Elements<Button>(detail).Single(b => Object.Equals(b.Content, "移入 Shift")));
                TestHarness.Require(expected.Shift && resets == 0 && fixture.Gateway.Read(false, expected.Path, "Extended") != null,
                    "detail action updates the selected registration in place");
                Click(Elements<Button>(cleaner).Single(b => Object.Equals(b.Content, "已屏蔽")));
                Layout(root);
                int before = list.Items.Count;
                resets = 0;
                WaitFor(delegate
                {
                    return Elements<Button>(detail).Any(b => b.IsEnabled && Object.Equals(b.Content, "启用"));
                });
                Click(Elements<Button>(detail).Single(b => Object.Equals(b.Content, "启用")));
                TestHarness.Require(list.Items.Count == before - 1 && !list.Items.Contains(expected) && resets == 0,
                    "filtered list removes only the affected row");
                Click(Elements<Button>(cleaner).Single(b => Object.Equals(b.Content, "全部")));
                TextBox search = Elements<TextBox>(root).Single();
                search.Text = "Disk";
                TestHarness.Require(list.Items.Count == 1 && ((MenuEntry)list.Items[0]).Scope == "Drive",
                    "global search reaches registrations outside the current scene");
                search.Text = MenuFixture.Id;
                var handlers = list.Items.Cast<MenuEntry>().Where(e => e.IsCom).ToList();
                TestHarness.Require(handlers.Count == 2, "CLSID search shows both registrations");
                list.SelectedItem = handlers[0];
                Layout(root);
                resets = 0;
                var handlerRow = (ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(handlers[0]);
                Click(Elements<CheckBox>(handlerRow).Single());
                TestHarness.Require(handlers.All(e => e.Blocked) && resets == 0 && list.SelectedItem == handlers[0],
                    "COM block updates every alias in memory without resetting the visible list");
                Click(Elements<CheckBox>(handlerRow).Single());
                TestHarness.Require(handlers.All(e => !e.Blocked) && resets == 0, "COM restore updates every alias in place");
                search.Clear();
                Layout(root);
                var shared = list.Items.Cast<MenuEntry>().Single(e => e.Path == MenuFixture.Verb);
                list.SelectedItem = shared;
                list.ScrollIntoView(shared);
                WaitFor(delegate
                {
                    return Elements<TextBlock>(detail).Any(t => t.Text == shared.Title);
                });
                TestHarness.Require(Elements<TextBlock>(detail).Any(t => t.Text.Contains("--run copy-path-no-quotes")),
                    "debounced detail shows the last selection and inherited command");
                window.Workbench.Mode(0);
                Render(root, "light");
                Click(Elements<Button>(root).Single(b => Object.Equals(b.Content, "外观")));
                Render(root, "dark");
                TestHarness.Require(look.IsDark, "shipping workbench renders both themes offscreen");
                ActionsChecks.Preview(window, fixture);
                GuardHistory(window, root, fixture);
                foreach (string theme in new[] { "light", "dark" })
                {
                    window.ApplyTheme(theme);
                    foreach (int page in new[] { 2, 3 })
                    {
                        window.Navigate(page);
                        Layout(root);
                        var panel = page == 2 ? (FrameworkElement)Elements<GuardView>(root).Single() : Elements<HistoryView>(root).Single();
                        TestHarness.Require(Elements<Button>(panel).All(b =>
                        {
                            Rect bounds = b.TransformToAncestor(panel).TransformBounds(new Rect(b.RenderSize));
                            return bounds.Left >= -1 && bounds.Right <= panel.ActualWidth + 1;
                        }), theme + " guard/history controls fit page " + page);
                    }
                }
                window.Close();
            }
        }

        private static void GuardHistory(MainWindow window, FrameworkElement root, MenuFixture fixture)
        {
            window.Navigate(2);
            Layout(root);
            GuardView guard = Elements<GuardView>(root).Single();
            StudioChecks.Junk(window,guard,fixture);
            Click(Elements<Button>(guard).Single(b => Object.Equals(b.Content, "保存当前为基线")));
            WaitFor(() => guard.IsEnabled && File.Exists(Path.Combine(AppPaths.Data, "snapshot.json")));
            const string path = @"Classes\DesktopBackground\shell\ReviewUpload";
            const string title = "巡检联动测试菜单";
            string seed = fixture.Machine.Apply("guard UI fixture", new[] { MenuFixture.Set(path, "", title) });
            Click(Elements<Button>(guard).Single(b => Object.Equals(b.Content, "立即巡检")));
            WaitFor(() => guard.IsEnabled && Elements<TextBlock>(guard).Any(t => t.Text == title));
            Border row = Elements<Border>(guard).Single(b => b.Tag is Button && Elements<TextBlock>(b).Any(t => t.Text == title));
            var hide = (Button)row.Tag;
            Click(hide);
            TestHarness.Require(fixture.Gateway.Read(false, path, "LegacyDisable") != null && !hide.IsEnabled &&
                Object.Equals(hide.Content, "已隐藏") && Elements<Border>(guard).Contains(row), "guard blocks a selected row in place after a fresh inspection");
            Click(Elements<Button>(guard).Single(b => Object.Equals(b.Content, "撤销上次拦截")));
            WaitFor(() => guard.IsEnabled && Elements<Button>(guard).Any(b => Object.Equals(b.Content, "撤销上次拦截") && !b.IsEnabled));
            TestHarness.Require(!fixture.Gateway.KeyExists(false, path) && Elements<Button>(guard).Any(b => b.IsEnabled &&
                Object.Equals(b.Content, "隐藏菜单")), "guard undo restores the registry and re-enables the finding");
            window.Navigate(3);
            Layout(root);
            var history = Elements<HistoryView>(root).Single();
            TestHarness.Require(Elements<TextBlock>(history).Any(t => t.Text == "巡检拦截 · 1 条规则") &&
                Elements<Button>(history).Any(b => !b.IsEnabled && Object.Equals(b.Content, "已撤销")),
                "guard undo is immediately reflected in transaction history");
            fixture.Machine.Undo(seed);
        }

        internal static void CheckKeyboardFocus()
        {
            PrivateProcess.VerifyStation();
            System.Threading.SynchronizationContext.SetSynchronizationContext(
                new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            using (PrivateRegistry hive = new PrivateRegistry(TestHarness.Sandbox))
            using (Look look = new Look(new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }, "light"))
            {
                MainWindow window = new MainWindow(look, new Settings(), delegate
                {
                });
                try
                {
                    window.Show();
                    window.UpdateLayout();
                    window.Workbench.Mode(2);
                    window.UpdateLayout();
                    ListBox list = Elements<ListBox>(Elements<CleanerView>(window).Single()).Single();
                    WaitFor(() => list.IsEnabled && list.Items.Count > 35);
                    list.SelectedIndex = 35;
                    var entry = (MenuEntry)list.SelectedItem;
                    list.ScrollIntoView(entry);
                    list.UpdateLayout();
                    var item = (ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(entry);
                    window.Activate();
                    item.Focus();
                    WaitFor(() => Keyboard.FocusedElement == item);
                    double offset = Elements<ScrollViewer>(list).First().VerticalOffset;
                    bool hidden = entry.Hidden;
                    Click(Elements<CheckBox>(item).Single());
                    list.UpdateLayout();
                    TestHarness.Require(entry.Hidden != hidden && Keyboard.FocusedElement == item &&
                        list.SelectedItem == entry && Math.Abs(Elements<ScrollViewer>(list).First().VerticalOffset - offset) < 1,
                        "private desktop retains live keyboard focus and scroll after toggling the selected row");
                }
                finally
                {
                    window.Close();
                }
            }
        }

        internal static void Click(System.Windows.Controls.Primitives.ButtonBase button)
        {
            if (!button.IsEnabled)
                throw new InvalidOperationException("Unexpected disabled control: " + button.Content);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
        }

        internal static void Layout(FrameworkElement root)
        {
            root.Measure(new Size(1160, 720));
            root.Arrange(new Rect(0, 0, 1160, 720));
            root.UpdateLayout();
        }

        internal static void WaitFor(Func<bool> ready)
        {
            Stopwatch watch = Stopwatch.StartNew();
            while (!ready())
            {
                if (watch.ElapsedMilliseconds > 5000)
                    throw new TimeoutException("Workbench did not settle.");
                DispatcherFrame frame = new DispatcherFrame();
                DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
                timer.Tick += delegate
                {
                    timer.Stop();
                    frame.Continue = false;
                };
                timer.Start();
                Dispatcher.PushFrame(frame);
            }
        }

        internal static IEnumerable<T> Elements<T>(DependencyObject parent) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); ++i)
            {
                DependencyObject child = VisualTreeHelper.GetChild(parent, i);
                if (child is T)
                    yield return (T)child;
                foreach (T nested in Elements<T>(child))
                    yield return nested;
            }
        }

        internal static void Render(FrameworkElement root, string theme, string page = "workbench")
        {
            Layout(root);
            RenderTargetBitmap image = new RenderTargetBitmap(1160, 720, 96, 96, PixelFormats.Pbgra32);
            image.Render(root);
            PngBitmapEncoder encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using (FileStream output = File.Create(Path.Combine(TestHarness.Sandbox, page + "-" + theme + ".png")))
                encoder.Save(output);
        }
    }
}
