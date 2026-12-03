using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace RightLoom.Tests
{
    internal static class LiveMenuChecks
    {
        private const string Modern = "{1C67F369-A0EC-42F7-920E-AE5BDAE90BA8}";
        private const string Classic = "{DCA81F5F-E655-4D5F-AAA9-C45628B1FF73}";

        internal static void Run(MenuFixture f)
        {
            MalformedMenus(f);
            AttributionHints();
            var png = ProbeTarget.Preset("png");
            var zip = ProbeTarget.Preset("zip");
            const string package = "Microsoft.MenuFixture_1.0.0.0_x64__fixture";
            string directory = Directory.CreateDirectory(Path.Combine(TestHarness.Sandbox, "package")).FullName;
            File.WriteAllText(Path.Combine(directory, "AppxManifest.xml"),
                "<Package><Extension Category='windows.fileExplorerContextMenus'><ItemType Type='.png'><Verb Clsid='" +
                Modern + "'/></ItemType></Extension></Package>");
            f.Machine.Apply("association fixtures", new[] {
                MenuFixture.Set(@"Classes\.png", "", "Machine.Picture"),
                MenuFixture.Set(@"Classes\Machine.Picture\shell\MachineOnly", "", "Machine association"),
                MenuFixture.Set(@"Classes\.png", "PerceivedType", "image"),
                MenuFixture.Set(@"Classes\.png\shell\Direct", "", "PNG 专属"),
                MenuFixture.Set(@"Classes\SystemFileAssociations\.png\shell\Rotate", "", "旋转"),
                MenuFixture.Set(@"Classes\SystemFileAssociations\image\shell\Background", "", "设为背景"),
                MenuFixture.Set(@"Classes\SystemFileAssociations\image\shellex\ContextMenuHandlers\ImageTool", "", Classic),
                MenuFixture.Set(@"Classes\CLSID\" + Classic + @"\InprocServer32", "", Path.Combine(TestHarness.Sandbox, "Fixture Vendor.dll")),
                MenuFixture.Set(@"Classes\PackagedCom\ClassIndex\" + Modern + "\\" + package, "ActivatableClassId", "Demo"),
                MenuFixture.Set(@"Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages\" +
                    package, "PackageRootFolder", directory),
                MenuFixture.Set(@"Classes\.zip", "", "Fixture.Archive"),
                MenuFixture.Set(@"Classes\Fixture.Archive\shell\Extract", "", "全部解压缩"),
                MenuFixture.Set(@"Classes\Fixture.Archive\shell\Auto", "", "自动解压")
            });
            f.User.Apply("user overrides", new[] {
                MenuFixture.Set(@"Classes\.png", "", "Fixture.Picture"),
                MenuFixture.Set(@"Classes\Fixture.Picture\shell\Shift", "Extended", ""),
                MenuFixture.Set(@"Classes\Choice.Picture\shell\Chosen", "", "用户首选")
            });
            string choice = WindowsRegistryGateway.FileExts + @".png\UserChoice";
            using (var root = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64))
            using (var key = root.CreateSubKey(f.Gateway.HkcuRootPrefix + "\\" + choice))
                key.SetValue("ProgId", "Choice.Picture");
            var types = new FileTypeScanner(f.Gateway);
            var entries = types.Scan(".png").Entries;
            TestHarness.Require(entries.Count == 6 && entries.Any(e => e.Scope == "Choice.Picture") &&
                entries.Any(e => e.Scope == "Fixture.Picture") && !entries.Any(e => e.Scope == "Machine.Picture") &&
                entries.Any(e => e.IsCom && e.Com.Id == Classic), "merged extension, ProgID, UserChoice and both association scopes");
            try
            {
                f.Gateway.Write(choice, "ProgId", null);
                throw new Exception("UserChoice accepted a write");
            }
            catch (ArgumentException) { TestHarness.Require(types.ClassFor(png) == "Choice.Picture", "UserChoice stays read-only"); }

            var probe = new ProbeResult();
            probe.Items.Add(ProbeItem.Create("剪切(&T)", "cut", false, 0));
            probe.Items.Add(new ProbeItem { IsSeparator = true, RawText = "", DisplayName = "", Position = 1 });
            probe.Items.Add(ProbeItem.Create("向右旋转(&T)", "Rotate", false, 2));
            probe.Items.Add(ProbeItem.Create("上传至ima知识库(&U)", "", false, 3));
            probe.Items.Add(ProbeItem.Create("使用ima解读", "", true, 4));
            probe.Items.Add(ProbeItem.Create("询问助手", Modern.ToLowerInvariant(), false, 5));
            probe.Attributions.Add(new ProbeAttribution { Clsid = Classic, Labels = new[] { "上传至ima知识库", "使用ima解读" } });
            var builder = new LiveMenuBuilder(f.Gateway);
            var fallback = builder.BuildRegistryFallback(png, "探测超时");
            var registration = fallback.VisibleItems.Single(r => r.RegistryEntry.Scope == "Choice.Picture");
            TestHarness.Require(fallback.Notice.Contains("实时探测超时") && registration.CanToggle && registration.CanEditKey &&
                fallback.SuppressedItems.Any(r => r.RegistryEntry.Shift) &&
                fallback.VisibleItems.Concat(fallback.SuppressedItems).Select(r => r.RegistryEntry.Path)
                    .OrderBy(p => p).SequenceEqual(types.ForTarget(png).Entries.Select(e => e.Path).OrderBy(p => p)),
                "timeout fallback retains every applicable registry entry, edit controls and suppressed rows");
            var doc = builder.Build(png, probe);
            var rows = doc.VisibleItems;
            TestHarness.Require(rows.Count == 6 && rows[1].IsSeparator && !rows[1].CanToggle &&
                !rows[0].CanShift && !rows[0].CanEditKey && rows[0].VendorDisplay == "Windows 内置", "ordered separators and read-only shell commands");
            TestHarness.Require(rows[2].CanShift && rows[2].CanEditKey && rows[2].RegistryEntry.Scope == @"SystemFileAssociations\.png" &&
                doc.HotkeySlots.Length == 26 && doc.HotkeySlots[19].State == HotkeyState.Conflict &&
                doc.HotkeySlots[18].State == HotkeyState.Free, "PNG rotation and Cut occupy T only on this target");
            TestHarness.Require(rows[3].RegistryEntry.IsCom && rows[3].TargetClsid == Classic && rows[4].IsSubMenu &&
                rows[4].Kind == LiveMenuKind.ClassicComHandler && rows[4].SiblingLabels.SequenceEqual(probe.Attributions[0].Labels) &&
                rows[3].VendorDisplay == "Loom Fixture Software · COM 扩展", "two localized labels share one DLL owner");
            TestHarness.Require(probe.Items[5].IsModernCommand && probe.Items[5].OwnerClsid == Modern &&
                rows[5].Kind == LiveMenuKind.Win11ModernExtension && rows[5].CanToggle && !rows[5].CanEditKey &&
                rows[5].VendorDisplay == "Microsoft · Win11 现代扩展", "braced verb resolves packaged command and publisher");
            TestHarness.Require(doc.SuppressedItems.Any(r => r.RegistryEntry != null && r.RegistryEntry.Shift), "Shift registration remains recoverable");

            var system = new ProbeResult();
            foreach (string verb in new[] { "OpenAs","Windows.Share","Windows.ModernShare","PreviousVersions","sendto" })
                system.Items.Add(ProbeItem.Create("系统命令",verb,false,system.Items.Count));
            foreach (string title in new[] { "发送到(&N)","Send to" })
                system.Items.Add(ProbeItem.Create(title,"",true,system.Items.Count));
            var builtins = builder.Build(png,system).VisibleItems;
            TestHarness.Require(builtins.Count == 7 && builtins.All(r => r.Kind == LiveMenuKind.SystemBuiltin &&
                r.VendorDisplay == "Windows 内置" && !r.CanToggle),"Windows verbs and localized Send to submenus are built in");

            var archive = new ProbeResult();
            archive.Items.Add(ProbeItem.Create("剪切(&T)", "cut", false, 0));
            archive.Items.Add(ProbeItem.Create("全部解压缩(&T)...", "Extract", false, 1));
            archive.Items.Add(ProbeItem.Create("发送(&S)", "sendto", true, 2));
            archive.Items.Add(ProbeItem.Create("自动解压(&S)", "Auto", false, 3));
            var zipped = builder.Build(zip, archive);
            var extract = zipped.VisibleItems.Single(r => r.MenuCaption == "全部解压缩(T)...");
            TestHarness.Require(extract.VendorDisplay == "Windows 内置" && !extract.CanToggle && !extract.CanEditKey,
                "ZIP Extract remains a built-in even when a static verb has the same name");
            TestHarness.Require(zipped.HotkeySlots[18].State == HotkeyState.Conflict && zipped.HotkeySlots[19].State == HotkeyState.Conflict &&
                zipped.VisibleItems[3].RegistryEntry.Scope == "Fixture.Archive", "ZIP has its own S and T conflicts");

            var messy = new ProbeResult();
            var separator = new ProbeItem { IsSeparator = true };
            messy.Items.AddRange(new[] { separator, new ProbeItem(), archive.Items[0], separator,
                ProbeItem.Create("   ", "", false, 3), separator, archive.Items[1], separator, separator });
            var clean = builder.Build(zip, messy);
            TestHarness.Require(clean.VisibleItems.Select(r => r.DisplayName).SequenceEqual(new[] { "剪切", null, "全部解压缩..." }) &&
                clean.VisibleItems[1].IsSeparator && clean.HotkeySlots['T'-'A'].Owners.Count == 2,
                "blank COM rows and redundant dividers disappear without disturbing menu order or keys");

            var overrides = new OverrideEngine(f.Gateway, f.User, delegate { });
            string before = f.Snapshot();
            string fallbackChange = overrides.SetStaticHidden(registration.RegistryEntry, true);
            TestHarness.Require(builder.BuildRegistryFallback(png, "探测超时").SuppressedItems.Any(r =>
                r.RegistryEntry.Path == registration.RegistryEntry.Path && r.CanToggle) &&
                f.User.Undo(fallbackChange) && f.Snapshot() == before,
                "a fallback switch hides its real registration and the transaction restores it");
            string tx = overrides.SetClsidBlocked(Modern.ToLowerInvariant(), "询问助手", true);
            var cold = new LiveMenuBuilder(f.Gateway);
            var stale = builder.Build(png,probe);
            TestHarness.Require(!stale.VisibleItems.Any(r => r.TargetClsid == Modern) &&
                stale.SuppressedItems.Count(r => r.TargetClsid == Modern) == 1,
                "a stale Explorer menu cannot turn a blocked switch back on");
            var hidden = cold.Build(png, new ProbeResult()).SuppressedItems.Single(r => r.TargetClsid == Modern);
            TestHarness.Require(hidden.CanToggle && hidden.DisplayName == "询问助手" &&
                !cold.Build(zip, archive).SuppressedItems.Any(r => r.TargetClsid == Modern), "cold-start recovery uses package target, not global blocked list");
            string restored = overrides.SetClsidBlocked(Modern, "询问助手", false);
            TestHarness.Require(f.Gateway.Read(false, WindowsRegistryGateway.Blocked, Modern) == null &&
                f.User.Undo(restored) && f.User.Undo(tx) && f.Snapshot() == before, "direct CLSID restore and undo preserve both hives");

            const string both = @"Classes\Fixture.Picture\shell\Shift";
            string markers = f.User.Apply("dual-marker fixture", new[] { MenuFixture.Set(both,"LegacyDisable","original") });
            var dormant = builder.Build(png,probe).SuppressedItems.Single(r => r.RegistryEntry != null && r.RegistryEntry.Path == both);
            string snapshot = f.Snapshot();
            int transactions = f.User.History().Count;
            overrides.RestoreMenuItem(dormant);
            var last = f.User.History().Last();
            TestHarness.Require(transactions + 1 == f.User.History().Count && last.RegistryOps.Count == 2 &&
                !dormant.RegistryEntry.Hidden && !dormant.RegistryEntry.Shift && f.User.Undo(last.TransactionId) &&
                f.Snapshot() == snapshot,"one restore switch clears both user suppression markers in one reversible transaction");
            f.User.Undo(markers);

            string custom = Path.Combine(TestHarness.Sandbox, "实际 文件.other");
            File.WriteAllText(custom, "preserve this content");
            var target = ProbeTarget.FromPath(custom);
            using (var client = new ProbeClient(TestHarness.Shipped))
                TestHarness.Require(target.Extension == ".other" && target.CustomPath == custom &&
                    client.Read(target, false).Live && File.ReadAllText(custom) == "preserve this content",
                    "custom file is probed in place and survives cleanup");
            TestHarness.Require(new[] { "txt", "png", "zip", "pdf", "folder", "dir-bg", "desktop-bg", "drive" }.Select(ProbeTarget.Preset)
                .Count() == 8, "all preset names are accepted");
        }

        private static void MalformedMenus(MenuFixture f)
        {
            string tx = f.SeedMalformed();
            try
            {
                var target = ProbeTarget.Preset("png");
                var index = new FileTypeScanner(f.Gateway).ForTarget(target);
                var handler = index.Entries.Single(e => e.Path == MenuFixture.OddHandler);
                TestHarness.Require(index.Unreadable.Count == 0 && !HandlerAttribution.Eligible(handler),
                    "file target keeps malformed COM registration and excludes it from attribution");
                var probe = new ProbeResult();
                probe.Items.Add(ProbeItem.Create("Observed(&Q)", MenuFixture.OddName, false, 0));
                var menu = new LiveMenuBuilder(f.Gateway).Build(target, probe);
                TestHarness.Require(menu.VisibleItems.Single().RegistryEntry.Path == MenuFixture.OddVerb,
                    "live verb matches a punctuated key even with a different observed title");
                var slots = new HotkeyMatrixBuilder(target.Scene, new ProbeOutcome(probe, "live"), index).Build();
                TestHarness.Require(slots['Q' - 'A'].Owners.Single().Entry.Path == MenuFixture.OddVerb,
                    "hotkey owner retains the exact key for a punctuated verb");
            }
            finally { f.User.Undo(tx); }
        }

        private static void AttributionHints()
        {
            string system = Path.Combine(Environment.SystemDirectory, "shell32.dll");
            string root = Directory.CreateDirectory(Path.Combine(TestHarness.Sandbox, @"Program Files\PowerToys")).FullName;
            string desktop = Path.Combine(root, "PowerRenameExt.dll");
            File.Copy(system, desktop);
            var vendors = new VendorIdentifier();
            var entry = new MenuEntry { Scope = "*", Vendor = vendors.Identify(desktop) };
            entry.Com = new ComRegistration { Id = Classic, Server = entry.Vendor };
            TestHarness.Require(entry.Com.VendorName == "Microsoft" && HandlerAttribution.Eligible(entry),
                "Microsoft desktop DLL in the private Program Files directory participates in attribution");
            var builtin = new MenuEntry { Vendor = vendors.Identify(system) };
            builtin.Com = new ComRegistration { Id = Classic, Server = builtin.Vendor };
            TestHarness.Require(!HandlerAttribution.Eligible(builtin), "Microsoft Windows system DLL is excluded");

            builtin.Vendor.Path = MenuFixture.DirtyServer;
            TestHarness.Require(!HandlerAttribution.Eligible(builtin),
                "invalid path during Microsoft handler attribution is ineligible");

            var candidates = new List<MenuEntry> { entry };
            var labels = new HashSet<string> { "共享", "文本专属" };
            var hints = new HandlerHints();
            int queries = 0;
            Func<string,ProbeAttribution> query = id =>
            {
                System.Threading.Interlocked.Increment(ref queries);
                return new ProbeAttribution { Clsid = id, Labels = labels.ToArray() };
            };
            hints.Collect(candidates, labels, new ProbeResult(), query);
            labels.Remove("文本专属");
            var next = new ProbeResult();
            hints.Collect(candidates, labels, next, query);
            TestHarness.Require(queries == 1 && next.Attributions.Single().Labels.SequenceEqual(labels),
                "another preset reuses only shared labels actually present in its own menu");
            var specific = new MenuEntry { Scope = ".png", Com = new ComRegistration { Id = Modern } };
            candidates.Add(specific);
            labels.Add("图片专属");
            hints.Collect(candidates, labels, new ProbeResult(), query);
            TestHarness.Require(queries == 2, "only the remaining candidate is queried for unclaimed labels");
            new HandlerHints().Collect(candidates, labels, new ProbeResult(), query);
            TestHarness.Require(queries == 4, "a separate session cannot reuse previous ownership hints");
        }
    }
}
