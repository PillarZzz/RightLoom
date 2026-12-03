using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace RightLoom
{
    internal sealed class StaticRule
    {
        public string Scope { get; set; }
        public string Verb { get; set; }
        public bool Hidden { get; set; }
        public bool Shift { get; set; }
        public string Caption { get; set; }
        internal string Path { get { return @"Classes\" + Scope + @"\shell\" + Verb; } }
    }

    internal sealed class BlockRule
    {
        public string Clsid { get; set; }
        public string Label { get; set; }
    }

    internal sealed class MenuProfile
    {
        public int Version { get; set; }
        public bool? ClassicMenu { get; set; }
        public List<StaticRule> StaticRules { get; set; }
        public List<BlockRule> Blocked { get; set; }
        public List<ActionDefinition> Actions { get; set; }

        internal string Summary()
        {
            var custom = Actions.Where(a => !ActionCatalog.IsBuiltin(a.Id)).ToList();
            return "经典菜单" + (ClassicMenu == true ? "启用" : "关闭") + "，静态覆写 " + StaticRules.Count +
                " 条，屏蔽扩展 " + Blocked.Count + " 个。将合并 " + Actions.Count + " 个动作，其中 " +
                Actions.Count(a => a.Enabled) + " 个启用。同名动作采用包内设置。" +
                (custom.Count == 0 ? "" : "\n\n自定义动作\n" + String.Join("\n", custom.Select(a => a.Title + "  ·  " + a.Template)));
        }
    }

    internal sealed class ProfileExporter
    {
        private readonly IRegistryGateway registry;
        private readonly TransactionStore store;
        private readonly ActionCatalog catalog;
        private readonly ActionRegistrar registrar;

        internal ProfileExporter(IRegistryGateway registry, TransactionStore store, string directory, string executable)
        {
            this.registry = registry;
            this.store = store;
            catalog = new ActionCatalog(directory);
            registrar = new ActionRegistrar(registry, store, executable, delegate { });
        }

        internal void Export(string file)
        {
            MenuProfile profile = store.WithHistory(Capture);
            Validate(profile);
            AtomicJson.Save(Path.GetFullPath(file), profile);
        }

        private MenuProfile Capture(List<Transaction> history)
        {
            var edited = new HashSet<string>(history.Where(t => t.State == "active").SelectMany(t => t.RegistryOps)
                .Where(op => String.Equals(op.Name, "MUIVerb", StringComparison.OrdinalIgnoreCase))
                .Select(op => op.Path), StringComparer.OrdinalIgnoreCase);
            MenuIndex index = new RegistryScanner(registry).Scan();
            if (index.Unreadable.Count != 0)
                throw new IOException("部分菜单无法读取，配置未导出。");
            var profile = new MenuProfile
            {
                Version = 1, ClassicMenu = new ClassicMenuService(registry, store, delegate { }).Enabled(),
                StaticRules = new List<StaticRule>(), Blocked = new List<BlockRule>(), Actions = catalog.Load().OrderBy(a => a.Id, StringComparer.Ordinal).ToList()
            };
            foreach (MenuEntry e in index.Entries.Where(e => e.UserKey && !e.IsCom))
            {
                var rule = new StaticRule { Scope = e.Scope, Verb = WindowsRegistryGateway.RegistryLeaf(e.Path),
                    Hidden = registry.Read(false, e.Path, "LegacyDisable") != null,
                    Shift = registry.Read(false, e.Path, "Extended") != null };
                RegistryData caption = registry.Read(false, e.Path, "MUIVerb");
                if (caption != null && (e.MachineKey || edited.Contains(e.Path) ||
                    (e.Command == null && e.DelegateExecute == null && e.SubCommands == null)))
                    rule.Caption = caption.Scalar;
                // The action registrar rebuilds its own caption and command for the destination.
                ActionDefinition action = profile.Actions.Find(a => a.Enabled &&
                    String.Equals(rule.Verb, "RightLoom." + a.Id, StringComparison.OrdinalIgnoreCase));
                if (action != null && rule.Caption == action.Title.Replace("&", "&&") +
                    (action.Key.Length == 0 ? "" : "(&" + action.Key + ")"))
                    rule.Caption = null;
                if (rule.Hidden || rule.Shift || rule.Caption != null)
                    profile.StaticRules.Add(rule);
            }
            foreach (string name in registry.ValueNames(false, WindowsRegistryGateway.Blocked))
            {
                Guid id;
                if (Guid.TryParseExact(name, "B", out id))
                    profile.Blocked.Add(new BlockRule { Clsid = id.ToString("B").ToUpperInvariant(),
                        Label = registry.Read(false, WindowsRegistryGateway.Blocked, name).Scalar ?? "" });
            }
            profile.StaticRules = profile.StaticRules.OrderBy(r => r.Path, StringComparer.OrdinalIgnoreCase).ToList();
            profile.Blocked = profile.Blocked.OrderBy(r => r.Clsid, StringComparer.OrdinalIgnoreCase).ToList();
            return profile;
        }

        internal static MenuProfile Read(string file)
        {
            MenuProfile profile = AtomicJson.Read<MenuProfile>(file);
            Validate(profile);
            return profile;
        }

        private static void Validate(MenuProfile profile)
        {
            if (profile == null || profile.Version != 1 || !profile.ClassicMenu.HasValue ||
                profile.Actions == null || profile.StaticRules == null || profile.Blocked == null)
                throw new InvalidDataException("配置包格式或版本无效。");
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ActionDefinition action in profile.Actions)
            {
                if (action == null || !keys.Add(action.Id))
                    throw new InvalidDataException("配置包内的动作无效或重复。");
                action.Validate();
            }
            keys.Clear();
            foreach (StaticRule rule in profile.StaticRules)
            {
                if (rule == null || !RegistryScanner.SupportsScope(rule.Scope) || String.IsNullOrWhiteSpace(rule.Verb) ||
                    rule.Verb.Length > 255 || rule.Verb.Contains("\\") || rule.Verb.Any(Char.IsControl) ||
                    (rule.Caption != null && rule.Caption.Any(Char.IsControl)) || !keys.Add(rule.Path))
                    throw new InvalidDataException("配置包内的静态覆写规则无效或重复。");
            }
            keys.Clear();
            foreach (BlockRule rule in profile.Blocked)
            {
                Guid id;
                if (rule == null || !Guid.TryParseExact(rule.Clsid, "B", out id) || !keys.Add(rule.Clsid))
                    throw new InvalidDataException("配置包内的扩展标识无效或重复。");
            }
        }

        private void AddClassicRule(List<RegistryOp> rules, List<Transaction> history, bool enabled)
        {
            RegistryData marker = RegistryData.From(RegistryValueKind.String, "");
            RegistryData current = registry.Read(false, ClassicMenuService.Key, "");
            var writes = history.Where(t => t.State == "active").SelectMany(t => t.RegistryOps)
                .Where(op => op.Name == "" && String.Equals(op.Path, ClassicMenuService.Key, StringComparison.OrdinalIgnoreCase))
                .Reverse().ToList();
            RegistryData desired = enabled ? marker : current;
            if (!enabled && RegistryData.Equal(current, marker))
            {
                desired = null;
                foreach (RegistryOp op in writes)
                {
                    if (!RegistryData.Equal(op.NewData, marker))
                        break;
                    if (!RegistryData.Equal(op.UndoData, marker))
                    {
                        desired = op.UndoData;
                        break;
                    }
                }
            }
            if (writes.Count > 0 || !RegistryData.Equal(current, desired))
                rules.Add(RegistryOp.Change(ClassicMenuService.Key, "", desired));
        }

        internal string Import(MenuProfile profile)
        {
            Validate(profile);
            return store.ImportProfile(profile.Actions, registrar, delegate (List<Transaction> history)
            {
                var rules = new List<RegistryOp>();
                AddClassicRule(rules, history, profile.ClassicMenu.Value);
                foreach (StaticRule rule in profile.StaticRules)
                {
                    if (rule.Hidden)
                        rules.Add(RegistryOp.Set(rule.Path, "LegacyDisable", "", RegistryValueKind.String));
                    if (rule.Shift)
                        rules.Add(RegistryOp.Set(rule.Path, "Extended", "", RegistryValueKind.String));
                    if (rule.Caption != null)
                        rules.Add(RegistryOp.Set(rule.Path, "MUIVerb", rule.Caption, RegistryValueKind.String));
                }
                rules.AddRange(profile.Blocked.Select(b => RegistryOp.Set(WindowsRegistryGateway.Blocked,
                    b.Clsid, b.Label ?? "", RegistryValueKind.String)));
                return rules;
            });
        }
    }
}
