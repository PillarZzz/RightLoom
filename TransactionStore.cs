using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

namespace RightLoom
{
    internal sealed class TransactionStore
    {
        private readonly IRegistryGateway registry;
        private readonly string file;
        private readonly string mutexName;
        private readonly ActionCatalog catalog;

        internal TransactionStore(IRegistryGateway registry, string directory)
        {
            this.registry = registry;
            catalog = new ActionCatalog(directory);
            file = Path.Combine(directory, "transactions.json");
            mutexName = @"Local\RightLoom.Tx." + AppPaths.Sid;
        }

        internal T WithHistory<T>(Func<List<Transaction>, T> action)
        {
            using (Mutex mutex = new Mutex(false, mutexName))
            {
                try
                {
                    mutex.WaitOne();
                }
                catch (AbandonedMutexException)
                {
                    /* The journal identifies the unfinished operation. */
                }
                try
                {
                    List<Transaction> history = AtomicJson.Read<List<Transaction>>(file);
                    if (history == null)
                        throw new InvalidDataException("Transaction journal is empty.");
                    for (int i = history.Count - 1; i >= 0; --i)
                    {
                        Transaction entry = history[i];
                        if (entry.State == "applying" || entry.State == "undoing")
                            Reverse(history, i);
                        else if (entry.State != "active" && entry.State != "undone")
                            throw new InvalidDataException("Unknown transaction state.");
                    }
                    return action(history);
                }
                finally
                {
                    mutex.ReleaseMutex();
                }
            }
        }

        internal List<Transaction> History()
        {
            return WithHistory(delegate (List<Transaction> history)
            {
                return history;
            });
        }

        internal void Recover()
        {
            WithHistory(delegate (List<Transaction> history)
            {
                return true;
            });
        }

        private RegistryOp Snapshot(RegistryOp request)
        {
            RegistryOp op = RegistryOp.Change(request.Path, request.Name ?? "", request.NewData);
            op.KeyExisted = registry.KeyExists(false, op.Path);
            op.OriginalRawData = registry.Read(false, op.Path, op.Name);
            op.ValueExisted = op.OriginalRawData != null;
            if (op.ValueExisted)
                op.OriginalKind = op.OriginalRawData.Kind;
            op.CreatedKeys = new List<string>();
            if (op.NewData != null)
            {
                for (string path = op.Path; path != null && !registry.KeyExists(false, path); path = Parent(path))
                    op.CreatedKeys.Add(path);
            }
            op.CleanupKeys = new List<string>(op.CreatedKeys);
            op.UndoData = op.OriginalRawData;
            return op;
        }

        private static string Parent(string path)
        {
            int split = path.LastIndexOf('\\');
            return split < 0 ? null : path.Substring(0, split);
        }

        private void VerifiedWrite(RegistryOp op, RegistryData data)
        {
            registry.Write(op.Path, op.Name, data);
            if (!RegistryData.Equal(registry.Read(false, op.Path, op.Name), data))
                throw new IOException("Registry verification failed: " + op.Path + " / " + op.Name);
        }

        internal string Apply(string summary, IEnumerable<RegistryOp> requests, string category = null)
        {
            return WithHistory(delegate (List<Transaction> history)
            {
                return ApplyLocked(history, summary, requests, category: category);
            });
        }

        internal string SetOverride(string summary, string path, string name, RegistryData desired,
            string[] unmanagedCleanup = null, bool presenceOnly = false)
        {
            return WithHistory(delegate (List<Transaction> history)
            {
                RegistryData current = registry.Read(false, path, name);
                if (presenceOnly && (current != null) == (desired != null))
                    return null;
                List<RegistryOp> previous = history.Where(t => t.State == "active")
                    .SelectMany(t => t.RegistryOps).ToList();
                List<string> prune = new List<string>();
                if (desired == null && current != null)
                {
                    RegistryOp prior = previous.LastOrDefault(op => Same(op.Path, path) && Same(op.Name, name));
                    bool ownedValue = prior != null && RegistryData.Equal(current, prior.NewData);
                    if (unmanagedCleanup != null && ownedValue)
                        desired = prior.UndoData;
                    if (desired == null)
                    {
                        prune.AddRange(previous.SelectMany(op => op.CleanupKeys)
                            .Where(p => Same(p, path) || path.StartsWith(p + "\\", StringComparison.OrdinalIgnoreCase)));
                        if (unmanagedCleanup != null && !ownedValue)
                            prune.AddRange(unmanagedCleanup);
                    }
                }
                if (RegistryData.Equal(current, desired))
                    return null;
                RegistryOp change = RegistryOp.Change(path, name, desired);
                return ApplyLocked(history, summary, new[] { change },
                    prune.Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(p => p.Length));
            });
        }

