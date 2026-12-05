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

        private void Pair(string label, Func<string> enable, Func<string> disable, Action on, Action off,
            bool restoresOriginalOnDisable = true)
        {
            string before = fixture.Snapshot();
            int initial = notifications;
            string first = enable();
            on();
            string enabled = fixture.Snapshot();
            string second = disable();
            off();
            TestHarness.Require(notifications == initial + 2 && (!restoresOriginalOnDisable || before == fixture.Snapshot()), label + " on/off round trip");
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
                    TestHarness.Require(!classic.Enabled() && !fixture.Gateway.KeyExists(false, ClassicMenuService.Key) &&
                        !fixture.Gateway.KeyExists(false, ClassicMenuService.Key.Substring(0, ClassicMenuService.Key.LastIndexOf('\\'))),
                        "remove empty classic menu registration and CLSID");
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
                    TestHarness.Require(fixture.Gateway.Read(false, ClassicMenuService.Key, "") == null &&
                        fixture.Gateway.Read(false, ClassicMenuService.Key, "unrelated") != null,
                        "remove the default while preserving unrelated values");
                }, false);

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
                    TestHarness.Require(!fixture.Gateway.KeyExists(false, ClassicMenuService.Key),
                        "switching back prunes the empty server key");
                }, false);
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

            CheckExplorerRestart();
            bool asked = false;
            classic.RestartExplorer(delegate
            {
                asked = true;
                return false;
            });
            TestHarness.Require(asked, "Explorer restart can be declined before native calls");
        }

        private sealed class FakeShell : IExplorerShellControl
        {
            internal int DesktopAt = Int32.MaxValue, TrayAt = Int32.MaxValue;
            internal bool FailExit, FailStart, MissingTrayAfterStart;
            internal int Stops, Starts, Elapsed, StartedAt;

            public void StopSessionExplorers()
            {
                Stops++;
                if (FailExit)
                    throw new IOException("Simulated shutdown failure.");
            }

            public bool ShellReady()
            {
                return Stops == 0 || (Elapsed >= DesktopAt && Elapsed >= TrayAt);
            }

            public void StartShell()
            {
                Starts++;
                StartedAt = Elapsed;
                if (FailStart)
                    throw new IOException("Simulated start failure.");
                DesktopAt = Elapsed + 100;
                if (!MissingTrayAfterStart)
                    TrayAt = Elapsed + 300;
            }

            public void Delay(int milliseconds)
            {
                if (milliseconds != 100 && !(milliseconds == 400 && Elapsed == 2500 && Starts == 0))
                    throw new InvalidOperationException("Unexpected polling interval.");
                Elapsed += milliseconds;
            }
        }

        private static void CheckExplorerRestart()
        {
            foreach (int trayAt in new[] { 500, 2500, 2800 })
            {
                var automatic = new FakeShell { DesktopAt = 100, TrayAt = trayAt };
                TestHarness.Require(ExplorerRestart.Run(automatic) == ExplorerRestartResult.Restarted &&
                    automatic.Stops == 1 && automatic.Starts == 0 &&
                    automatic.Elapsed == (trayAt > 2500 ? 2900 : trayAt),
                    "Winlogon restores both windows without a duplicate launch");
            }

            var shell = new FakeShell { DesktopAt = 100 };
            TestHarness.Require(ExplorerRestart.Run(shell) == ExplorerRestartResult.Restarted &&
                shell.Stops == 1 && shell.Starts == 1 && shell.StartedAt == 2900 && shell.Elapsed == 3200,
                "missing taskbar triggers one fallback after the native recovery and release waits");

            var start = WindowsExplorerShellControl.ShellStartInfo();
            TestHarness.Require(!start.UseShellExecute && start.WorkingDirectory == Environment.SystemDirectory &&
                start.FileName == Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),
                "fallback uses CreateProcess with system working directory and absolute Explorer path");

            shell = new FakeShell { FailExit = true };
            bool failed = false;
            try { ExplorerRestart.Run(shell); }
            catch (IOException) { failed = true; }
            TestHarness.Require(failed && shell.Stops == 1 && shell.StartedAt == 2900 &&
                shell.Starts == 1 && shell.ShellReady(), "restore the shell before reporting the shutdown error");

            foreach (bool failStart in new[] { false, true })
            {
                shell = new FakeShell { FailStart = failStart, MissingTrayAfterStart = true };
                bool guided = false;
                try { ExplorerRestart.Run(shell); }
                catch (InvalidOperationException error) { guided = error.Message.Contains("Ctrl+Shift+Esc"); }
                TestHarness.Require(guided && shell.Starts == 1 && shell.StartedAt == 2900 &&
                    shell.Elapsed == (failStart ? 2900 : 7900), "bounded fallback gives manual recovery guidance");
            }
        }

        private bool EmptyMarker(string path, string name)
        {
            return RegistryData.Equal(fixture.Gateway.Read(false, path, name), RegistryData.From(RegistryValueKind.String, ""));
        }
    }
}
