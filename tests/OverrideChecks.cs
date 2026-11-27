using System;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace RightLoom.Tests
{
    internal sealed class OverrideChecks
    {
        private readonly MenuFixture fixture;
        private readonly TransactionStore store;
        private readonly OverrideEngine engine;
        private readonly ClassicMenuService classic;
        private int notifications;

        internal OverrideChecks(MenuFixture fixture)
        {
            this.fixture = fixture;
            store = new TransactionStore(fixture.Gateway, Path.Combine(TestHarness.Sandbox, "overrides"));
            Action notify = delegate
            {
                ++notifications;
            };
            engine = new OverrideEngine(fixture.Gateway, store, notify);
            classic = new ClassicMenuService(fixture.Gateway, store, notify);
        }

        private MenuEntry Find(string path)
        {
            return fixture.Scanner.Scan().Entries.Single(e => e.Path == path);
        }

        private void Pair(string label, Func<string> enable, Func<string> disable, Action on, Action off)
        {
            string before = fixture.Snapshot();
            int initial = notifications;
            string first = enable();
            on();
            string enabled = fixture.Snapshot();
            string second = disable();
            off();
            TestHarness.Require(notifications == initial + 2 && before == fixture.Snapshot(), label + " on/off round trip");
            TestHarness.Require(store.Undo(second) && enabled == fixture.Snapshot(), label + " undo off restores entire tree");
            TestHarness.Require(store.Undo(first) && before == fixture.Snapshot(), label + " undo on restores entire tree");
        }

        internal void Run()
        {
            const string path = @"Classes\*\shell\FileOnly";
            MenuEntry entry = Find(path);
            Pair("LegacyDisable", () => engine.SetStaticHidden(entry, true), () => engine.SetStaticHidden(entry, false),
                delegate
                {
                    TestHarness.Require(Find(path).Hidden && EmptyMarker(path, "LegacyDisable"), "user REG_SZ hidden marker");
                },
                delegate
                {
                    TestHarness.Require(!Find(path).Hidden && !fixture.Gateway.KeyExists(false, path), "remove only owned overlay");
                });
            Pair("Extended", () => engine.SetStaticShiftOnly(entry, true), () => engine.SetStaticShiftOnly(entry, false),
                delegate
                {
                    TestHarness.Require(Find(path).Shift && EmptyMarker(path, "Extended"), "user REG_SZ Shift marker");
                },
                delegate
                {
                    TestHarness.Require(!Find(path).Shift, "restore non-Shift menu");
                });

            MenuEntry shared = Find(MenuFixture.Verb);
            string before = fixture.Snapshot();
            string rename = engine.SetStaticCaption(shared, "复制(&7)");
            MenuEntry after = Find(MenuFixture.Verb);
            TestHarness.Require(after.Badge == "7" && after.Title == "复制" && after.MachineCommand &&
                !fixture.Gateway.KeyExists(false, MenuFixture.Verb + @"\command"), "rename preserves HKLM command inheritance");
            TestHarness.Require(store.Undo(rename) && before == fixture.Snapshot(), "caption undo restores user title, type and keys");
            before = fixture.Snapshot();
            rename = engine.SetStaticCaption(entry, "文件(&F)");
            TestHarness.Require(Find(path).UserKey && store.Undo(rename) && before == fixture.Snapshot(),
                "machine-only caption override and undo restore absent user branch");

            MenuEntry handler = Find(MenuFixture.Handler);
            Pair("COM block", () => engine.SetComBlocked(handler, true), () => engine.SetComBlocked(handler, false),
                delegate
                {
                    TestHarness.Require(Find(MenuFixture.Handler).Blocked &&
                        RegistryData.Equal(fixture.Gateway.Read(false, WindowsRegistryGateway.Blocked, MenuFixture.Id),
                        RegistryData.From(RegistryValueKind.String, "RightLoom: " + handler.Title)), "exact user COM block name, kind and text");
                }, delegate
                {
                    TestHarness.Require(!Find(MenuFixture.Handler).Blocked, "COM restore removes only its named value");
                });

            before = fixture.Snapshot();
            MenuEntry external = Find(@"Classes\Directory\shellex\ContextMenuHandlers\ThirdParty");
            TestHarness.Require(engine.SetComBlocked(external, true) == null && before == fixture.Snapshot(),
                "reapplying an existing block preserves its original owner and value");
            string unblock = engine.SetComBlocked(external, false);
            TestHarness.Require(store.Undo(unblock) && before == fixture.Snapshot(), "undo restores pre-existing foreign block value");
            Pair("classic menu", () => classic.SetEnabled(true), () => classic.SetEnabled(false),
                delegate
                {
                    TestHarness.Require(classic.Enabled() && EmptyMarker(ClassicMenuService.Key, ""), "exact classic menu default marker");
                },
                delegate
                {
                    TestHarness.Require(!classic.Enabled() && !fixture.Gateway.KeyExists(false, ClassicMenuService.Key),
                    "remove empty classic menu registration");
                });
            fixture.User.Apply("existing values", new[]
            {
                RegistryOp.Set(ClassicMenuService.Key, "", "%TEMP%\\former.dll", RegistryValueKind.ExpandString),
                MenuFixture.Set(ClassicMenuService.Key, "unrelated", "keep")
            });
            Pair("existing classic registration", () => classic.SetEnabled(true), () => classic.SetEnabled(false),
                delegate
                {
                    TestHarness.Require(classic.Enabled(), "classic marker over existing typed registration");
                },
                delegate
                {
                    TestHarness.Require(!classic.Enabled(), "restore prior nonempty default");
                });

            fixture.User.Apply("empty pre-existing server key", new[]
            {
                RegistryOp.Change(ClassicMenuService.Key, "", null),
                RegistryOp.Change(ClassicMenuService.Key, "unrelated", null)
            });
            Pair("pre-existing empty server key", () => classic.SetEnabled(true), () => classic.SetEnabled(false),
                delegate
                {
                    TestHarness.Require(classic.Enabled(), "enable over a pre-existing empty key");
                },
                delegate
                {
                    TestHarness.Require(fixture.Gateway.KeyExists(false, ClassicMenuService.Key),
                    "switching back preserves a previously empty key");
                });
            before = fixture.Snapshot();
            MenuEntry locked = Find(@"Classes\Folder\shellex\ContextMenuHandlers\Ghost");
            bool refused = false;
            try
            {
                engine.SetComBlocked(locked, false);
            }
            catch (InvalidOperationException)
            {
                refused = true;
            }
            TestHarness.Require(refused && before == fixture.Snapshot(), "machine block cannot be cleared by a user override");

            bool asked = false;
            classic.RestartExplorer(delegate
            {
                asked = true;
                return false;
            });
            TestHarness.Require(asked, "Explorer restart can be declined before native calls");
        }

        private bool EmptyMarker(string path, string name)
        {
            return RegistryData.Equal(fixture.Gateway.Read(false, path, name), RegistryData.From(RegistryValueKind.String, ""));
        }
    }
}
