using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace RightLoom.Tests
{
    internal static class GuardAndProfileChecks
    {
        private const string Static = @"Classes\AllFilesystemObjects\shell\Review";
        private const string Fresh = @"Classes\DesktopBackground\shell\Upload";
        private const string Handler = @"Classes\Directory\shellex\ContextMenuHandlers\Sync";
        private const string Alias = @"Classes\Drive\shellex\ContextMenuHandlers\Sync";
        private const string Id = "{37145178-55D7-4ADA-9CEA-66C248573D19}";
        private const string GhostId = "{12FB1625-F040-4FA2-AC19-E4B7D6864DCF}";
        private const string SourceExe = @"C:\Source\RightLoom.exe";
        private const string TargetExe = @"D:\迁移工具\RightLoom.exe";

        internal static void Run()
        {
            string package = Path.Combine(TestHarness.Sandbox, "profile.json");
            string source = Directory.CreateDirectory(Path.Combine(TestHarness.Sandbox, "source")).FullName;
            using (var hive = new PrivateRegistry(source))
            {
                var gateway = WindowsRegistryGateway.ForSession();
                var store = new TransactionStore(gateway, source);
                Guard(gateway, store, source);
                var registrar = new ActionRegistrar(gateway, store, SourceExe, delegate { });
                ActionDefinition builtin = new ActionCatalog(source).Load().First();
                builtin.Enabled = true;
                registrar.Save(builtin);
                registrar.Save(new ActionDefinition { Id = "review", Title = "打开校对稿", Enabled = true, Key = "Q",
                    Template = "notepad.exe \"{path}\"", Scopes = MenuScene.AllFiles | MenuScene.DirectoryBackground });
                new ClassicMenuService(gateway, store, delegate { }).SetEnabled(true);
                Write(gateway, Static, "MUIVerb", "审阅(&R)");
                Write(gateway, Static, "Extended", "");
                Write(gateway, Static, "LegacyDisable", "");
                Write(gateway, WindowsRegistryGateway.Blocked, Id, "同步组件");
                const string vendorVerb = @"Classes\*\shell\PackageViewer";
                Write(gateway, vendorVerb, "MUIVerb", "软件自带标题(&V)");
                Write(gateway, vendorVerb + @"\command", "", "viewer.exe");
                new ProfileExporter(gateway, store, source, SourceExe).Export(package);
            }
            string target = Directory.CreateDirectory(Path.Combine(TestHarness.Sandbox, "target")).FullName;
            using (var hive = new PrivateRegistry(target))
                Migrate(WindowsRegistryGateway.ForSession(), package, target);
        }

        private static void Write(IRegistryGateway gateway, string path, string name, string text)
        {
            gateway.Write(path, name, text == null ? null : RegistryData.From(RegistryValueKind.String, text));
        }

        private static void Guard(IRegistryGateway gateway, TransactionStore store, string dir)
        {
            var scanner = new RegistryScanner(gateway);
            var guard = new SnapshotGuard(dir, store);
            var machine = WindowsRegistryGateway.ForSession().HklmRootPrefix;
            var source = new WindowsRegistryGateway(machine, machine, RegistryHive.CurrentUser);
            Write(source, Static, "", "审阅文件");
            Write(gateway, Static, "LegacyDisable", "");
            Write(source, Handler, "", Id);
            Write(source, Alias, "", Id);
            Write(source, @"Classes\CLSID\" + Id, "", "同步组件");
            Write(source, @"Classes\CLSID\" + Id + @"\InprocServer32", "", Path.Combine(Environment.SystemDirectory, "shell32.dll"));
            Write(gateway, WindowsRegistryGateway.Blocked, Id, "同步组件");
            TestHarness.Require(guard.Load() == null && !File.Exists(Path.Combine(dir, "snapshot.json")), "reading absent baseline has no side effects");
            guard.Save(scanner.Scan());
            MenuSnapshot saved = new SnapshotGuard(dir, store).Load();
            TestHarness.Require(saved.Items.Count == 3 && saved.Items.Single(i => i.Path == Static).Hidden &&
                saved.Items.Where(i => i.Clsid == Id).All(i => i.Dll.EndsWith("shell32.dll") && i.Blocked && i.Name == "同步组件") &&
                DateTimeOffset.Parse(saved.TimestampUtc).Offset == TimeSpan.Zero, "baseline round-trips merged scope, state, CLSID, name, DLL and UTC time");
            TestHarness.Require(SnapshotGuard.Compare(saved, scanner.Scan()).Count == 0, "unchanged baseline is clean");
            Write(gateway, Static, "LegacyDisable", null);
            Write(gateway, WindowsRegistryGateway.Blocked, Id, null);
            Write(source, Fresh, "", "上传到云盘");
            Write(source, @"Classes\*\shellex\ContextMenuHandlers\Old", "", GhostId);
            string dll = Path.Combine(dir, "retired.dll");
            Write(source, @"Classes\CLSID\" + GhostId + @"\InprocServer32", "", dll);
            var found = SnapshotGuard.Compare(saved, scanner.Scan());
            TestHarness.Require(found.Count(f => f.Kind == FindingKind.New) == 2 &&
                found.Count(f => f.Kind == FindingKind.Revived) == 3 && found.Count(f => f.Kind == FindingKind.Ghost) == 1,
                "new static/COM entries, resurrected static/COM aliases and missing DLL are distinguished");
            File.WriteAllText(dll, "broken DLL");
            TestHarness.Require(SnapshotGuard.Compare(saved, scanner.Scan()).Single(f => f.Kind == FindingKind.Ghost).Entry.Vendor.InvalidLibrary,
                "invalid DLL is reported without loading it");
            File.Copy(Path.Combine(Environment.SystemDirectory, "shell32.dll"), dll, true);
            using (FileStream truncated = File.OpenWrite(dll))
                truncated.SetLength(4096);
            TestHarness.Require(SnapshotGuard.Compare(saved, scanner.Scan()).Single(f => f.Kind == FindingKind.Ghost).Entry.Vendor.InvalidLibrary,
                "truncated library with intact DOS and PE headers is reported as a ghost");
            string batch = guard.Block(found);
            TestHarness.Require(store.History().Single().RegistryOps.Count == 4 &&
                SnapshotGuard.Compare(saved, scanner.Scan()).All(f => !f.CanBlock), "batch deduplicates aliased and overlapping findings in one transaction");
            TestHarness.Require(store.Undo(batch) && SnapshotGuard.Compare(saved, scanner.Scan()).Count(f => f.CanBlock) == 6 &&
                !gateway.KeyExists(false, Fresh) && gateway.Read(true, Fresh, "").Scalar == "上传到云盘", "one undo restores the entire guard batch");
            MenuIndex partial = scanner.Scan();
            partial.Unreadable.Add(Static);
            try
            {
                guard.Save(partial);
                throw new Exception("Incomplete scan replaced the baseline");
            }
            catch (IOException)
            {
                TestHarness.Require(guard.Load().TimestampUtc == saved.TimestampUtc, "incomplete scan preserves last baseline");
            }
        }

        private static void Migrate(IRegistryGateway gateway, string package, string dir)
        {
            var store = new TransactionStore(gateway, dir);
            var exporter = new ProfileExporter(gateway, store, dir, TargetExe);
            MenuProfile profile = ProfileExporter.Read(package);
            TestHarness.Require(profile.StaticRules.Any(r => r.Path == Static && r.Caption == "审阅(&R)" && r.Shift && r.Hidden) &&
                profile.ClassicMenu == true && profile.Blocked.Single().Clsid == Id && profile.Actions.Count == 7 &&
                !File.ReadAllText(package).Contains("Source"), "portable export contains four rule families without source executable paths");
            TestHarness.Require(!profile.StaticRules.Any(r => r.Verb == "PackageViewer"), "vendor-installed per-user captions do not create empty verbs on the destination");
            TestHarness.Require(!gateway.KeyExists(false, "Classes") && !gateway.KeyExists(true, "Classes"), "destination starts in a new physical hive");
            string tx = exporter.Import(profile);
            string action = ActionRegistrar.VerbPath(2, "review");
            TestHarness.Require(store.History().Single().State == "active" && gateway.Read(false, action + @"\command", "").Scalar ==
                "\"" + TargetExe + "\" --run review \"%V\"" && gateway.Read(false, Static, "Extended") != null &&
                gateway.Read(false, Static, "LegacyDisable") != null && gateway.Read(false, Static, "MUIVerb").Scalar == "审阅(&R)" &&
                gateway.Read(false, WindowsRegistryGateway.Blocked, Id).Scalar == "同步组件", "one import applies every rule and uses the local runner path");
            string again = Path.Combine(dir, "reexport.json");
            exporter.Export(again);
            TestHarness.Require(File.ReadAllText(again) == File.ReadAllText(package), "re-export of fresh destination reproduces every profile field");
            TestHarness.Require(store.Undo(tx) && !gateway.KeyExists(false, "Classes") && !gateway.KeyExists(false, WindowsRegistryGateway.Blocked) &&
                !File.Exists(Path.Combine(dir, "actions.json")), "one undo restores empty registry and absent catalog");
            var registrar = new ActionRegistrar(gateway, store, TargetExe, delegate { });
            var old = profile.Actions.Single(a => a.Id == "review").Copy();
            old.Title = "原有动作";
            string prior = registrar.Save(old);
            tx = exporter.Import(profile);
            store.Undo(prior);
            TestHarness.Require(new ActionCatalog(dir).Load().Single(a => a.Id == "review").Title == "打开校对稿" &&
                gateway.Read(false, action + @"\command", "") != null, "undoing an earlier action preserves the imported definition and registrations");
            store.Undo(tx);
            TestHarness.Require(!gateway.KeyExists(false, "Classes") && !File.Exists(Path.Combine(dir, "actions.json")),
                "last owner releases overlapping registry and catalog changes");
            string broken = Path.Combine(dir, "bad.json");
            File.WriteAllText(broken, "{\"Version\":999}");
            try
            {
                exporter.Import(ProfileExporter.Read(broken));
                throw new Exception("Invalid version accepted");
            }
            catch (InvalidDataException)
            {
                TestHarness.Require(!gateway.KeyExists(false, "Classes"), "invalid package is rejected before any write");
            }

            string catalogFile = Path.Combine(dir, "actions.json");
            var defaults = new ActionCatalog(dir);
            defaults.Save(defaults.Load());
            string original = File.ReadAllText(catalogFile);
            using (FileStream held = new FileStream(catalogFile, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                try
                {
                    exporter.Import(profile);
                    throw new Exception("Locked catalog accepted an atomic replacement");
                }
                catch (IOException)
                {
                    TestHarness.Require(!gateway.KeyExists(false, "Classes") && store.History().Last().State == "undone" &&
                        File.ReadAllText(catalogFile) == original, "catalog commit failure restores all registry writes and retains original action file");
                }
            }
            File.Delete(catalogFile);
            Write(gateway, ClassicMenuService.Key, "", "existing registration");
            var classic = new ClassicMenuService(gateway, store, delegate { });
            string toggle = classic.SetEnabled(true);
            var preference = ProfileExporter.Read(package);
            preference.ClassicMenu = false;
            string disable = exporter.Import(preference);
            TestHarness.Require(gateway.Read(false, ClassicMenuService.Key, "").Scalar == "existing registration" &&
                store.Undo(disable) && classic.Enabled(), "importing a disabled preference restores the underlying registration and is reversible");
            string retain = exporter.Import(profile);
            store.Undo(toggle);
            TestHarness.Require(classic.Enabled() && store.Undo(retain) &&
                gateway.Read(false, ClassicMenuService.Key, "").Scalar == "existing registration",
                "an already enabled imported preference retains ownership across out-of-order undo");
            Write(gateway, ClassicMenuService.Key, "", null);
            for (string path = ClassicMenuService.Key; path != null; path = Path.GetDirectoryName(path))
            {
                gateway.RemoveIfEmpty(path);
                if (path == "Classes")
                    break;
            }
            var fault = new FailOnce(gateway);
            var failed = new TransactionStore(fault, dir);
            try
            {
                new ProfileExporter(fault, failed, dir, TargetExe).Import(profile);
                throw new Exception("Injected failure did not abort import");
            }
            catch (IOException)
            {
                TestHarness.Require(fault.Writes >= 4 && !gateway.KeyExists(false, "Classes") &&
                    !File.Exists(Path.Combine(dir, "actions.json")) && failed.History().Last().State == "undone",
                    "mid-import write failure rolls back prepared cells and the action catalog");
            }
        }

        internal sealed class FailOnce : IRegistryGateway
        {
            private readonly IRegistryGateway inner;
            internal int Writes;
            internal FailOnce(IRegistryGateway inner) { this.inner = inner; }
            public string[] SubKeys(bool machine, string path) { return inner.SubKeys(machine, path); }
            public string[] ValueNames(bool machine, string path) { return inner.ValueNames(machine, path); }
            public bool KeyExists(bool machine, string path) { return inner.KeyExists(machine, path); }
            public RegistryData Read(bool machine, string path, string name) { return inner.Read(machine, path, name); }
            public void RemoveIfEmpty(string path) { inner.RemoveIfEmpty(path); }
            public void Write(string path, string name, RegistryData data)
            {
                if (++Writes == 4)
                    throw new IOException("Injected registry write failure");
                inner.Write(path, name, data);
            }
        }
    }
}
