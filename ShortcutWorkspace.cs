using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace RightLoom
{
    internal sealed class ShortcutWorkspace
    {
        internal readonly HotkeyStudioView Studio;
        internal readonly ActionsView Actions;
        private readonly ActionRegistrar registrar;
        private readonly ActionCatalog catalog;
        private readonly ConflictResolver resolver;
        private readonly Func<MenuScene, Task<ProbeOutcome>> probe;
        private readonly RegistryScanner scanner;
        private readonly Action<IEnumerable<MenuEntry>> changed;
        private readonly Action<int> navigate;
        private readonly Action<Action> execute;
        private readonly Window owner;
        private readonly Look look;
        private MenuIndex index = new MenuIndex();
        private HotkeyMatrixBuilder builder;
        private string probeMessage;
        private int version;
        private int actionVersion;
        private int page;
        private bool legacy;

        internal ShortcutWorkspace(Window owner, Look look, IRegistryGateway gateway, TransactionStore store,
            OverrideEngine overrides, RegistryScanner scanner, Action notify, Action<int> navigate, Action<Action> execute,
            Action migrate, Action<IEnumerable<MenuEntry>> changed, Func<MenuScene, Task<ProbeOutcome>> probe)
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
            resolver = new ConflictResolver(overrides);
            Studio = new HotkeyStudioView(Detect, (entry, action, key) => execute(() => Resolve(entry, action, key)), Bind);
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
            ++version;
            ++actionVersion;
            page = target;
            if (page == 1)
                Studio.Open(Studio.Scene, Studio.Selected);
            if (page == 2)
                Actions.Display(catalog.Load(), legacy);
            else
            {
                Actions.EndBind();
                Actions.Message("", 0, '\0');
            }
        }

        private void OpenStudio(MenuScene scene, char key)
        {
            Studio.Preselect(scene, key);
            navigate(1);
        }

        private void Bind(MenuScene scene, char key)
        {
            Actions.BeginBind(scene, key);
            navigate(2);
        }

        private async void Detect(MenuScene scene)
        {
            int request = ++version;
            ProbeOutcome fallback = ProbeOutcome.Fallback("正在探测");
            Show(scene, fallback, "正在探测…");
            try
            {
                ProbeOutcome result = await probe(scene);
                if (version == request)
                    Show(scene, result, result.Message);
            }
            catch (Exception error)
            {
                if (version == request)
                    Show(scene, fallback, "仅注册表分析 · " + error.Message);
            }
        }

        private void Show(MenuScene scene, ProbeOutcome result, string message)
        {
            builder = new HotkeyMatrixBuilder(scene, result, index);
            probeMessage = message;
            Studio.Present(builder.Build(), probeMessage);
        }

        private void Resolve(HotkeyOwner entry, Resolution action, char key)
        {
            ++version;
            if (action == Resolution.Rekey && entry.Source == HotkeySource.RightLoomAction)
            {
                ActionDefinition managed = catalog.Load().FirstOrDefault(a =>
                    a.Enabled && entry.Entry.Path.EndsWith(@"\RightLoom." + a.Id, StringComparison.OrdinalIgnoreCase));
                if (managed != null)
                {
                    managed.Key = key.ToString();
                    registrar.Save(managed);
                    changed(scanner.UpdateAction(index, managed.Id));
                    Studio.Present(builder.Build(), probeMessage);
                    return;
                }
            }
            resolver.Apply(entry, action, key, index);
            changed(index.Related(entry.Entry));
            Studio.Present(builder.Build(), probeMessage);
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
            changed(scanner.UpdateAction(index, action.Id));
            Actions.Display(catalog.Load(), legacy);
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
            changed(scanner.UpdateAction(index, action.Id));
            Actions.Display(catalog.Load(), legacy);
            Actions.Message("已删除 · " + action.Title, 0, '\0');
        }
    }
}