        internal string ChangeAction(string id, ActionDefinition next, Func<ActionDefinition, List<RegistryOp>> makeChanges)
        {
            return WithHistory(delegate (List<Transaction> history)
            {
                ActionDefinition old = catalog.Load().FirstOrDefault(a => a.Id == id);
                if (old == null && next == null)
                    return null;
                List<RegistryOp> ops = makeChanges(old);
                var prune = ops.Where(op => op.NewData == null).Select(op => op.Path)
                    .Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(p => p.Length).ToList();
                // An edit supersedes the whole definition. Keep the registry ownership
                // chain even for unchanged cells when an older edit is undone first.
                foreach (RegistryOp prior in history.Where(t => t.State == "active").SelectMany(t => ActionCells(t, id)))
                {
                    if (!ops.Any(op => Same(op.Path, prior.Path) && Same(op.Name, prior.Name)))
                        ops.Add(RegistryOp.Change(prior.Path, prior.Name, registry.Read(false, prior.Path, prior.Name)));
                }
                return ApplyLocked(history, "动作库 · " + (next == null ? old.Title : next.Title), ops,
                    prune, id, old, next);
            });
        }

        private static bool OwnsAction(Transaction tx, string id)
        {
            return tx.ActionId == id || (tx.ActionsBefore != null && tx.ActionsBefore.Any(a => a.Id == id));
        }

        private static IEnumerable<RegistryOp> ActionCells(Transaction tx, string id)
        {
            if (tx.ActionId == id)
                return tx.RegistryOps;
            return tx.RegistryOps.Where(op => OwnsAction(tx, id) &&
                (op.Path.EndsWith(@"\RightLoom." + id, StringComparison.OrdinalIgnoreCase) ||
                op.Path.EndsWith(@"\RightLoom." + id + @"\command", StringComparison.OrdinalIgnoreCase)));
        }

        internal string ImportProfile(List<ActionDefinition> actions, ActionRegistrar registrar,
            Func<List<Transaction>, List<RegistryOp>> rules)
        {
            return WithHistory(delegate (List<Transaction> history)
            {
                List<ActionDefinition> rows = catalog.Load();
                var prior = new List<ActionBackup>();
                var ops = new List<RegistryOp>();
                foreach (ActionDefinition action in actions)
                {
                    ActionDefinition old = rows.Find(a => a.Id == action.Id);
                    ops.AddRange(registrar.Changes(action.Id, old, action));
                    prior.Add(new ActionBackup { Id = action.Id, Prior = old });
                    if (old == null)
                        rows.Add(action);
                    else
                        rows[rows.IndexOf(old)] = action;
                    foreach (RegistryOp previous in history.Where(t => t.State == "active").SelectMany(t => ActionCells(t, action.Id)))
                        if (!ops.Any(op => Same(op.Path, previous.Path) && Same(op.Name, previous.Name)))
                            ops.Add(RegistryOp.Change(previous.Path, previous.Name, registry.Read(false, previous.Path, previous.Name)));
                }
                foreach (RegistryOp rule in rules(history))
                {
                    ops.RemoveAll(op => Same(op.Path, rule.Path) && Same(op.Name, rule.Name));
                    ops.Add(rule);
                }
                var prune = ops.Where(op => op.NewData == null && registry.Read(false, op.Path, op.Name) != null)
                    .Select(op => op.Path).Distinct().ToList();
                if (prune.Contains(ClassicMenuService.Key))
                    prune.Add(Parent(ClassicMenuService.Key));
                return ApplyLocked(history, "导入迁移配置 · " + actions.Count + " 个动作", ops,
                    prune.OrderByDescending(p => p.Length), actionsBefore: prior, catalogAfter: rows);
            });
        }

