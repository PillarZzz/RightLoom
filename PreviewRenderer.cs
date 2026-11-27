using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace RightLoom
{
    internal static class PreviewRenderer
    {
        internal static void Run(string destination)
        {
            string output = Path.GetFullPath(destination);
            Directory.CreateDirectory(output);
            string temp = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "RightLoom-preview-" +
                Guid.NewGuid().ToString("N"))).FullName;
            try
            {
                Environment.SetEnvironmentVariable("RIGHTLOOM_DATA_DIR", temp);
                Environment.SetEnvironmentVariable("LOCALAPPDATA", temp);
                var registry = new PreviewRegistry();
                MenuIndex index = Populate(registry, temp);
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                using (var look = new Look(app, "light", registry))
                {
                    var window = new MainWindow(look, new Settings(), delegate { }, s => Task.FromResult(SampleMenu()), registry);
                    try
                    {
                        window.PresentIndex(index, true, false);
                        string[] files = { "01-cleaner-light", "02-cleaner-dark", "03-hotkeys-light", "04-hotkeys-dark",
                            "05-actions-light", "06-guard-light", "07-history-light" };
                        int[] pages = { 0, 0, 1, 1, 2, 3, 4 };
                        for (int i = 0; i < files.Length; ++i)
                        {
                            window.ApplyTheme(files[i].EndsWith("dark", StringComparison.Ordinal) ? "dark" : "light");
                            window.Navigate(pages[i]);
                            Render((FrameworkElement)window.Content, Path.Combine(output, files[i] + ".png"));
                        }
                    }
                    finally
                    {
                        window.Close();
                    }
                }
            }
            finally
            {
                Directory.Delete(temp, true);
            }
        }

        private static MenuIndex Populate(PreviewRegistry registry, string directory)
        {
            const string executable = @"D:\工具\RightLoom.exe";
            var scanner = new RegistryScanner(registry, executable);
            var store = new TransactionStore(registry, directory);
            var guard = new SnapshotGuard(directory, store);
            const string shell = @"Classes\*\shell\";
            Action<string, string, string> set = (key, name, text) => registry.Write(key, name,
                RegistryData.From(RegistryValueKind.String, text));
            set(shell + "Favorites", "", "添加到收藏夹(&F)");
            set(shell + "Archive", "", "添加到压缩包(&A)");
            set(shell + "Notes", "", "用记事本打开(&N)");
            set(shell + "Share", "", "发送到协作空间");
            set(shell + "Print", "", "打印文档(&P)");
            set(@"Classes\Directory\shell\Workspace", "", "打开项目工作区");
            set(@"Classes\Drive\shell\Usage", "", "查看磁盘用量");
            set(@"Classes\DesktopBackground\shell\Wallpaper", "", "切换桌面背景");
            var classic = new ClassicMenuService(registry, store, delegate { });
            classic.SetEnabled(true);
            var registrar = new ActionRegistrar(registry, store, executable, delegate { });
            var actions = new ActionCatalog(directory).Load();
            foreach (ActionDefinition action in actions.Where(a => a.Id == "copy-path-no-quotes" || a.Id == "copy-sha256"))
            {
                action.Enabled = true;
                if (action.Id == "copy-sha256")
                    action.Key = "H";
                registrar.Save(action);
            }
            registrar.Save(new ActionDefinition { Id = "open-notes", Title = "在编辑器中查看", Key = "E",
                Template = "notepad.exe \"{path}\"", Scopes = MenuScene.AllFiles, Enabled = true, Multiple = false });
            var engine = new OverrideEngine(registry, store, delegate { });
            MenuIndex index = scanner.Scan();
            engine.SetStaticShiftOnly(index.Entries.Single(e => e.Path == shell + "Print"), true);
            engine.SetStaticHidden(index.Entries.Single(e => e.Path == shell + "Share"), true);
            string undo = engine.SetStaticHidden(index.Entries.Single(e => e.Path == shell + "Archive"), true);
            store.Undo(undo);
            const string id = "{D09E051E-EA91-4993-A72D-558B9A731986}";
            set(@"Classes\Directory\shellex\ContextMenuHandlers\CloudArchive", "", id);
            set(@"Classes\CLSID\" + id, "", "旧版云归档扩展");
            set(@"Classes\CLSID\" + id + @"\InprocServer32", "", @"C:\归档工具\旧版\ArchiveShell.dll");
            set(shell + "QuickShare", "", "通过速传助手发送");
            set(shell + "QuickShare", "LegacyDisable", "");
            MenuSnapshot baseline = guard.Save(scanner.Scan());
            DateTime baselineTime = DateTime.Today.AddDays(-1).AddHours(17).AddMinutes(30);
            baseline.TimestampUtc = baselineTime.ToUniversalTime().ToString("o");
            AtomicJson.Save(Path.Combine(directory, "snapshot.json"), baseline);
            var history = store.History();
            for (int i = 0; i < history.Count; ++i)
                history[i].TimestampUtc = baselineTime.AddMinutes((i - history.Count) * 17).ToUniversalTime().ToString("o");
            AtomicJson.Save(Path.Combine(directory, "transactions.json"), history);
            registry.Write(shell + "Share", "LegacyDisable", null);
            set(shell + "Cloud", "", "上传到云盘");
            MenuIndex sample = scanner.Scan();
            // Present the conflict's primary action first, with the portable example path in its detail pane.
            MenuEntry featured = sample.Entries.Single(e => e.Path == shell + "RightLoom.copy-path-no-quotes");
            sample.Entries.Remove(featured);
            sample.Entries.Insert(0, featured);
            return sample;
        }

        private static ProbeOutcome SampleMenu()
        {
            var menu = new ProbeResult();
            string[] titles = { "复制路径（无引号）(&F)", "添加到收藏夹(&F)", "添加到压缩包(&A)", "复制 SHA256(&H)",
                "用记事本打开(&N)", "在编辑器中查看(&E)", "剪切(&T)", "复制(&C)", "删除(&D)", "属性(&R)" };
            string[] verbs = { "RightLoom.copy-path-no-quotes", "Favorites", "Archive", "RightLoom.copy-sha256",
                "Notes", "RightLoom.open-notes", "cut", "copy", "delete", "properties" };
            for (int i = 0; i < titles.Length; ++i)
                menu.Items.Add(ProbeItem.Create(titles[i], verbs[i], false, i));
            return new ProbeOutcome(menu, "示例菜单 · " + titles.Length + " 项");
        }

        private static void Render(FrameworkElement root, string file)
        {
            root.Measure(new Size(1280, 800));
            root.Arrange(new Rect(0, 0, 1280, 800));
            root.UpdateLayout();
            // Settle the same debounced detail selection used by the desktop window.
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(120) };
            timer.Tick += delegate
            {
                timer.Stop();
                frame.Continue = false;
            };
            timer.Start();
            Dispatcher.PushFrame(frame);
            root.UpdateLayout();
            var bitmap = new RenderTargetBitmap(1280, 800, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(root);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using (FileStream stream = File.Create(file))
                png.Save(stream);
        }
    }
}
