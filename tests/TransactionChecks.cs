using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace RightLoom.Tests
{
    internal static class TransactionChecks
    {
        private const string Verb = @"Classes\*\shell\Fixture";
        private static WindowsRegistryGateway gateway;
        private static TransactionStore store;
        private static TransactionStore seed;

        internal static void Run()
        {
            string prefix = @"Software\RightLoom.Test." + TestHarness.Token;
            gateway = WindowsRegistryGateway.ForSession();
            TestHarness.Require(gateway.HkcuRootPrefix == prefix + @"\User" && gateway.HklmRootPrefix == prefix + @"\Machine",
                "both registry views are rooted under the disposable HKCU fixture");
            store = new TransactionStore(gateway, AppPaths.Data);
            seed = new TransactionStore(gateway, Path.Combine(TestHarness.Sandbox, "transaction-seed"));
            var machine = new WindowsRegistryGateway(gateway.HklmRootPrefix, gateway.HklmRootPrefix, RegistryHive.CurrentUser);
            var machineSeed = new TransactionStore(machine, Path.Combine(TestHarness.Sandbox, "transaction-machine"));
            try
            {
                machineSeed.Apply("machine seed", new[] { Set(Verb, "name", "machine") });
                TestHarness.Require(gateway.Read(true, Verb, "name").Scalar == "machine" &&
                    !gateway.KeyExists(false, Verb), "64-bit machine and user views are independent");
                Types();
                Rollback();
                Faults();
                Migration();
                Paths();
            }
            finally
            {
                seed.UndoAll();
                machineSeed.UndoAll();
            }
            TestHarness.Require(!gateway.KeyExists(true, Verb) && !gateway.KeyExists(false, Verb) &&
                gateway.Read(false, @"Classes\Directory\shell\Owner", "external") == null,
                "fixture values removed from both isolated registry views");
        }

        private static RegistryOp Set(string path, string name, string value)
        {
            return RegistryOp.Set(path, name, value, RegistryValueKind.String);
        }

        private static void Types()
        {
            RegistryData[] values =
            {
                RegistryData.From(RegistryValueKind.ExpandString, @"%TEMP%\未展开"),
                RegistryData.From(RegistryValueKind.MultiString, new[] { "甲", "two" }),
                RegistryData.From(RegistryValueKind.Binary, new byte[] { 0, 255, 100 }),
                RegistryData.From(RegistryValueKind.None, new byte[] { 12, 0 }),
                RegistryData.From(RegistryValueKind.QWord, Int64.MaxValue),
                RegistryData.From(RegistryValueKind.DWord, -1),
                RegistryData.From(RegistryValueKind.String, "")
            };
            List<RegistryOp> changes = new List<RegistryOp>();
            for (int i = 0; i < values.Length; ++i)
            {
                seed.Apply("typed seed", new[] { RegistryOp.Change(Verb, i.ToString(), values[i]) });
                changes.Add(Set(Verb, i.ToString(), "new"));
            }
            changes.Add(RegistryOp.Change(Verb, "0", null));
            string id = store.Apply("type changes", changes);
            Transaction entry = new TransactionStore(gateway, AppPaths.Data).History().Single();
            for (int i = 0; i < values.Length; ++i)
            {
                RegistryOp op = entry.RegistryOps[i];
                TestHarness.Require(op.ValueExisted && op.KeyExisted && op.OriginalKind == values[i].Kind &&
                    RegistryData.Equal(op.OriginalRawData, values[i]), "journal preserves " + values[i].Kind);
            }
            TestHarness.Require(entry.RegistryOps.Last().OriginalRawData.Scalar == "new" &&
                gateway.Read(false, Verb, "0") == null, "each operation snapshots the immediately preceding value");
            TestHarness.Require(store.Undo(id) && !store.Undo(id), "undo by ID works after reload and is idempotent");
            for (int i = 0; i < values.Length; ++i)
                TestHarness.Require(RegistryData.Equal(values[i], gateway.Read(false, Verb, i.ToString())), "undo restores " + values[i].Kind);
        }

        private static void Rollback()
        {
            string branch = @"Classes\Directory\shell\Owner";
            string nested = branch + @"\command";
            string first = store.Apply("first", new[] { Set(nested, "", "one"), Set(branch, "own", "x") });
            string second = store.Apply("second", new[] { Set(nested, "", "two"), Set(branch, "other", "y") });
            TestHarness.Require(store.Undo(first) && gateway.Read(false, nested, "").Scalar == "two" &&
                gateway.Read(false, branch, "own") == null, "undoing an older transaction preserves later writes");
            TestHarness.Require(store.Undo(second) && !gateway.KeyExists(false, @"Classes\Directory"),
                "final undo removes only originally missing ancestors");
            seed.Apply("empty parent", new[] { Set(Verb, "empty-parent", ""), RegistryOp.Change(Verb, "empty-parent", null) });
            store.Apply("blocked", new[] { Set(WindowsRegistryGateway.Blocked, "{fixture}", "blocked"), Set(branch, "x", "1") });
            store.Apply("child", new[] { Set(branch, "x", "2"), Set(Verb + @"\command", "", "test") });
            seed.Apply("external writer", new[] { RegistryOp.Set(branch, "external", 42, RegistryValueKind.DWord) });
            store.UndoAll();
            TestHarness.Require(gateway.KeyExists(false, Verb) && !gateway.KeyExists(false, Verb + @"\command") &&
                !gateway.KeyExists(false, WindowsRegistryGateway.Blocked) && gateway.Read(false, branch, "x") == null &&
                gateway.Read(false, branch, "external").Scalar == "42", "reverse rollback preserves external values and removes empty owned keys");
        }

        private sealed class FaultGateway : IRegistryGateway
        {
            internal bool DenyWrites;
            internal bool Distort;
            internal bool FailRestore;
            internal bool Observed;
            public string[] ValueNames(bool machine, string path)
            {
                return gateway.ValueNames(machine, path);
            }
            public string[] SubKeys(bool machine, string path)
            {
                return gateway.SubKeys(machine, path);
            }
            public bool KeyExists(bool machine, string path)
            {
                return gateway.KeyExists(machine, path);
            }
            public RegistryData Read(bool machine, string path, string name)
            {
                return gateway.Read(machine, path, name);
            }
            public void RemoveIfEmpty(string path)
            {
                gateway.RemoveIfEmpty(path);
            }

            public void Write(string path, string name, RegistryData data)
            {
                if (DenyWrites)
                    throw new UnauthorizedAccessException();
                if (Distort && name == "second")
                {
                    Transaction prepared = AtomicJson.Read<List<Transaction>>(Path.Combine(AppPaths.Data, "transactions.json")).Last();
                    Observed = prepared.State == "applying" && prepared.RegistryOps.Last().Name == name &&
                        !prepared.RegistryOps.Last().ValueExisted;
                    Distort = false;
                    gateway.Write(path, name, RegistryData.From(RegistryValueKind.String, "different"));
                    return;
                }
                if (FailRestore && data == null)
                    throw new IOException("Simulated interruption during rollback");
                gateway.Write(path, name, data);
            }
        }

        private static void Faults()
        {
            FaultGateway locked = new FaultGateway { DenyWrites = true };
            TransactionStore protectedStore = new TransactionStore(locked, AppPaths.Data);
            try
            {
                protectedStore.Apply("read-only key", new[] { Set(Verb, "0", "replacement") });
                throw new InvalidOperationException("Expected write failure.");
            }
            catch (UnauthorizedAccessException)
            {
                TestHarness.Require(protectedStore.History().Last().State == "undone",
                    "a denied write leaves no stuck rollback on the read-only key");
            }

            FaultGateway faulty = new FaultGateway { Distort = true, FailRestore = true };
            bool failed = false;
            try
            {
                new TransactionStore(faulty, AppPaths.Data).Apply("interrupted", new[] { Set(Verb, "first", "a"), Set(Verb, "second", "b") });
            }
            catch (IOException)
            {
                failed = true;
            }
            TestHarness.Require(failed && faulty.Observed && gateway.Read(false, Verb, "second").Scalar == "different",
                "durable write-ahead snapshot and read-after-write mismatch initiate rollback");
            store.Recover();
            TestHarness.Require(gateway.Read(false, Verb, "first") == null && gateway.Read(false, Verb, "second") == null &&
                store.History().Last().State == "undone", "fresh store resumes interrupted rollback");
        }

        private static void Migration()
        {
            LegacyMigration migration = new LegacyMigration(gateway, AppPaths.LocalData, TestHarness.Shipped);
            string verb = LegacyMigration.Verbs[0];
            TestHarness.Require(!migration.Available(), "clean system has no migration");
            RegistryData old = RegistryData.From(RegistryValueKind.ExpandString, @"%LOCALAPPDATA%\旧工具 ""%1""");
            seed.Apply("legacy fixtures", new[] { RegistryOp.Change(verb + @"\command", "", old),
                Set(verb, "MultiSelectModel", "Single") });
            TestHarness.Require(migration.Available(), "legacy file verb detected without transfer package");
            Directory.CreateDirectory(Path.Combine(AppPaths.LocalData, "CopyPathNoQuotes.Transfer"));
            string id = migration.Migrate(store);
            foreach (string key in LegacyMigration.Verbs)
                TestHarness.Require(gateway.Read(false, key + @"\command", "").Scalar ==
                    "\"" + TestHarness.Shipped + "\" --run copy-path-no-quotes \"%1\"" &&
                    gateway.Read(false, key, "MultiSelectModel") == null, "migrated verb " + key);
            TestHarness.Require(!migration.Available() && store.Undo(id) &&
                gateway.Read(false, verb, "MultiSelectModel").Scalar == "Single" &&
                RegistryData.Equal(gateway.Read(false, verb + @"\command", ""), old) &&
                !gateway.KeyExists(false, LegacyMigration.Verbs[1]), "legacy commands and selection model round-trip");
        }

        private static void Paths()
        {
            string exe = Path.Combine(TestHarness.Sandbox, "portable");
            Directory.CreateDirectory(exe);
            TestHarness.Require(AppPaths.Resolve(exe, AppPaths.LocalData, null) == Path.Combine(AppPaths.LocalData, App.EnglishName),
                "default user data location");
            File.WriteAllText(Path.Combine(exe, "portable.mode"), "");
            TestHarness.Require(AppPaths.Resolve(exe, AppPaths.LocalData, null) == Path.Combine(exe, "data") &&
                AppPaths.Resolve(exe, AppPaths.LocalData, AppPaths.Data) == AppPaths.Data, "portable mode and explicit sandbox precedence");
        }
    }
}
