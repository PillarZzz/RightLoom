using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace RightLoom.Tests
{
    internal sealed class MenuFixture
    {
        internal const string Verb = @"Classes\AllFilesystemObjects\shell\Shared";
        internal const string Handler = @"Classes\*\shellex\ContextMenuHandlers\Fixture";
        internal const string Id = "{07F1E068-C5B8-44DF-8F98-C9811A22F8C8}";
        internal const string Third = "{1291484C-D981-4FD5-93C3-D0D314DA5C0F}";
        internal const string Missing = "{1CC4489F-FCAC-4E42-BF2A-91AB5415DB51}";
        internal readonly WindowsRegistryGateway Gateway;
        internal readonly TransactionStore User;
        internal readonly TransactionStore Machine;
        internal readonly RegistryScanner Scanner;

        internal MenuFixture(string journalDirectory = null)
        {
            Gateway = WindowsRegistryGateway.ForSession();
            string prefix = @"Software\RightLoom.Test." + TestHarness.Token;
            if (Gateway.HkcuRootPrefix != prefix + @"\User" || Gateway.HklmRootPrefix != prefix + @"\Machine")
                throw new InvalidOperationException("Invalid fixture registry prefix.");
            var machine = new WindowsRegistryGateway(Gateway.HklmRootPrefix, Gateway.HklmRootPrefix, RegistryHive.CurrentUser);
            User = new TransactionStore(Gateway, Path.Combine(journalDirectory ?? TestHarness.Sandbox, "seed-user"));
            Machine = new TransactionStore(machine, Path.Combine(journalDirectory ?? TestHarness.Sandbox, "seed-machine"));
            Scanner = new RegistryScanner(Gateway);
            string dll = Path.Combine(TestHarness.Sandbox, "Fixture Vendor.dll");
            Machine.Apply("machine fixtures", new[]
            {
                Set(Verb, "", "Machine default"),
                Set(Verb, "MUIVerb", "Machine title"),
                Set(Verb, "Position", "Top"),
                Set(Verb, "Icon", "shell32.dll,4"),
                Set(Verb, "SubCommands", "open;print"),
                Set(Verb, "MultiSelectModel", "Player"),
                Set(Verb + @"\command", "", ActionRunner.Quote(typeof(App).Assembly.Location) + " --run copy-path-no-quotes \"%1\""),
                Set(@"Classes\*\shell\FileOnly", "", "用记事本打开"),
                Set(@"Classes\Folder\shell\FolderOnly", "", "Folder"),
                Set(@"Classes\Directory\shell\DirectoryOnly", "Extended", ""),
                Set(@"Classes\Directory\Background\shell\Wall", "MUIVerb", "@shell32.dll,-21769"),
                Set(@"Classes\DesktopBackground\shell\Desk", "LegacyDisable", ""),
                Set(@"Classes\Drive\shell\Disk", "ProgrammaticAccessOnly", ""),
                Set(@"Classes\Drive\shell\Disk\command", "DelegateExecute", Id),
                Set(Handler, "", Id),
                Set(@"Classes\Drive\shellex\ContextMenuHandlers\" + Id, "", ""),
                Set(@"Classes\Directory\shellex\ContextMenuHandlers\ThirdParty", "", Third),
                Set(@"Classes\Folder\shellex\ContextMenuHandlers\Ghost", "", Missing),
                Set(@"Classes\CLSID\" + Id, "", "System handler"),
                RegistryOp.Set(@"Classes\CLSID\" + Id + @"\InprocServer32", "",
                    "\"%SystemRoot%\\System32\\shell32.dll\" /unused", RegistryValueKind.ExpandString),
                Set(@"Classes\CLSID\" + Third + @"\InprocServer32", "", dll + " /argument"),
                Set(@"Classes\CLSID\" + Missing + @"\InprocServer32", "", Path.Combine(TestHarness.Sandbox, "gone.dll")),
                Set(WindowsRegistryGateway.Blocked, Missing, "Machine policy")
            });
            User.Apply("user fixtures", new[]
            {
                Set(Verb, "MUIVerb", "复制路径（无引号）（&f）"),
                Set(@"Classes\CLSID\" + Id, "", "发送到"),
                Set(WindowsRegistryGateway.Blocked, Third, "External block")
            });
        }

        internal const string OddName = "odd/verb\"<>|";
        internal const string OddVerb = @"Classes\*\shell\" + OddName;
        internal const string OddHandler = @"Classes\*\shellex\ContextMenuHandlers\handler-" + OddName;
        internal const string OddId = "{CD832C35-B853-48E1-8D2E-75456A0DB871}";
        internal const string DirtyServer = "C:\\broken\"|server\u0001.dll";

        internal string SeedMalformed()
        {
            return User.Apply("malformed registrations", new[] {
                Set(OddVerb, "MUIVerb", "Fixture command"),
                Set(OddVerb + @"\command", "", @"C:\<bad>|app.exe"),
                Set(OddHandler, "", OddId),
                Set(@"Classes\CLSID\" + OddId + @"\InprocServer32", "", DirtyServer)
            });
        }

        internal static RegistryOp Set(string key, string name, string value)
        {
            return RegistryOp.Set(key, name, value, RegistryValueKind.String);
        }

        internal string Snapshot()
        {
            List<string> parts = new List<string>();
            foreach (bool machine in new[] { false, true })
            {
                Append(parts, machine, WindowsRegistryGateway.Classes);
                Append(parts, machine, WindowsRegistryGateway.Blocked);
                string parent = WindowsRegistryGateway.Blocked;
                while (parent.Contains("\\"))
                {
                    parent = parent.Substring(0, parent.LastIndexOf('\\'));
                    parts.Add(parent + "=" + Gateway.KeyExists(machine, parent));
                }
            }
            return String.Join("\n", parts);
        }

        private void Append(List<string> parts, bool machine, string path)
        {
            if (!Gateway.KeyExists(machine, path))
                return;
            parts.Add((machine ? "M " : "U ") + path);
            foreach (string name in Gateway.ValueNames(machine, path).OrderBy(s => s, StringComparer.Ordinal))
            {
                RegistryData value = Gateway.Read(machine, path, name);
                parts.Add(name + "|" + value.Kind + "|" + (value.Strings == null ? value.Scalar : String.Join("\0", value.Strings)));
            }
            foreach (string sub in Gateway.SubKeys(machine, path).OrderBy(s => s, StringComparer.Ordinal))
                Append(parts, machine, path + "\\" + sub);
        }
    }

    internal static class ScannerChecks
    {
        internal static void Run(MenuFixture fixture)
        {
            Action<bool, string> check = TestHarness.Require;
            check(MnemonicParser.Extract("A&&B &&&c &D") == 'C' && MnemonicParser.Extract("&&F &文 &") == null,
                "first unescaped ASCII mnemonic, including odd ampersand runs");
            check(MnemonicParser.Display("复制路径（无引号）(&F)") == "复制路径（无引号）" &&
                MnemonicParser.Extract("操作（&9）") == '9', "localized and full-width mnemonic suffixes");
            check(MnemonicParser.Rewrite("R&&D &Copy(&X)", 'y') == "R&&D Copy(&Y)" &&
                MnemonicParser.Rewrite("R&&D（&Y）", null) == "R&&D" &&
                MnemonicParser.Display("R&&D") == "R&D", "replace, remove and preserve literal ampersands");

            Malformed(fixture);
            string before = fixture.Snapshot();
            MenuIndex index = fixture.Scanner.ScanAsync().GetAwaiter().GetResult();
            check(index.Unreadable.Count == 0 && before == fixture.Snapshot(), "background scanning is read-only");
            var entries = index.Entries;
            CheckScene(entries, MenuScene.AllFiles, "Shared", "FileOnly", "Fixture");
            CheckScene(entries, MenuScene.Folders, "Shared", "FolderOnly", "DirectoryOnly", "ThirdParty", "Ghost");
            CheckScene(entries, MenuScene.DirectoryBackground, "Wall");
            CheckScene(entries, MenuScene.DesktopBackground, "Wall", "Desk");
            CheckScene(entries, MenuScene.Drives, "Disk", MenuFixture.Id);
            MenuEntry shared = entries.Single(e => e.Path == MenuFixture.Verb);
            check(shared.UserKey && shared.MachineKey && shared.Title == "复制路径（无引号）" && shared.Badge == "F" &&
                shared.BuiltInAction && shared.Command.Contains("--run copy-path-no-quotes") && shared.MachineCommand && shared.Position == "Top" &&
                shared.Icon == "shell32.dll,4" && shared.SubCommands == "open;print" && shared.MultiSelectModel == "Player",
                "merged static metadata, user MUIVerb and inherited machine command");
            string localized = NativeMethods.ResolveTitle("@shell32.dll,-21769");
            check(!String.IsNullOrWhiteSpace(localized) && !localized.StartsWith("@") &&
                entries.Single(e => e.Scope == @"Directory\Background").Title == localized, "resolve actual shell32 localized resource");
            check(entries.Any(e => e.Title == "用记事本打开" && e.Active) && entries.Any(e => e.Title == "DirectoryOnly" && e.Shift) &&
                entries.Any(e => e.Title == "Desk" && e.Hidden) && entries.Any(e => e.Programmatic && e.DelegateExecute == MenuFixture.Id),
                "default title, verb fallback, programmatic, hidden, delegated and Shift states");
            MenuEntry handler = entries.Single(e => e.Path == MenuFixture.Handler);
            var vendor = handler.Vendor;
            check(handler.Title == "发送到" && vendor.Microsoft && !vendor.Missing && vendor.Product.Length > 0 &&
                vendor.Description.Length > 0 && String.Equals(vendor.Path, Path.Combine(Environment.SystemDirectory, "shell32.dll"),
                StringComparison.OrdinalIgnoreCase), "CLSID user override, environment expansion and real shell32 version information");
            check(index.Related(handler).Count() == 2 && index.Related(handler).All(e => e.Com == handler.Com && e.Vendor == vendor),
                "shared CLSID and disk metadata cached across scenes");
            var third = entries.Single(e => e.IsCom && e.Com.Id == MenuFixture.Third);
            check(!third.Vendor.Microsoft && !third.Ghost && third.Vendor.Company == "Loom Fixture Software" &&
                third.UserBlocked && !third.MachineBlocked, "third-party version metadata, unquoted path with spaces, user block");
            check(entries.Any(e => e.Ghost && e.MachineBlocked && !e.CanToggle), "missing DLL and machine-level COM block");
            string broken = Path.Combine(TestHarness.Sandbox, "broken.dll");
            File.WriteAllText(broken, "Not a Windows library");
            fixture.User.Apply("invalid server", new[] { MenuFixture.Set(@"Classes\CLSID\" + MenuFixture.Missing + @"\InprocServer32", "", broken) });
            check(fixture.Scanner.Scan().Entries.Any(e => e.Ghost && e.Vendor.InvalidLibrary && !e.Vendor.Missing),
                "refreshed index detects a present but invalid DLL without loading it");
        }

        private static void Malformed(MenuFixture fixture)
        {
            string tx = fixture.SeedMalformed();
            try
            {
                MenuIndex index = fixture.Scanner.Scan();
                TestHarness.Require(index.Unreadable.Count == 0 &&
                    index.Entries.Single(e => e.Path == MenuFixture.OddVerb).Command == @"C:\<bad>|app.exe" &&
                    index.Entries.Single(e => e.Path == MenuFixture.OddHandler).Com.Id == MenuFixture.OddId,
                    "scan preserves registry punctuation and malformed command and COM entries");
                var resolver = new ClsidResolver(new MergedRegistry(fixture.Gateway), new VendorIdentifier());
                ComRegistration registration = resolver.Resolve(MenuFixture.OddId);
                TestHarness.Require(registration.Server.Unreadable && registration.Server.Path == MenuFixture.DirtyServer,
                    "malformed COM server remains inspectable without resolving a managed assembly");
                string file = Path.Combine(TestHarness.Sandbox, "punctuation.json");
                new ProfileExporter(fixture.Gateway, fixture.User, TestHarness.Sandbox, TestHarness.Shipped).Export(file);
                TestHarness.Require(ProfileExporter.Read(file).StaticRules.Any(r => r.Verb == MenuFixture.OddName),
                    "exported rule preserves the exact registry key name");
                foreach (Exception error in new Exception[] { new ArgumentException(), new NotSupportedException(), new PathTooLongException() })
                    RegistryScanner.ReadBranch(index, MenuFixture.OddVerb, delegate { throw error; });
                TestHarness.Require(index.Unreadable.Count == 3 && index.Unreadable.All(s => s.StartsWith(MenuFixture.OddVerb)),
                    "each rejected registry read records its source path");
            }
            finally { fixture.User.Undo(tx); }
        }

        private static void CheckScene(List<MenuEntry> entries, MenuScene scene, params string[] expected)
        {
            var actual = entries.Where(e => (e.Scenes & scene) != 0).Select(e => Path.GetFileName(e.Path)).ToList();
            TestHarness.Require(actual.Count == expected.Length && !expected.Except(actual).Any(), "exact scene membership: " + scene);
        }
    }
}
