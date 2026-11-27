using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Win32;

namespace RightLoom
{
    internal sealed class ActionRegistrar
    {
        private readonly IRegistryGateway registry;
        private readonly TransactionStore store;
        private readonly string executable;
        private readonly Action notify;

        internal ActionRegistrar(IRegistryGateway registry, TransactionStore store, string executable, Action notify)
        {
            this.registry = registry;
            this.store = store;
            this.executable = executable;
            this.notify = notify;
        }

        internal static string VerbPath(int scope, string id)
        {
            return @"Classes\" + SceneMap.Classes[scope] + @"\shell\RightLoom." + id;
        }

        internal string Save(ActionDefinition next)
        {
            next.Validate();
            return Update(next.Id, next);
        }

        internal string Delete(string id)
        {
            if (ActionCatalog.IsBuiltin(id))
                throw new InvalidOperationException("内置动作可停用。");
            return Update(id, null);
        }

        internal string ImportLegacy(ActionCatalog catalog, LegacyMigration legacy)
        {
            MenuScene scopes = legacy.CatalogScopes();
            ActionDefinition next = catalog.Load().Single(a => a.Id == "copy-path-no-quotes");
            if (scopes == 0 || next.MigratedLegacy)
                return null;
            next.Scopes = next.Enabled ? next.Scopes | scopes : scopes;
            next.Enabled = true;
            next.Multiple = true;
            next.MigratedLegacy = true;
            string tx = store.ChangeAction(next.Id, next, delegate (ActionDefinition old)
            {
                var ops = Changes(next.Id, old, next);
                foreach (string path in LegacyMigration.Verbs)
                    if (registry.KeyExists(false, path))
                        Set(ops, path, "LegacyDisable", "");
                return ops;
            });
            notify();
            return tx;
        }

        private string Update(string id, ActionDefinition next)
        {
            string tx = store.ChangeAction(id, next, delegate (ActionDefinition old)
            {
                return Changes(id, old, next);
            });
            notify();
            return tx;
        }

        internal List<RegistryOp> Changes(string id, ActionDefinition old, ActionDefinition next)
        {
            var ops = new List<RegistryOp>();
            for (int i = 0; i < SceneMap.Values.Length; ++i)
            {
                MenuScene scope = SceneMap.Values[i];
                bool desired = next != null && next.Enabled && (scope & next.Scopes) != 0;
                bool previous = old != null && old.Enabled && (scope & old.Scopes) != 0;
                if (!desired && !previous)
                    continue;
                string path = VerbPath(i, id);
                RegistryData dormant = registry.Read(false, path, "RightLoomDormant");
                bool retained = dormant != null && dormant.Scalar == id;
                if (!previous && !retained && (registry.KeyExists(false, path) || registry.KeyExists(true, path)))
                    throw new InvalidOperationException("已有同名注册项，请先检查菜单。");
                string command = path + @"\command";
                string argument = i == 2 || i == 3 ? "%V" : "%1";
                string caption = desired ? next.Title.Replace("&", "&&") + (next.Key.Length == 0 ? "" : "(&" + next.Key + ")") : null;
                Set(ops, path, "MUIVerb", caption);
                Set(ops, path, "Icon", desired ? ActionRunner.Quote(executable) + ",0" : null);
                Set(ops, path, "MultiSelectModel", desired ? (next.Multiple ? "Document" : "Single") : null);
                Set(ops, command, "", desired ? ActionRunner.Quote(executable) + " --run " + id + " \"" + argument + "\"" : null);
                if (!desired)
                {
                    bool foreign = HasForeignValues(path);
                    Set(ops, path, "LegacyDisable", foreign ? "" : null);
                    Set(ops, path, "RightLoomDormant", foreign ? id : null);
                    Set(ops, path, "Extended", null);
                }
                else if (retained)
                {
                    Set(ops, path, "LegacyDisable", null);
                    Set(ops, path, "RightLoomDormant", null);
                }
            }
            return ops;
        }

        private void Set(List<RegistryOp> ops, string path, string name, string value)
        {
            RegistryData data = value == null ? null : RegistryData.From(RegistryValueKind.String, value);
            if (!RegistryData.Equal(registry.Read(false, path, name), data))
                ops.Add(RegistryOp.Change(path, name, data));
        }

        private bool HasForeignValues(string path)
        {
            var owned = new[] { "MUIVerb", "Icon", "MultiSelectModel", "Extended", "LegacyDisable", "RightLoomDormant" };
            return registry.ValueNames(false, path).Except(owned, StringComparer.OrdinalIgnoreCase).Any() ||
                registry.SubKeys(false, path).Any(k => !String.Equals(k, "command", StringComparison.OrdinalIgnoreCase)) ||
                registry.ValueNames(false, path + @"\command").Any(k => k.Length != 0) ||
                registry.SubKeys(false, path + @"\command").Length != 0;
        }
    }
}
