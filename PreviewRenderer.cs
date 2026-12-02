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
                    System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
                    var builder = new LiveMenuBuilder(registry);
                    var documents = new System.Collections.Generic.Dictionary<string,LiveMenuDocument>();
                    var window = new MainWindow(look, new Settings(), delegate { }, source: registry, readMenu: target =>
                    {
                        var document = builder.Build(target,PreviewRegistry.Menu(target));
                        documents[target.Scene + target.Extension] = document;
                        return Task.FromResult(document);
                    });
                    try
                    {
                        window.PresentIndex(index, true, new LegacyMigration(registry,temp,typeof(App).Assembly.Location).CatalogScopes() != 0);
                        string[] files = { "01-workbench-light", "02-workbench-dark", "03-workbench-png-conflict", "04-actions-light",
                            "05-junk-guard-light", "06-junk-guard-dark", "07-history-light" };
                        int[] pages = { 0, 0, 0, 1, 2, 2, 3 };
                        for (int i = 0; i < files.Length; ++i)
                        {
                            window.ApplyTheme(files[i].EndsWith("dark", StringComparison.Ordinal) ? "dark" : "light");
                            window.Navigate(pages[i]);
                            if (i == 2)
                                window.Workbench.OpenPreset(1);
                            if (i <= 2)
                            {
                                var target = window.Workbench.Target;
                                window.Workbench.Select(documents[target.Scene + target.Extension].VisibleItems.Single(
                                    r => r.DisplayName == (i == 2 ? "向右旋转" : "上传至ima知识库")));
                            }
                            var deadline = DateTime.UtcNow.AddSeconds(10);
                            while (window.ScanningJunk && DateTime.UtcNow < deadline)
                                Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Background,new Action(delegate { }));
                            if (window.ScanningJunk)
                                throw new TimeoutException("预览残留扫描超时。");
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
            string executable = typeof(App).Assembly.Location;
            registry.SeedStudio();
            var scanner = new RegistryScanner(registry, executable);
            var store = new TransactionStore(registry, directory);
            var guard = new SnapshotGuard(directory, store);
            const string shell = @"Classes\*\shell\";
            Action<string, string, string> set = (key, name, text) => registry.Write(key, name,
                RegistryData.From(RegistryValueKind.String, text));
            set(LegacyMigration.Verbs[0], "", "复制路径（旧版）");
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
            return scanner.Scan();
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
