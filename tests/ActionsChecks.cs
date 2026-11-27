using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RightLoom.Tests
{
    internal static class ActionsChecks
    {
        internal static void Run(MenuFixture fixture)
        {
            string directory = Path.Combine(TestHarness.Sandbox, "catalog");
            Directory.CreateDirectory(directory);
            string file = Path.Combine(directory, "actions.json");
            var catalog = new ActionCatalog(directory);
            var store = new TransactionStore(fixture.Gateway, directory);
            var registrar = new ActionRegistrar(fixture.Gateway, store, TestHarness.Shipped, delegate { });
            var defaults = catalog.Load();
            TestHarness.Require(defaults.Count == 6 && defaults.All(a => !a.Enabled) &&
                defaults[0].Key == "F" && (int)defaults[0].Scopes == 3 && (int)defaults[5].Scopes == 14,
                "six clean-install templates and exact default scopes");
            File.WriteAllText(file, "[{\"Id\":\"open-wt\"}]");
            var terminal = catalog.Load().Single(a => a.Id == "open-wt");
            TestHarness.Require(terminal.Title.Length > 0 && !terminal.Multiple && (int)terminal.Scopes == 14,
                "old catalog records inherit missing fields without rewriting the file");
            string before = fixture.Snapshot();
            ActionDefinition action = defaults[0];
            action.Enabled = true;
            string enable = registrar.Save(action);
            string fileVerb = ActionRegistrar.VerbPath(0, action.Id);
            string folderVerb = ActionRegistrar.VerbPath(1, action.Id);
            TestHarness.Require(fixture.Gateway.Read(false, fileVerb, "MUIVerb").Scalar.EndsWith("(&F)") &&
                fixture.Gateway.Read(false, folderVerb, "Icon").Scalar == ActionRunner.Quote(TestHarness.Shipped) + ",0" &&
                fixture.Gateway.Read(false, fileVerb + @"\command", "").Scalar.EndsWith("--run copy-path-no-quotes \"%1\"") &&
                catalog.Load().Single(a => a.Id == action.Id).Enabled, "builtin enable writes both scope verbs, icon, command and catalog");
            action.Key = "Q";
            using (FileStream old = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                string rekey = registrar.Save(action);
                using (var reader = new StreamReader(old))
                    TestHarness.Require(reader.ReadToEnd().Contains("\"Key\":\"F\"") && File.ReadAllText(file).Contains("\"Key\":\"Q\"") &&
                        !Directory.EnumerateFiles(directory, "*.tmp").Any(), "atomic replacement preserves the old reader and publishes whole new JSON");
                action.Enabled = false;
                string disable = registrar.Save(action);
                TestHarness.Require(!fixture.Gateway.KeyExists(false, fileVerb) && !fixture.Gateway.KeyExists(false, folderVerb),
                    "disable removes owned shell keys");
                store.Undo(disable);
                TestHarness.Require(catalog.Load().Single(a => a.Id == action.Id).Enabled &&
                    fixture.Gateway.Read(false, fileVerb, "MUIVerb").Scalar.EndsWith("(&Q)"), "undo disable restores catalog and both registrations");
                store.Undo(enable);
                TestHarness.Require(fixture.Gateway.Read(false, fileVerb + @"\command", "") != null &&
                    catalog.Load().Single(a => a.Id == action.Id).Key == "Q", "out-of-order undo retains the later full action definition");
                store.Undo(rekey);
            }
            TestHarness.Require(fixture.Snapshot() == before && !catalog.Load().Single(a => a.Id == action.Id).Enabled,
                "builtin lifecycle exactly restores original registry tree and definition");
            var custom = new ActionDefinition { Id = "custom-fixture", Title = "Inspect R&D", Key = "J", Scopes = MenuScene.DirectoryBackground,
                Multiple = false, Enabled = true, Template = ActionRunner.Quote(typeof(TestHarness).Assembly.Location) + " " +
                    ActionRunner.Quote(TestHarness.Sandbox) + " capture {path} {dir} {name} {ext}" };
            string add = registrar.Save(custom);
            string background = ActionRegistrar.VerbPath(2, custom.Id);
            TestHarness.Require(fixture.Gateway.Read(false, background, "MUIVerb").Scalar == "Inspect R&&D(&J)" &&
                fixture.Gateway.Read(false, background, "MultiSelectModel").Scalar == "Single" &&
                fixture.Gateway.Read(false, background + @"\command", "").Scalar.EndsWith("\"%V\""),
                "background registration preserves literal ampersands, choice of selection model and working directory token");
            RunCustom(custom);
            custom.Scopes = MenuScene.Folders | MenuScene.DesktopBackground;
            custom.Key = "P";
            string edit = registrar.Save(custom);
            TestHarness.Require(!fixture.Gateway.KeyExists(false, background) &&
                fixture.Gateway.KeyExists(false, ActionRegistrar.VerbPath(3, custom.Id)), "editing custom scopes atomically moves registrations");
            string delete = registrar.Delete(custom.Id);
            TestHarness.Require(!catalog.Load().Any(a => a.Id == custom.Id), "delete removes custom definition");
            store.Undo(delete);
            TestHarness.Require(catalog.Load().Single(a => a.Id == custom.Id).Key == "P", "undo delete restores custom definition");
            store.Undo(edit);
            store.Undo(add);
            TestHarness.Require(fixture.Snapshot() == before && catalog.Load().Count == 6, "custom lifecycle restores registry and catalog exactly");
            string legacyPath = LegacyMigration.Verbs[0];
            string seed = fixture.User.Apply("private legacy menu", new[] { MenuFixture.Set(legacyPath + @"\command", "", "old.exe") });
            string legacyBefore = fixture.Snapshot();
            var legacy = new LegacyMigration(fixture.Gateway, directory, TestHarness.Shipped);
            string migration = registrar.ImportLegacy(catalog, legacy);
            TestHarness.Require(catalog.Load().Single(a => a.Id == action.Id).MigratedLegacy &&
                fixture.Gateway.Read(false, legacyPath, "LegacyDisable") != null &&
                fixture.Gateway.Read(false, legacyPath + @"\command", "").Scalar == "old.exe" &&
                registrar.ImportLegacy(catalog, legacy) == null, "legacy import enables one catalog action and keeps the old command recoverable");
            store.Undo(migration);
            TestHarness.Require(fixture.Snapshot() == legacyBefore && !catalog.Load().Single(a => a.Id == action.Id).MigratedLegacy,
                "one undo restores legacy visibility, original scope registrations and catalog");
            fixture.User.Undo(seed);
            registrar.Save(custom);
            var pending = store.History();
            pending.Last().State = "applying";
            AtomicJson.Save(Path.Combine(directory, "transactions.json"), pending);
            new TransactionStore(fixture.Gateway, directory).Recover();
            TestHarness.Require(before == fixture.Snapshot() && !catalog.Load().Any(a => a.Id == custom.Id),
                "startup recovery rolls back both halves of an interrupted action commit");
        }

        private static void RunCustom(ActionDefinition custom)
        {
            string source = Path.Combine(TestHarness.Sandbox, "phase 3 & sample.txt");
            string result = Path.Combine(TestHarness.Sandbox, "captured");
            File.Delete(result);
            File.WriteAllText(source, "");
            ProcessStartInfo start = new ProcessStartInfo(TestHarness.Shipped, "--run " + custom.Id + " " + ActionRunner.Quote(source))
            {
                UseShellExecute = false, CreateNoWindow = true
            };
            // The capture helper verifies the sandbox data location before receiving arguments.
            // Use the production data directory for this independent child and its helper.
            var runnerCatalog = new ActionCatalog(AppPaths.Data);
            runnerCatalog.Replace(custom.Id, custom);
            try
            {
                using (Process child = Process.Start(start))
                    TestHarness.Require(child.WaitForExit(3000) && child.ExitCode == 0, "shipping runner dispatches custom catalog ID");
                Stopwatch watch = Stopwatch.StartNew();
                while (!File.Exists(result) && watch.ElapsedMilliseconds < 3000)
                    Thread.Sleep(15);
                TestHarness.Require(File.ReadAllLines(result).SequenceEqual(new[] { source, TestHarness.Sandbox, Path.GetFileName(source), ".txt" }),
                    "registered custom action expands all four placeholders as separate exact arguments");
            }
            finally
            {
                runnerCatalog.Replace(custom.Id, null);
            }
        }

        internal static void Preview(MainWindow window, MenuFixture fixture)
        {
            FrameworkElement root = (FrameworkElement)window.Content;
            var store = new TransactionStore(fixture.Gateway, AppPaths.Data);
            var registrar = new ActionRegistrar(fixture.Gateway, store, typeof(App).Assembly.Location, delegate { });
            var sample = new ActionDefinition { Id = "custom-editor", Title = "用编辑器打开", Key = "E",
                Enabled = true, Template = "notepad.exe {path}" };
            string demo = registrar.Save(sample);
            foreach (string theme in new[] { "light", "dark" })
            {
                window.ApplyTheme(theme);
                foreach (int page in new[] { 1, 2 })
                {
                    window.Navigate(page);
                    WorkbenchChecks.Render(root, theme, page == 1 ? "hotkeys" : "actions");
                    FrameworkElement view = page == 1 ? (FrameworkElement)WorkbenchChecks.Elements<HotkeyStudioView>(root).Single() :
                        WorkbenchChecks.Elements<ActionsView>(root).Single();
                    var buttons = WorkbenchChecks.Elements<Button>(view).Where(b => b.Visibility == Visibility.Visible).ToList();
                    TestHarness.Require(buttons.Count >= (page == 1 ? 33 : 13) && buttons.All(b =>
                    {
                        Rect rect = b.TransformToAncestor(view).TransformBounds(new Rect(b.RenderSize));
                        return rect.Left >= -1 && rect.Right <= view.ActualWidth + 1;
                    }), "all action and key controls fit the " + theme + " " + (page == 1 ? "matrix" : "catalog") + " viewport");
                }
            }
            store.Undo(demo);
            window.Navigate(1);
            WorkbenchChecks.Layout(root);
            var studio = WorkbenchChecks.Elements<HotkeyStudioView>(root).Single();
            var matrix = WorkbenchChecks.Elements<KeyboardMatrixControl>(studio).Single();
            Button[] caps = matrix.Children.Cast<Button>().ToArray();
            int count = WorkbenchChecks.Elements<Button>(studio).Count(b => Object.Equals(b.Content, "隐藏"));
            WorkbenchChecks.Click(WorkbenchChecks.Elements<Button>(studio).Last(b => Object.Equals(b.Content, "隐藏")));
            TestHarness.Require(count - 1 == WorkbenchChecks.Elements<Button>(studio).Count(b => Object.Equals(b.Content, "隐藏")) &&
                caps.SequenceEqual(matrix.Children.Cast<Button>()), "conflict resolution updates owners in place and retains all keycaps");
            WorkbenchChecks.Click(caps[25]);
            WorkbenchChecks.Click(WorkbenchChecks.Elements<Button>(studio).Single(b => Object.Equals(b.Content, "绑定动作到此键")));
            WorkbenchChecks.Layout(root);
            var library = WorkbenchChecks.Elements<ActionsView>(root).Single();
            WorkbenchChecks.Click(WorkbenchChecks.Elements<Button>(library).First(b => Object.Equals(b.Content, "绑定 Z")));
            TestHarness.Require(new ActionCatalog(AppPaths.Data).Load().Any(a => a.Enabled && a.Key == "Z"),
                "free slot binds a selected library action to the originating scene");
            var first = new ActionCatalog(AppPaths.Data).Load().First();
            first.Key = "F";
            registrar.Save(first);
            window.Navigate(2);
            WorkbenchChecks.Layout(root);
            WorkbenchChecks.Click(WorkbenchChecks.Elements<Button>(library).First(b => Object.Equals(b.Content, "停用")));
            WorkbenchChecks.Click(WorkbenchChecks.Elements<Button>(library).First(b => Object.Equals(b.Content, "启用")));
            var jump = WorkbenchChecks.Elements<Button>(library).Single(b => Object.Equals(b.Content, "前往快捷键台"));
            TestHarness.Require(jump.Visibility == Visibility.Visible, "enabling an occupied action reports its conflicting scene");
            WorkbenchChecks.Click(jump);
            WorkbenchChecks.Layout(root);
            TestHarness.Require(WorkbenchChecks.Elements<KeyboardMatrixControl>(root).Single().Selected == 'F',
                "conflict notice opens the corresponding scene and key");
        }
    }
}
