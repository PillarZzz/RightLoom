using System;
using System.IO;
using System.Linq;

namespace RightLoom.Tests
{
    internal static class HotkeyChecks
    {
        internal static ProbeOutcome Preview()
        {
            var result = AtomicJson.Read<ProbeResult>(Path.Combine(TestHarness.Sandbox, "real-menu.json"));
            result.Items.RemoveAll(i => i.Verb == "LoomFixture");
            result.Items.Add(ProbeItem.Create("复制路径（无引号）(&F)", "Shared", false, 50));
            result.Items.Add(ProbeItem.Create("添加到收藏夹(&F)", "FileOnly", false, 51));
            return new ProbeOutcome(result, "已融合真实菜单 · " + result.Items.Count + " 项");
        }

        internal static void Run(MenuFixture fixture)
        {
            string path = @"Classes\*\shell\LoomFixture";
            string seed = fixture.User.Apply("shell alignment fixture", new[] { MenuFixture.Set(path, "MUIVerb", "Different title(&Z)") });
            string before = fixture.Snapshot();
            MenuIndex index = fixture.Scanner.Scan();
            var live = new ProbeOutcome(AtomicJson.Read<ProbeResult>(Path.Combine(TestHarness.Sandbox, "real-menu.json")), "live");
            TestHarness.Require(ProbeItem.Create("格式化(&A)...\tCtrl+T", "format", false, 0).DisplayName == "格式化...",
                "localized caption cleanup preserves ellipsis and removes shortcut hints");
            var real = new HotkeyMatrixBuilder(MenuScene.AllFiles, live, index).Build();
            TestHarness.Require(real.Length == 26 && real['F' - 'A'].Owners.Any(o => o.Entry != null && o.Entry.Path == path &&
                o.Source == HotkeySource.RegistryStatic) && real.SelectMany(s => s.Owners).Any(o =>
                o.Source == HotkeySource.SystemBuiltin && o.Item.Verb == "delete"), "real HMENU aligns by verb and protects system commands");
            var overrides = new OverrideEngine(fixture.Gateway, fixture.User, delegate { });
            var resolver = new ConflictResolver(overrides);
            var outcome = new ProbeOutcome(new ProbeResult(), "fixture");
            outcome.Result.Items.Add(ProbeItem.Create("系统名称不同(&F)", "Shared", false, 0));
            outcome.Result.Items.Add(ProbeItem.Create("用记事本打开(&F)", "", false, 1));
            outcome.Result.Items.Add(ProbeItem.Create("删除(&D)", "delete", false, 2));
            foreach (var operation in new[] { Resolution.Hide, Resolution.Rekey, Resolution.Shift })
            {
                index = fixture.Scanner.Scan();
                var builder = new HotkeyMatrixBuilder(MenuScene.AllFiles, outcome, index);
                var slots = builder.Build();
                var slot = slots[5];
                TestHarness.Require(slot.State == HotkeyState.Conflict && slots[25].State == HotkeyState.Free &&
                    slots[3].State == HotkeyState.Unique && slot.Owners[0].Source == HotkeySource.RightLoomAction &&
                    slot.Owners[1].Source == HotkeySource.RegistryStatic, "title fallback, all three states and source tags");
                string tx = resolver.Apply(slot.Owners[1], operation, 'Z', index);
                slots = builder.Build();
                TestHarness.Require(slots[5].State == HotkeyState.Unique &&
                    (operation != Resolution.Rekey || slots[25].State == HotkeyState.Unique), operation + " releases F immediately");
                fixture.User.Undo(tx);
                TestHarness.Require(before == fixture.Snapshot(), operation + " restores original hive exactly");
            }
            bool refused = false;
            try
            {
                resolver.Apply(real.SelectMany(s => s.Owners).First(o => o.Source == HotkeySource.SystemBuiltin),
                    Resolution.Hide, 'Z', index);
            }
            catch (InvalidOperationException)
            {
                refused = true;
            }
            TestHarness.Require(refused, "reserved system verbs cannot be modified");
            string unblock = overrides.SetComBlocked(index.Entries.First(e => e.IsCom && e.Com.Id == MenuFixture.Third), false);
            index = fixture.Scanner.Scan();
            var third = index.Entries.Single(e => e.IsCom && e.Com.Id == MenuFixture.Third);
            outcome.Result.Items[1] = ProbeItem.Create(MnemonicParser.Display(third.Title) + "(&F)", "", true, 1);
            var com = new HotkeyMatrixBuilder(MenuScene.Folders, outcome, index);
            var ext = com.Build()[5].Owners.Single(o => o.Entry == third);
            string block = resolver.Apply(ext, Resolution.Block, 'Z', index);
            TestHarness.Require(ext.Source == HotkeySource.ThirdPartyCom && com.Build()[5].State == HotkeyState.Unique,
                "blocking a matched third-party handler releases the conflicting mnemonic");
            fixture.User.Undo(block);
            fixture.User.Undo(unblock);
            TestHarness.Require(before == fixture.Snapshot(), "COM block undo preserves previous value and class registration");
            fixture.User.Undo(seed);
        }
    }
}