        internal string ApplyLocked(List<Transaction> history, string summary, IEnumerable<RegistryOp> requests,
            IEnumerable<string> pruneAfterWrite = null, string actionId = null,
            ActionDefinition old = null, ActionDefinition next = null, List<ActionBackup> actionsBefore = null,
            List<ActionDefinition> catalogAfter = null, string category = null)
        {
            Transaction tx = new Transaction
            {
                TransactionId = Guid.NewGuid().ToString("N"),
                TimestampUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                State = "applying",
                Summary = summary,
                Category = category,
                ActionId = actionId,
                PriorAction = old,
                ActionsBefore = actionsBefore,
                CatalogWasAbsent = (actionsBefore != null || actionId != null) && !catalog.Exists,
                RegistryOps = new List<RegistryOp>()
            };
            history.Add(tx);
            try
            {
                foreach (RegistryOp request in requests)
                {
                    RegistryOp op = Snapshot(request);
                    tx.RegistryOps.Add(op);
                    tx.Remaining = tx.RegistryOps.Count;
                    AtomicJson.Save(file, history);
                    VerifiedWrite(op, op.NewData);
                }
                if (pruneAfterWrite != null)
                    foreach (string path in pruneAfterWrite)
                        registry.RemoveIfEmpty(path);
                if (actionId != null)
                {
                    AtomicJson.Save(file, history);
                    catalog.Replace(actionId, next);
                }
                if (catalogAfter != null)
                {
                    AtomicJson.Save(file, history);
                    catalog.Save(catalogAfter);
                }
                tx.State = "active";
                AtomicJson.Save(file, history);
                return tx.TransactionId;
            }
            catch
            {
                // Reload the last durable intent. A failed journal save must
                // never cause an operation that was not prepared to be undone.
                List<Transaction> durable = AtomicJson.Read<List<Transaction>>(file);
                int index = durable.FindIndex(delegate (Transaction t)
                {
                    return t.TransactionId == tx.TransactionId;
                });
                if (index >= 0)
                    Reverse(durable, index);
                throw;
            }
        }

        internal bool Undo(string transactionId)
        {
            return WithHistory(delegate (List<Transaction> history)
            {
                int i = history.FindIndex(delegate (Transaction t)
                {
                    return t.TransactionId == transactionId && t.State == "active";
                });
                if (i < 0)
                    return false;
                Reverse(history, i);
                return true;
            });
        }

        internal void UndoAll(ICollection<string> confirmed = null)
        {
            WithHistory(delegate (List<Transaction> history)
            {
                for (int i = history.Count - 1; i >= 0; --i)
                    if (history[i].State == "active" && (confirmed == null || confirmed.Contains(history[i].TransactionId)))
                        Reverse(history, i);
                return true;
            });
        }

        private static bool Same(string a, string b)
        {
            return String.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        private void Reverse(List<Transaction> history, int index)
        {
            Transaction tx = history[index];
            tx.State = "undoing";
            AtomicJson.Save(file, history);
            List<RegistryOp> newer = history.Skip(index + 1).Where(t => t.State == "active")
                .SelectMany(t => t.RegistryOps).ToList();
            while (tx.Remaining > 0)
            {
                RegistryOp op = tx.RegistryOps[tx.Remaining - 1];
                RegistryOp successor = newer.Find(n => Same(n.Path, op.Path) && Same(n.Name, op.Name));
                if (successor != null)
                    successor.UndoData = op.UndoData;
                else if (!RegistryData.Equal(registry.Read(false, op.Path, op.Name), op.UndoData))
                    VerifiedWrite(op, op.UndoData);

                // An out-of-order undo passes ownership to the next active writer.
                // Preserve original snapshots for history, even when undo baselines change.
                foreach (string path in op.CleanupKeys.OrderByDescending(p => p.Length))
                {
                    RegistryOp owner = newer.Find(n => Same(n.Path, path) ||
                        n.Path.StartsWith(path + "\\", StringComparison.OrdinalIgnoreCase));
                    if (owner == null)
                        registry.RemoveIfEmpty(path);
                    else if (!owner.CleanupKeys.Contains(path, StringComparer.OrdinalIgnoreCase))
                        owner.CleanupKeys.Add(path);
                }
                --tx.Remaining;
                AtomicJson.Save(file, history);
            }
            var backups = tx.ActionsBefore ?? new List<ActionBackup>();
            if (tx.ActionId != null)
                backups = new List<ActionBackup> { new ActionBackup { Id = tx.ActionId, Prior = tx.PriorAction } };
            var restore = new List<ActionBackup>();
            foreach (ActionBackup backup in backups)
            {
                Transaction successor = history.Skip(index + 1).FirstOrDefault(t => t.State == "active" && OwnsAction(t, backup.Id));
                if (successor == null)
                    restore.Add(backup);
                else if (successor.ActionsBefore == null)
                    successor.PriorAction = backup.Prior;
                else
                    successor.ActionsBefore.First(a => a.Id == backup.Id).Prior = backup.Prior;
            }
            catalog.Restore(restore);
            if (tx.CatalogWasAbsent)
            {
                Transaction nextCatalog = history.Skip(index + 1).FirstOrDefault(t => t.State == "active" &&
                    (t.ActionId != null || t.ActionsBefore != null));
                if (nextCatalog == null)
                    catalog.RemoveDefaultFile();
                else
                    nextCatalog.CatalogWasAbsent = true;
            }
            tx.State = "undone";
            AtomicJson.Save(file, history);
        }
    }
}
