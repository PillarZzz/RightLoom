using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace RightLoom
{
    internal sealed class ActionsView : DockPanel
    {
        private readonly StackPanel list = new StackPanel();
        private readonly Dictionary<string, ActionRowView> rows = new Dictionary<string, ActionRowView>();
        private readonly Action<ActionDefinition> edit;
        private readonly Action<ActionDefinition> save;
        private readonly Action<ActionDefinition> remove;
        private readonly Button migration;
        private readonly Button jump;
        private readonly TextBlock notice = Look.Text("", 13, "Accent");
        private MenuScene conflictScene;
        private char conflictKey;
        private MenuScene bindScene;
        private char bindKey;

        internal ActionsView(Action<ActionDefinition> edit, Action<ActionDefinition> save, Action<ActionDefinition> remove,
            Action migrate, Action<MenuScene, char> studio)
        {
            this.edit = edit;
            this.save = save;
            this.remove = remove;
            Margin = new Thickness(22, 16, 16, 12);
            StackPanel top = new StackPanel();
            SetDock(top, Dock.Top);
            Children.Add(top);
            DockPanel header = new DockPanel();
            Button create = Look.ButtonFor("新建自定义动作", () => edit(null));
            StudioControls.Primary(create);
            SetDock(create, Dock.Right);
            header.Children.Add(create);
            migration = Look.ButtonFor("发现旧版复制路径菜单   ·   一键升级为多选极速版", migrate);
            SetDock(migration, Dock.Right);
            migration.SetResourceReference(BackgroundProperty, "AmberSurface");
            migration.HorizontalAlignment = HorizontalAlignment.Left;
            TextBlock title = Look.Text("快捷动作", 26, "Ink");
            title.FontWeight = FontWeights.SemiBold;
            header.Children.Add(title);
            top.Children.Add(header);
            top.Children.Add(migration);
            DockPanel messages = new DockPanel { Margin = new Thickness(0, 6, 0, 6) };
            jump = Look.ButtonFor("查看冲突键位", () => studio(conflictScene, conflictKey));
            SetDock(jump, Dock.Right);
            messages.Children.Add(jump);
            notice.VerticalAlignment = VerticalAlignment.Center;
            messages.Children.Add(notice);
            top.Children.Add(messages);
            Message("", 0, '\0');
            Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        }

        internal void BeginBind(MenuScene scene, char key)
        {
            bindScene = scene;
            bindKey = key;
            Message("选择动作，将 " + key + " 绑定到「" + CleanerView.SceneNames[Array.IndexOf(SceneMap.Values, scene)] + "」。", 0, key);
        }

        internal void EndBind()
        {
            if (bindScene != 0)
                foreach (var row in rows.Values)
                    row.EndBind();
            bindScene = 0;
        }

        internal void Message(string message, MenuScene scene, char key)
        {
            notice.Text = message;
            conflictScene = scene;
            conflictKey = key;
            jump.Visibility = scene == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        internal void UpdateAction(ActionDefinition action)
        {
            ActionRowView row;
            if (rows.TryGetValue(action.Id,out row))
                row.Update(action,bindScene,bindKey);
            else
            {
                row = new ActionRowView(action,edit,save,remove);
                rows.Add(action.Id,row);
                list.Children.Add(row);
                row.Update(action,bindScene,bindKey);
            }
        }

        internal void Display(List<ActionDefinition> actions, bool legacy)
        {
            migration.Visibility = legacy ? Visibility.Visible : Visibility.Collapsed;
            foreach (string id in rows.Keys.Where(id => !actions.Any(a => a.Id == id)).ToList())
            {
                list.Children.Remove(rows[id]);
                rows.Remove(id);
            }
            foreach (ActionDefinition action in actions)
            {
                UpdateAction(action);
            }
        }
    }
}
