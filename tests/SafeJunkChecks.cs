using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace RightLoom.Tests
{
    internal static class SafeJunkChecks
    {
        private const string Static = @"Classes\*\shell\SafeDead";
        private const string Zip = @"Classes\SystemFileAssociations\.zip\shell\OldArchive";
        private const string Handlers = @"Classes\Folder\shellex\ContextMenuHandlers\";

        internal static void Run(MenuFixture f)
        {
            string dir = Directory.CreateDirectory(Path.Combine(TestHarness.Sandbox, "cleaner paths")).FullName;
            string exe = Path.Combine(dir, "gone.exe");
            string dead = Path.Combine(dir, "missing.dll");
            string corrupt = Path.Combine(dir, "damaged.dll");
            string good = Path.Combine(TestHarness.Sandbox, "Fixture Vendor.dll");
            string system = Path.Combine(Environment.SystemDirectory, "absent-fixture.exe");
            File.WriteAllText(corrupt, "broken DOS header");
            string dllId = Guid.NewGuid().ToString("B").ToUpperInvariant();
            string corruptId = Guid.NewGuid().ToString("B").ToUpperInvariant();
            string absentId = Guid.NewGuid().ToString("B").ToUpperInvariant();
            string goodId = Guid.NewGuid().ToString("B").ToUpperInvariant();
            string package = Guid.NewGuid().ToString("B").ToUpperInvariant();
            string registered = Guid.NewGuid().ToString("B").ToUpperInvariant();
            string blocked = Guid.NewGuid().ToString("B").ToUpperInvariant();
            string packageOnly = Guid.NewGuid().ToString("B").ToUpperInvariant();
            string systemDll = Guid.NewGuid().ToString("B").ToUpperInvariant();
            string pe = Guid.NewGuid().ToString("B").ToUpperInvariant();
            string validPe = Path.Combine(dir, "valid-image.dll");
            File.Copy(TestHarness.Shipped, validPe);
            var seeds = new List<RegistryOp> {
                Command(Static, exe), Command(Zip, exe),
                MenuFixture.Set(Handlers + "LostServer", "", dllId),
                MenuFixture.Set(@"Classes\CLSID\" + dllId + @"\InprocServer32", "", dead),
                MenuFixture.Set(Handlers + "BadServer", "", corruptId),
                MenuFixture.Set(@"Classes\CLSID\" + corruptId + @"\InprocServer32", "", corrupt),
                MenuFixture.Set(Handlers + "  Uninstalled", "", absentId),
                MenuFixture.Set(@"Classes\Directory\shellex\ContextMenuHandlers\SameLostServer", "", dllId),
                MenuFixture.Set(Handlers + "FileSyncEx", "", goodId),
                MenuFixture.Set(Handlers + "WorkFolders", "", goodId),
                MenuFixture.Set(Handlers + "Sharing", "", goodId),
                MenuFixture.Set(@"Classes\CLSID\" + goodId + @"\InprocServer32", "", good),
                MenuFixture.Set(Handlers + "Packaged", "", package),
                MenuFixture.Set(@"Classes\PackagedCom\ClassIndex\" + package, "", "Package"),
                MenuFixture.Set(Handlers + "PackageWithoutIndex", "", packageOnly),
                MenuFixture.Set(@"Classes\PackagedCom\Package\Fixture\Class\" + packageOnly, "DllPath", "fixture.dll"),
                MenuFixture.Set(Handlers + "SystemDirectory", "", systemDll),
                MenuFixture.Set(@"Classes\CLSID\" + systemDll + @"\InprocServer32", "", Path.Combine(Environment.SystemDirectory, "absent-fixture.dll")),
                MenuFixture.Set(Handlers + "ValidImage", "", pe),
                MenuFixture.Set(@"Classes\CLSID\" + pe + @"\InprocServer32", "", validPe),
                MenuFixture.Set(Handlers + "Registered", "", registered),
                MenuFixture.Set(@"Classes\CLSID\" + registered, "", "No in-process DLL"),
                MenuFixture.Set(Handlers + "ExternalBlock", "", blocked),
                MenuFixture.Set(WindowsRegistryGateway.Blocked, blocked, "machine blocked"),
                Command(@"Classes\*\shell\Protected", system),
                MenuFixture.Set(@"Classes\*\shell\PathCommand\command", "", "cmd.exe /c exit"),
                Command(@"Classes\*\shell\Delegated", exe),
                MenuFixture.Set(@"Classes\*\shell\Delegated\command", "DelegateExecute", ""),
                Command(@"Classes\*\shell\Cascade", exe),
                MenuFixture.Set(@"Classes\*\shell\Cascade", "SubCommands", ""),
                Command(@"Classes\*\shell\Explorer", exe),
                MenuFixture.Set(@"Classes\*\shell\Explorer", "ExplorerCommandHandler", registered),
                MenuFixture.Set(@"Classes\*\shell\Ambiguous\command", "", exe + " %1"),
                Command(@"Classes\*\shell\Relative", @"Z:unknown.exe"),
                Command(@"Classes\*\shell\UnknownVariable", @"%RIGHTLOOM_NEVER_DEFINED%\bad.exe")
            };
            seeds.Add(Command(@"Classes\*\shell\MalformedCommand", dir + @"\<bad>|app.exe"));
            seeds.Add(MenuFixture.Set(Handlers + "MalformedServer", "", MenuFixture.OddId));
            seeds.Add(MenuFixture.Set(@"Classes\CLSID\" + MenuFixture.OddId + @"\InprocServer32", "", MenuFixture.DirtyServer));
            TestHarness.Require(Path.GetInvalidPathChars().All(c => !SafeJunkCleaner.FixedLocal(dir + "\\" + c + "app.exe")),
                "every invalid path character is rejected before drive inspection");
            f.Machine.Apply("junk fixtures", seeds);
            string user = @"Classes\DesktopBackground\shell\UserDead";
            f.User.Apply("user fixture", new[] { Command(user, exe), MenuFixture.Set(user, "Icon", "test,3") });
            var cleaner = new SafeJunkCleaner(f.Gateway, f.User);
            string before = f.Snapshot();
            var found = cleaner.Scan();
            TestHarness.Require(!found.Any(i => i.Entry.Path.EndsWith("MalformedCommand") || i.Entry.Path.EndsWith("MalformedServer")),
                "malformed command and DLL paths never qualify as evidence for cleanup");
            TestHarness.Require(found.Count == 7 && found.Count(i => i.Kind == SafeJunkKind.OrphanedStaticCommand) == 3 &&
                found.Count(i => i.Kind == SafeJunkKind.BrokenComHandler) == 3 &&
                found.Count(i => i.Kind == SafeJunkKind.DanglingClsidHandler) == 1,
                "only three dead executables, missing/corrupt DLL references and one unregistered CLSID qualify");
            TestHarness.Require(found.Any(i => i.Entry.Path == Zip && i.Reason.Contains(exe)) &&
                found.Any(i => i.Reason.Contains(corrupt)) && found.Any(i => i.Reason.Contains(absentId)) &&
                f.Snapshot() == before, "scan explains disk or registry evidence and changes neither hive");
            TestHarness.Require(!found.Any(i => new[] { "Sharing", "WorkFolders", "FileSyncEx", "PathCommand", "Delegated",
                "Cascade", "Explorer", "Registered", "Packaged", "ExternalBlock", "Protected", "Ambiguous" }
                .Contains(Path.GetFileName(i.Entry.Path))), "healthy and protected registrations are excluded");
            TestHarness.Require(!SafeJunkCleaner.FixedLocal(@"\\server\share\missing.exe") &&
                !SafeJunkCleaner.FixedLocal(@"\\?\C:\missing.exe") && !SafeJunkCleaner.FixedLocal(@"C:missing.exe"),
                "UNC, device and drive-relative paths cannot qualify");
            int count = f.User.History().Count;
            string tx = cleaner.CleanAll(found.Concat(found));
            var history = f.User.History();
            TestHarness.Require(history.Count == count + 1 && history.Last().RegistryOps.Count == 6 &&
                history.Last().Summary == "一键清理安全残留（6 项规则 / 覆盖 7 处注册）" && cleaner.Scan().Count == 0, "one batch hides all findings and deduplicates shared CLSIDs");
            TestHarness.Require(f.Gateway.Read(false, Static, "LegacyDisable") != null &&
                f.Gateway.Read(true, Static, "LegacyDisable") == null && f.Gateway.Read(false, user, "Icon").Scalar == "test,3",
                "machine keys and unrelated user values survive cleanup");
            TestHarness.Require(cleaner.CleanAll(found) == null && f.User.History().Count == count + 1 &&
                f.User.Undo(tx) && f.Snapshot() == before, "repeat is a no-op and one undo restores typed values and key trees exactly");
            var single = cleaner.CleanAll(found.Where(i => i.Entry.Com != null && i.Entry.Com.Id == absentId));
            TestHarness.Require(f.User.History().Last().Summary == "一键清理安全残留（1 项）" &&
                f.Gateway.Read(false, WindowsRegistryGateway.Blocked, absentId).Scalar == "Uninstalled" &&
                f.User.Undo(single), "single cleanup keeps compact summary and trims the block description");
            var fault = new GuardAndProfileChecks.FailOnce(f.Gateway);
            var failedStore = new TransactionStore(fault, Path.Combine(dir, "journal"));
            try
            {
                new SafeJunkCleaner(fault, failedStore).CleanAll(found);
                throw new InvalidOperationException("Expected fourth batch write to fail.");
            }
            catch (IOException)
            {
                TestHarness.Require(failedStore.History().Single().State == "undone" && f.Snapshot() == before,
                    "failure after three cleaner writes rolls back the entire batch");
            }
            File.Copy(good, corrupt, true);
            File.WriteAllText(exe, "repaired");
            var repaired = found.Where(i => i.Entry.IsCom ? i.Entry.Com.Id == corruptId : true);
            TestHarness.Require(cleaner.CleanAll(repaired) == null && f.Snapshot() == before,
                "files repaired between preview and confirmation are left alone");
        }

        private static RegistryOp Command(string key, string executable)
        {
            return RegistryOp.Set(key + @"\command", "", ActionRunner.Quote(executable) + " \"%1\"", RegistryValueKind.ExpandString);
        }
    }
}
