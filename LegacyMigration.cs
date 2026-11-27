using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Win32;

namespace RightLoom
{
    internal sealed class LegacyMigration
    {
        internal static readonly string[] Verbs =
        {
            @"Classes\*\shell\CopyPathNoQuotes",
            @"Classes\Directory\shell\CopyPathNoQuotes"
        };

        private readonly IRegistryGateway registry;
        private readonly string transfer;
        private readonly string command;

        internal LegacyMigration(IRegistryGateway registry, string localData, string executable)
        {
            this.registry = registry;
            transfer = Path.Combine(localData, "CopyPathNoQuotes.Transfer");
            command = "\"" + Path.GetFullPath(executable) + "\" --run copy-path-no-quotes \"%1\"";
        }

        private IEnumerable<RegistryOp> Changes()
        {
            bool package = Directory.Exists(transfer) || File.Exists(transfer);
            foreach (string verb in Verbs)
            {
                bool exists = registry.KeyExists(false, verb);
                if (!exists && !package)
                    continue;
                if (!exists)
                    yield return RegistryOp.Set(verb, "", "复制路径（无引号）", RegistryValueKind.String);
                RegistryData current = registry.Read(false, verb + @"\command", "");
                if (!RegistryData.Equal(current, RegistryData.From(RegistryValueKind.String, command)))
                    yield return RegistryOp.Set(verb + @"\command", "", command, RegistryValueKind.String);
                RegistryData model = registry.Read(false, verb, "MultiSelectModel");
                if (model != null && String.Equals(model.Scalar, "Single", StringComparison.OrdinalIgnoreCase))
                    yield return RegistryOp.Change(verb, "MultiSelectModel", null);
            }
        }

        internal bool Available()
        {
            using (IEnumerator<RegistryOp> changes = Changes().GetEnumerator())
                return changes.MoveNext();
        }

        internal MenuScene CatalogScopes()
        {
            MenuScene scopes = 0;
            for (int i = 0; i < Verbs.Length; ++i)
                if (registry.KeyExists(false, Verbs[i]))
                    scopes |= SceneMap.Values[i];
            if (scopes == 0 && (Directory.Exists(transfer) || File.Exists(transfer)))
                scopes = MenuScene.AllFiles | MenuScene.Folders;
            return scopes;
        }

        internal string Migrate(TransactionStore store)
        {
            return store.Apply("迁移旧版复制路径菜单", Changes());
        }
    }
}
