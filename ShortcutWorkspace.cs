using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace RightLoom
{
    internal sealed class ShortcutWorkspace
    {
        private readonly Action<MenuScene,char> openKey;
        internal readonly ActionsView Actions;
        private readonly ActionRegistrar registrar;
        private readonly ActionCatalog catalog;
        private readonly Func<MenuScene, Task<ProbeOutcome>> probe;
        private readonly RegistryScanner scanner;
        private readonly Action<IEnumerable<MenuEntry>,bool> changed;
        private readonly Action<int> navigate;
        private readonly Action<Action> execute;
        private readonly Window owner;
        private readonly Look look;
        private MenuIndex index = new MenuIndex();
        private int actionVersion;
        private int page;
        private bool legacy;

        internal ShortcutWorkspace(Window owner, Look look, IRegistryGateway gateway, TransactionStore store,
            Action<MenuScene,char> openKey, RegistryScanner scanner, Action notify, Action<int> navigate, Action<Action> execute,
            Action migrate, Action<IEnumerable<MenuEntry>,bool> changed, Func<MenuScene, Task<ProbeOutcome>> probe)
        {
            this.owner = owner;
            this.look = look;
            this.scanner = scanner;
            this.changed = changed;
            this.navigate = navigate;
            this.execute = execute;
            this.probe = probe;
            catalog = new ActionCatalog(AppPaths.Data);
            registrar = new ActionRegistrar(gateway, store, typeof(App).Assembly.Location, notify);
            this.openKey = openKey;
            Actions = new ActionsView(a => execute(() => Edit(a)), a => execute(() => Save(a)), a => execute(() => Remove(a)),
                migrate, OpenStudio);
        }

        internal void SetIndex(MenuIndex data, bool migration)
        {
            index = data;
            legacy = migration;
            Activate(page);
        }

        internal bool HasLegacy(LegacyMigration migration)
        {
            return migration.CatalogScopes() != 0 && !catalog.Load().Single(a => a.Id == "copy-path-no-quotes").MigratedLegacy;
        }

        internal void ImportLegacy(LegacyMigration migration)
        {
            registrar.ImportLegacy(catalog, migration);
        }

        internal void Activate(int target)
        {
            ++actionVersion;
            page = target;
            if (page == 1)
                Actions.Display(catalog.Load(), legacy);
            else
            {
                Actions.EndBind();
                Actions.Message("", 0, '\0');
            }
        }

        private void OpenStudio(MenuScene scene, char key)
        {
            navigate(0);
            openKey(scene,key);
        }

        internal void Bind(MenuScene scene, char key)
        {
            Actions.BeginBind(scene, key);
            navigate(1);
        }

        internal void SetCaption(MenuEntry entry, string text, OverrideEngine engine)
        {
            var action = entry.BuiltInAction ? catalog.Load().FirstOrDefault(a => a.Enabled &&
                entry.Path.EndsWith(@"\RightLoom." + a.Id,StringComparison.OrdinalIgnoreCase)) : null;
            if (action == null)
            {
                engine.SetStaticCaption(entry,text);
                return;
            }
            action.Title = MnemonicParser.Display(text);
            action.Key = MnemonicParser.Extract(text).ToString();
            registrar.Save(action);
            entry.Caption = text;
            entry.Changed();
            changed(scanner.UpdateAction(index,action.Id),false);
        }

        private void Edit(ActionDefinition action)
        {
            ActionDefinition next = ActionEditor.Edit(owner, look, action);
            if (next != null)
                Save(next);
        }

        private void Save(ActionDefinition action)
        {
            registrar.Save(action);
            Actions.EndBind();
            changed(scanner.UpdateAction(index, action.Id),true);
            Actions.UpdateAction(action);
            CheckConflicts(action);
        }

        private async void CheckConflicts(ActionDefinition action)
        {
            int request = ++actionVersion;
            if (!action.Enabled || action.Key.Length == 0)
            {
                Actions.Message("已保存 · " + action.Title, 0, '\0');
                return;
            }
            Actions.Message("正在检查 " + action.Key + " 在所选场景中的占用情况…", 0, '\0');
            try
            {
                var scenes = SceneMap.Values.Where(s => (s & action.Scopes) != 0 ||
                    (s == MenuScene.DesktopBackground && (action.Scopes & MenuScene.DirectoryBackground) != 0)).ToArray();
                ProbeOutcome[] results = await Task.WhenAll(scenes.Select(s => probe(s)));
                if (request != actionVersion)
                    return;
                char key = action.Key[0];
                for (int i = 0; i < scenes.Length; ++i)
                {
                    var slot = new HotkeyMatrixBuilder(scenes[i], results[i], index).Build()[key - 'A'];
                    if (!slot.Owners.Any(o => o.Entry == null ||
                        !o.Entry.Path.EndsWith(@"\RightLoom." + action.Id, StringComparison.OrdinalIgnoreCase)) &&
                        slot.Owners.Count <= 1)
                        continue;
                    Actions.Message(CleanerView.SceneNames[Array.IndexOf(SceneMap.Values, scenes[i])] + " · " + key +
                        " 已被其他菜单项占用" + (results[i].Live ? "" : "（注册表分析）"), scenes[i], key);
                    return;
                }
                Actions.Message(results.All(r => r.Live) ? "所选场景未发现撞键" : "注册表未发现撞键，部分场景未能获取真实菜单", 0, key);
            }
            catch (Exception error)
            {
                if (request == actionVersion)
                    Actions.Message("检查未完成 · " + error.Message, 0, '\0');
            }
        }

        private void Remove(ActionDefinition action)
        {
            if (!ModalDialog.Ask(owner, look, "删除自定义动作？", action.Title + " 可在操作历史中恢复。", true))
                return;
            ++actionVersion;
            registrar.Delete(action.Id);
            changed(scanner.UpdateAction(index, action.Id),true);
            Actions.Display(catalog.Load(), legacy);
            Actions.Message("已删除 · " + action.Title, 0, '\0');
        }
    }
}
