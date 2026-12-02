using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace RightLoom.Tests
{
    internal static class StudioChecks
    {
        internal static void Frames(Look look)
        {
            if (System.Diagnostics.FileVersionInfo.GetVersionInfo(Path.Combine(Environment.SystemDirectory, "kernel32.dll"))
                .FileBuildPart < 22000)
                return;
            var owner = new Window();
            look.Frame(owner);
            try
            {
                IntPtr main = new WindowInteropHelper(owner).EnsureHandle();
                var modal = new ModalDialog(owner, look, "外观", "", false);
                try
                {
                    IntPtr dialog = new WindowInteropHelper(modal).EnsureHandle();
                    foreach (string mode in new[] { "dark", "light" })
                    {
                        look.Apply(mode);
                        foreach (IntPtr handle in new[] { main, dialog })
                        {
                            TestHarness.Require(NativeMethods.Frame(handle, look.IsDark),
                                "DWM accepts " + mode + " caption and text colors on the " +
                                (handle == main ? "owner" : "modal"));
                        }
                    }
                }
                finally { modal.Close(); }
            }
            finally { owner.Close(); }
        }

        internal static ProbeResult Menu(ProbeTarget target)
        {
            var menu = PreviewRegistry.Menu(target);
            menu.Items.Add(ProbeItem.Create("测试冲突(&F)","FileOnly",false,menu.Items.Count));
            for (int i = 5; i < 65; i++)
                menu.Items.Add(ProbeItem.Create("项目工具 " + i,"Row" + i,false,menu.Items.Count));
            return menu;
        }

        private static Button Named(DependencyObject root,string label)
        {
            return WorkbenchChecks.Elements<Button>(root).Single(b => Object.Equals(b.Content,label));
        }

        private static LiveMenuRow Row(ListBox list,string title)
        {
            return list.Items.Cast<LiveMenuRow>().Single(r => r.Item.DisplayName == title);
        }

        private static void Mirror(ListBox list)
        {
            var header = (Grid)list.Tag;
            var open = Row(list, "打开");
            var copy = Row(list, "复制路径（无引号）");
            var archive = Row(list, "添加到压缩文件 (Bandizip)");
            var plainTitle = WorkbenchChecks.Elements<TextBlock>(open).Single(t => t.Text == "打开(O)");
            var copyTitle = WorkbenchChecks.Elements<TextBlock>(copy).Single(t => t.Text == "复制路径（无引号）(F)");
            var blank = WorkbenchChecks.Elements<Image>(open).Single();
            var icon = WorkbenchChecks.Elements<Image>(copy).Single();
            TestHarness.Require(plainTitle.FontWeight == FontWeights.SemiBold && copyTitle.FontWeight == FontWeights.Normal &&
                blank.Source == null && icon.Source != null && icon.Source.IsFrozen && ((Border)blank.Parent).ActualWidth == 16 &&
                icon.ActualWidth == 16 && icon.ActualHeight == 16 && open.ActualHeight == 28 &&
                plainTitle.TranslatePoint(new Point(),list).X == copyTitle.TranslatePoint(new Point(),list).X,
                "default weight, native mnemonics, compact height and real or empty 16-pixel slots align");
            foreach (var item in new[] { open, copy, archive })
            {
                var row = (Grid)item.Content;
                var source = row.Children.OfType<TextBlock>().Single(t => Grid.GetColumn(t) == 1);
                var sourceHeader = header.Children.OfType<TextBlock>().Single(t => Grid.GetColumn(t) == 1);
                var key = row.Children.OfType<Button>().Single();
                var status = row.Children.OfType<CheckBox>().Single();
                TestHarness.Require(row.ColumnDefinitions.Count == 4 && Grid.GetColumn(key) == 2 && Grid.GetColumn(status) == 3 &&
                    source.Text == (string)source.ToolTip && source.ActualWidth > 0 &&
                    Math.Abs(source.TranslatePoint(new Point(),list).X - sourceHeader.TranslatePoint(new Point(),list).X) <= 1 &&
                    Math.Abs(row.ActualWidth - header.ActualWidth) <= 1 &&
                    row.TranslatePoint(new Point(row.ActualWidth,0),list).X <= list.ActualWidth + 1,
                    "source, key and switch share the header columns inside the viewport");
            }
            var arrow = WorkbenchChecks.Elements<TextBlock>(archive).Single(t => t.Text == "›");
            double edge = ((Grid)archive.Content).ColumnDefinitions[0].ActualWidth;
            TestHarness.Require(arrow.IsVisible == plainTitle.IsVisible && arrow.Visibility == Visibility.Visible &&
                Math.Abs(edge - arrow.TranslatePoint(new Point(arrow.ActualWidth,0),archive).X - 8) <= 1,
                "submenu arrow sits at the mirror's trailing inset");
        }

        internal static void Canvas(MainWindow window, FrameworkElement root, MenuFixture fixture, Func<int> probes)
        {
            var view = window.Workbench;
            var previewIcons = new[] { "txt", "png" }.SelectMany(p => PreviewRegistry.Menu(ProbeTarget.Preset(p)).Items)
                .Where(i => i.IconPng != null).Select(i => i.IconPng).Distinct().Select(MenuIconExtractor.Decode).ToArray();
            TestHarness.Require(previewIcons.Length == 8 && previewIcons.All(i => i.IsFrozen && i.PixelWidth == 16 && i.PixelHeight == 16),
                "eight distinct preview icons use the production frozen 16-pixel PNG pipeline");
            WorkbenchChecks.WaitFor(() => probes() == 7 && WorkbenchChecks.Elements<ListBox>(view)
                .Any(l => l.IsEnabled && l.Items.OfType<LiveMenuRow>().Any()));
            WorkbenchChecks.Layout(root);
            TestHarness.Require(window.AllowDrop && SidebarView.Titles.SequenceEqual(new[] { "右键工作台","快捷动作","清理与巡检","历史与迁移" }),
                "four Studio destinations and window-wide file drop");
            ListBox list = WorkbenchChecks.Elements<ListBox>(view).First(l => l.Items.OfType<LiveMenuRow>().Any());
            Mirror(list);
            var original = list.Items.Cast<LiveMenuRow>().ToArray();
            var expected = Menu(view.Target).Items;
            TestHarness.Require(original.Select(r => r.Item.DisplayName).SequenceEqual(expected.Select(r => r.DisplayName)) &&
                original.Count(r => r.Item.IsSeparator) == expected.Count(r => r.IsSeparator), "canvas preserves probe order and each divider");
            var radar = WorkbenchChecks.Elements<LiveInspector>(view).Single();
            var caps = WorkbenchChecks.Elements<Button>(radar).Where(b => b.Content is string && ((string)b.Content).Length == 1).ToArray();
            TestHarness.Require(caps.Length == 26 && WorkbenchChecks.Elements<CheckBox>(Row(list,"剪切")).All(b => b.Visibility == Visibility.Collapsed),
                "radar has 26 physical keys and hard-coded commands have no visible switch");
            var selected = Row(list,"项目工具 38");
            list.SelectedItem = selected;
            list.ScrollIntoView(selected);
            WorkbenchChecks.Layout(root);
            var scroll = WorkbenchChecks.Elements<ScrollViewer>(list).First();
            double offset = scroll.VerticalOffset;
            var neighbor = Row(list,"项目工具 39");
            int requests = probes();
            var toggle = WorkbenchChecks.Elements<CheckBox>(selected).Single();
            WorkbenchChecks.Click(toggle);
            WorkbenchChecks.Layout(root);
            WorkbenchChecks.WaitFor(() => WorkbenchChecks.Elements<TextBlock>(radar).Any(t => t.Text == selected.Item.DisplayName));
            TestHarness.Require(fixture.Gateway.Read(false,selected.Item.RegistryEntry.Path,"LegacyDisable") != null &&
                !list.Items.Contains(selected) && list.Items.Contains(neighbor) && probes() == requests && offset > 0 &&
                Math.Abs(offset-scroll.VerticalOffset) <= 1, "static switch preserves inspector, neighboring containers and scroll without another probe");
            view.Mode(1);
            WorkbenchChecks.Layout(root);
            TestHarness.Require(list.SelectedItem == selected,"suppressed selection follows the same row");
            WorkbenchChecks.Click(toggle);
            view.Mode(0);
            WorkbenchChecks.Layout(root);
            TestHarness.Require(list.Items.Cast<LiveMenuRow>().SequenceEqual(original) &&
                fixture.Gateway.Read(false,selected.Item.RegistryEntry.Path,"LegacyDisable") == null,"restoring a static verb recovers exact order and original containers");
            var extension = Row(list,"上传至ima知识库");
            view.Select(extension.Item);
            WorkbenchChecks.Layout(root);
            WorkbenchChecks.WaitFor(() => WorkbenchChecks.Elements<TextBlock>(radar).Any(t => t.Text.Contains("一并隐藏")));
            WorkbenchChecks.Click(WorkbenchChecks.Elements<CheckBox>(extension).Single());
            TestHarness.Require(!list.Items.Contains(extension) && !list.Items.Cast<LiveMenuRow>().Any(r => r.Item.DisplayName == "使用ima解读") &&
                fixture.Gateway.Read(false,WindowsRegistryGateway.Blocked,PreviewRegistry.Ima) != null,"one CLSID switch suppresses both attributed labels");
            view.Mode(1);
            WorkbenchChecks.Layout(root);
            WorkbenchChecks.Click(WorkbenchChecks.Elements<CheckBox>(extension).Single());
            view.Mode(0);
            WorkbenchChecks.Layout(root);
            TestHarness.Require(probes() == requests && original.SequenceEqual(list.Items.Cast<LiveMenuRow>()) &&
                fixture.Gateway.Read(false,WindowsRegistryGateway.Blocked,PreviewRegistry.Ima) == null,"restoring one extension returns all siblings to their observed positions");
            WorkbenchChecks.Click(Named(root,"稍后"));
            var modern = Row(list,"询问 Copilot");
            WorkbenchChecks.Click(WorkbenchChecks.Elements<CheckBox>(modern).Single());
            TestHarness.Require(fixture.Gateway.Read(false,WindowsRegistryGateway.Blocked,modern.Item.TargetClsid) != null,
                "modern extension switch writes its GUID through the transaction engine");
            view.Mode(1);
            WorkbenchChecks.Layout(root);
            WorkbenchChecks.Click(WorkbenchChecks.Elements<CheckBox>(modern).Single());
            WorkbenchChecks.Click(Named(root,"稍后"));
            view.Mode(0);
            WorkbenchChecks.Click(Named(radar,"F"));
            WorkbenchChecks.Click(Named(radar,"F"));
            WorkbenchChecks.WaitFor(() => WorkbenchChecks.Elements<Button>(radar).Any(b => Object.Equals(b.Content,"改为 A")));
            WorkbenchChecks.Click(Named(radar,"改为 A"));
            TestHarness.Require(fixture.Gateway.Read(false,@"Classes\*\shell\FileOnly","MUIVerb").Scalar.EndsWith("(&A)") &&
                caps.SequenceEqual(WorkbenchChecks.Elements<Button>(radar).Where(b => b.Content is string && ((string)b.Content).Length == 1)),
                "one click resolves a conflict while retaining all radar keys");
            foreach (string path in new[] { Path.Combine(TestHarness.Sandbox,"自选文件.png"),TestHarness.Sandbox })
            {
                if (!Directory.Exists(path))
                    File.WriteAllText(path,"");
                view.OpenPath(path);
                WorkbenchChecks.Layout(root);
                TestHarness.Require(view.Target.CustomPath == path && view.Target.Scene ==
                    (Directory.Exists(path) ? MenuScene.Folders : MenuScene.AllFiles),"custom probe accepts an actual file or directory");
            }
            view.OpenPreset(0);
            WorkbenchChecks.Layout(root);
            foreach (var theme in new[] { "light","dark" })
            {
                window.ApplyTheme(theme);
                WorkbenchChecks.Render(root,theme);
                TestHarness.Require(caps.All(b =>
                {
                    Rect r = b.TransformToAncestor(view).TransformBounds(new Rect(b.RenderSize));
                    return r.Left >= 0 && r.Right <= view.ActualWidth && r.Top >= 0 && r.Bottom <= view.ActualHeight;
                }),theme + " radar keys fit both dimensions of the viewport");
            }
            root.Measure(new Size(880,480));
            root.Arrange(new Rect(0,0,880,480));
            root.UpdateLayout();
            var inspectorScroll = WorkbenchChecks.Elements<ScrollViewer>(radar).First();
            Mirror(list);
            TestHarness.Require(inspectorScroll.ScrollableHeight > 0 && caps.All(b =>
            {
                Rect bounds = b.TransformToAncestor(view).TransformBounds(new Rect(b.RenderSize));
                return bounds.Left >= 0 && bounds.Right <= view.ActualWidth + 1;
            }),"compact window keeps the radar inside the viewport and inspector reachable by scrolling");
            window.ApplyTheme("light");
            WorkbenchChecks.Layout(root);
            Race(fixture);
            Cache(fixture);
            Prewarm(fixture);
        }

        private static void Race(MenuFixture fixture)
        {
            var slow = new TaskCompletionSource<LiveMenuDocument>();
            var builder = new LiveMenuBuilder(fixture.Gateway);
            var engine = new OverrideEngine(fixture.Gateway,fixture.User,delegate { });
            var workspace = new LiveWorkspace(new Grid(), target => target.Extension == ".txt" ? slow.Task :
                Task.FromResult(builder.Build(target,Menu(target))),engine,e => null,delegate { },delegate { },delegate { },
                delegate { },a => a(),delegate { });
            workspace.View.OpenPreset(0);
            workspace.View.OpenPreset(1);
            slow.SetResult(new LiveMenuDocument());
            WorkbenchChecks.Layout(workspace.View);
            var list = WorkbenchChecks.Elements<ListBox>(workspace.View).Single();
            TestHarness.Require(list.Items.OfType<LiveMenuRow>().Any(r => r.Item.DisplayName == "向右旋转") &&
                workspace.View.Target.Extension == ".png","late TXT probe cannot replace newer PNG menu or its radar");
            workspace.Cancel();
        }

        private static void Prewarm(MenuFixture fixture)
        {
            var calls = new System.Collections.Generic.List<string>();
            var png = new TaskCompletionSource<LiveMenuDocument>();
            var zip = new TaskCompletionSource<LiveMenuDocument>();
            var engine = new OverrideEngine(fixture.Gateway, fixture.User, delegate { });
            string status = "";
            var workspace = new LiveWorkspace(new Grid(), target =>
            {
                string key = target.Extension.Length > 0 ? target.Extension : target.Scene.ToString();
                calls.Add(key);
                if (key == ".png" && !png.Task.IsCompleted)
                    return png.Task;
                if (key == ".zip" && calls.Count(k => k == key) == 1)
                    return zip.Task;
                return Task.FromResult(new LiveMenuDocument());
            }, engine, e => null, delegate { }, delegate { }, delegate { }, delegate { }, a => a(), delegate { },
                text => status = text);
            var view = workspace.View;
            view.OpenPreset(0);
            WorkbenchChecks.WaitFor(() => calls.Contains(".png"));
            view.OpenPreset(1);
            view.OpenPreset(3);
            png.SetResult(new LiveMenuDocument());
            WorkbenchChecks.WaitFor(() => calls.Contains(".zip"));
            TestHarness.Require(calls.SequenceEqual(new[] { ".txt", ".png", ".pdf", ".zip" }),
                "TXT starts automatic warmup, PNG joins its pending read, and foreground PDF jumps ahead of ZIP");
            workspace.InvalidateAll();
            view.OpenPreset(3);
            WorkbenchChecks.WaitFor(() => status == "7 个分类已就绪");
            var expected = new[] { ".pdf", ".txt", ".png", ".zip", "Folders", "DirectoryBackground", "Drives" };
            TestHarness.Require(calls.Skip(4).SequenceEqual(expected), "refresh starts a new batch from the selected preset");
            zip.SetResult(new LiveMenuDocument { Notice = "stale ZIP" });
            view.OpenPreset(2);
            WorkbenchChecks.Layout(view);
            TestHarness.Require(calls.Count == 11 && !WorkbenchChecks.Elements<TextBlock>(view).Any(t => t.Text == "stale ZIP"),
                "late previous batch cannot overwrite cached ZIP and switching to it makes zero probes");
            workspace.Cancel();
        }

        private static void Cache(MenuFixture fixture)
        {
            var reads = new System.Collections.Generic.Dictionary<string,int>();
            var documents = new System.Collections.Generic.Dictionary<string,LiveMenuDocument>();
            var builder = new LiveMenuBuilder(fixture.Gateway);
            var engine = new OverrideEngine(fixture.Gateway,fixture.User,delegate { });
            var workspace = new LiveWorkspace(new Grid(),target =>
            {
                int count;
                string targetName = target.CustomPath ?? target.Extension;
                reads.TryGetValue(targetName,out count);
                reads[targetName] = count + 1;
                var menu = PreviewRegistry.Menu(target);
                menu.Items.Add(ProbeItem.Create("项目工具 38","Row38",false,menu.Items.Count));
                menu.Items.Single(i => i.DisplayName == "上传至ima知识库").Mnemonic = "U";
                var doc = builder.Build(target,menu);
                documents[target.Extension] = doc;
                return Task.FromResult(doc);
            },engine,e => null,delegate { },delegate { },delegate { },delegate { },a => a(),delegate { });
            var view = workspace.View;
            view.OpenPreset(0);
            view.OpenPreset(1);
            view.OpenPreset(0);
            WorkbenchChecks.Layout(view);
            TestHarness.Require(reads[".txt"] == 1 && reads[".png"] == 1,"TXT to PNG to TXT reads each target once");
            var list = WorkbenchChecks.Elements<ListBox>(view).Single();
            var png = documents[".png"];
            var original = png.VisibleItems.ToArray();
            var key = png.HotkeySlots['U'-'A'];
            TestHarness.Require(key.State == HotkeyState.Unique,"PNG radar initially indexes the extension");
            WorkbenchChecks.Click(WorkbenchChecks.Elements<CheckBox>(Row(list,"上传至ima知识库")).Single());
            view.OpenPreset(1);
            TestHarness.Require(reads[".png"] == 1 && !list.Items.Cast<LiveMenuRow>().Any(r => r.Item.TargetClsid == PreviewRegistry.Ima) &&
                png.SuppressedItems.Count(r => r.TargetClsid == PreviewRegistry.Ima) == 1 && key.State == HotkeyState.Free,
                "cached PNG immediately reflects the TXT block in both menu and radar");
            string archive = Path.Combine(TestHarness.Sandbox, "first-seen-blocked.zip");
            File.WriteAllText(archive, "");
            view.OpenPath(archive);
            view.OpenPreset(1);
            view.Mode(1);
            WorkbenchChecks.Layout(view);
            WorkbenchChecks.Click(WorkbenchChecks.Elements<CheckBox>(Row(list,"上传至ima知识库")).Single());
            TestHarness.Require(original.SequenceEqual(png.VisibleItems) && key.State == HotkeyState.Unique &&
                documents[".txt"].HotkeySlots['U'-'A'].State == HotkeyState.Unique,"restore recovers both cached radars and PNG order");
            view.OpenPath(archive);
            view.OpenPreset(0);
            TestHarness.Require(reads[archive] == 2 && reads[".txt"] == 1,"only the target first seen while blocked needs a new probe");
            var shared = documents[".txt"].VisibleItems.Single(r => r.DisplayName == "项目工具 38").RegistryEntry;
            var pngRow = png.VisibleItems.Single(r => r.RegistryEntry != null && r.RegistryEntry.Path == shared.Path);
            shared.Caption = "新标题(&Q)";
            workspace.ApplyRegistration(shared,true);
            shared.Shift = true;
            workspace.ApplyRegistration(shared);
            TestHarness.Require(pngRow.DisplayName == "新标题" && png.SuppressedItems.Contains(pngRow) &&
                png.HotkeySlots['Q'-'A'].State == HotkeyState.Free,"external caption and Shift changes reach cached PNG");
            shared.Shift = false;
            workspace.ApplyRegistration(shared);
            TestHarness.Require(png.HotkeySlots['Q'-'A'].Owners.Contains(pngRow) && original.SequenceEqual(png.VisibleItems),
                "external restore returns the edited key and original row position");
            workspace.InvalidateAll();
            view.OpenPreset(1);
            view.OpenPreset(0);
            TestHarness.Require(reads[".png"] == 2 && reads[".txt"] == 2,"global invalidation refreshes both targets");
        }

        internal static void Junk(MainWindow window, GuardView guard, MenuFixture fixture)
        {
            const string path = @"Classes\*\shell\DeadUiCommand";
            string seed = fixture.User.Apply("private cleaner UI fixture",new[] {
                MenuFixture.Set(path,"","旧工具"),MenuFixture.Set(path + @"\command","",ActionRunner.Quote(Path.Combine(TestHarness.Sandbox,"gone-ui.exe"))) });
            string dangling = fixture.Machine.Apply("private dangling UI fixture",new[] {
                MenuFixture.Set(@"Classes\Folder\shellex\ContextMenuHandlers\旧测试扩展","","{00000000-CAFE-4000-8000-000000000009}") });
            var panel = WorkbenchChecks.Elements<JunkPanel>(guard).Single();
            WorkbenchChecks.Click(Named(panel,"重新扫描"));
            WorkbenchChecks.WaitFor(() => !window.ScanningJunk);
            WorkbenchChecks.Layout(guard);
            var clean = WorkbenchChecks.Elements<Button>(panel).Single(b => b.Content.ToString().StartsWith("一键清理"));
            string before = fixture.Snapshot();
            var single = WorkbenchChecks.Elements<Button>(panel).Where(b => Object.Equals(b.Content,"清理")).Single(b =>
                WorkbenchChecks.Elements<TextBlock>((DockPanel)b.Parent).Any(t => t.Text == "旧工具"));
            var neighbor = WorkbenchChecks.Elements<Button>(panel).First(b => b != single && Object.Equals(b.Content,"清理"));
            WorkbenchChecks.Click(single);
            TestHarness.Require(fixture.Gateway.Read(false,path,"LegacyDisable") != null &&
                WorkbenchChecks.Elements<Button>(panel).Contains(neighbor) && clean.IsEnabled,
                "individual junk cleanup keeps unrelated findings and their controls in place");
            WorkbenchChecks.Click(Named(panel,"撤销上次清理"));
            WorkbenchChecks.WaitFor(() => guard.IsEnabled && !window.ScanningJunk && before == fixture.Snapshot());
            WorkbenchChecks.Click(clean);
            TestHarness.Require(fixture.Gateway.Read(false,path,"LegacyDisable") != null && !clean.IsEnabled,
                "guard cleanup removes verified findings in place and updates the actionable count");
            WorkbenchChecks.Click(Named(panel,"撤销上次清理"));
            WorkbenchChecks.WaitFor(() => guard.IsEnabled && !window.ScanningJunk && clean.IsEnabled);
            TestHarness.Require(before == fixture.Snapshot(),"guard undo restores original typed registry state and rechecks findings");
            fixture.User.Undo(seed);
            fixture.Machine.Undo(dangling);
        }
    }
}
