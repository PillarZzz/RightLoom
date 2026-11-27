using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace RightLoom
{
    internal sealed class ActionRowView : Border
    {
        private readonly Action<ActionDefinition> save;
        private readonly TextBlock title = Look.Text("", 16, "Ink");
        private readonly TextBlock state = Look.Text("", 12, "Quiet");
        private readonly Button keyButton, scopesButton, bindButton;
        private readonly CheckBox toggle;
        private ActionDefinition action;
        private MenuScene bindScene;
        private char bindKey;

        internal ActionRowView(ActionDefinition initial, Action<ActionDefinition> edit, Action<ActionDefinition> save,
            Action<ActionDefinition> remove)
        {
            this.save = save;
            CornerRadius = new CornerRadius(7);
            BorderThickness = new Thickness(0);
            Margin = new Thickness(0, 0, 0, 5);
            Padding = new Thickness(12, 7, 8, 7);
            SetResourceReference(BackgroundProperty, "Surface");
            SetResourceReference(BorderBrushProperty, "Line");
            DockPanel row = new DockPanel();
            Child = row;
            WrapPanel commands = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(commands, Dock.Right);
            row.Children.Add(commands);
            bindButton = Button(commands, "", delegate
            {
                ActionDefinition next = action.Copy();
                next.Enabled = true;
                next.Key = bindKey.ToString();
                next.Scopes |= bindScene;
                save(next);
            });
            Button(commands, "编辑", () => edit(action));
            if (!ActionCatalog.IsBuiltin(initial.Id))
                Button(commands, "删除", () => remove(action));
            toggle = new CheckBox { Margin = new Thickness(12,0,4,0) };
            toggle.SetResourceReference(StyleProperty, "ToggleSwitch");
            commands.Children.Add(toggle);
            toggle.Click += delegate
            {
                ActionDefinition next = action.Copy();
                next.Enabled = !next.Enabled;
                try { save(next); }
                finally { toggle.IsChecked = action.Enabled; }
            };
            keyButton = Button(row, "", ChooseKey);
            keyButton.SetResourceReference(StyleProperty, "Keycap");
            keyButton.Width = 36;
            keyButton.Margin = new Thickness(0, 0, 12, 0);
            keyButton.VerticalAlignment = VerticalAlignment.Center;
            keyButton.FontSize = 17;
            keyButton.ToolTip = "修改快捷键";
            StackPanel name = new StackPanel();
            name.Children.Add(title);
            WrapPanel meta = new WrapPanel();
            state.VerticalAlignment = VerticalAlignment.Center;
            meta.Children.Add(state);
            scopesButton = Button(meta, "", ChooseScopes);
            scopesButton.Padding = new Thickness(5, 1, 5, 1);
            scopesButton.FontSize = 12;
            scopesButton.ToolTip = "修改右键场景";
            name.Children.Add(meta);
            row.Children.Add(name);
        }

        internal void EndBind()
        {
            bindScene = 0;
            bindButton.Visibility = Visibility.Collapsed;
        }

        internal void Update(ActionDefinition data, MenuScene scene, char key)
        {
            action = data;
            bindScene = scene;
            bindKey = key;
            bindButton.Content = scene == 0 ? "" : "绑定 " + key;
            bindButton.Visibility = scene == 0 ? Visibility.Collapsed : Visibility.Visible;
            toggle.IsChecked = action.Enabled;
            toggle.ToolTip = (action.Enabled ? "停用" : "启用") + action.Title;
            System.Windows.Automation.AutomationProperties.SetName(toggle, (string)toggle.ToolTip);
            StudioControls.ColorKey(keyButton, action.Enabled ? HotkeyState.Unique : HotkeyState.Free);
            keyButton.Content = String.IsNullOrEmpty(action.Key) ? "—" : action.Key;
            title.Text = action.Title;
            state.Text = action.Enabled ? "已启用  ·  " : "未启用  ·  ";
            state.SetResourceReference(TextBlock.ForegroundProperty, action.Enabled ? "Success" : "Quiet");
            var scopes = Enumerable.Range(0, 5).Where(i => (action.Scopes & SceneMap.Values[i]) != 0)
                .Select(i => CleanerView.SceneNames[i]).ToArray();
            string sceneNames = String.Join(" / ", scopes);
            scopesButton.Content = scopes.Length > 3 ? scopes.Length + " 个场景" : sceneNames;
            scopesButton.ToolTip = "修改场景 · " + sceneNames;
        }

        private static Button Button(Panel panel, string caption, Action click)
        {
            Button button = Look.ButtonFor(caption, click);
            button.Padding = new Thickness(9, 5, 9, 5);
            panel.Children.Add(button);
            return button;
        }

        private void ChooseKey()
        {
            ContextMenu menu = Menu(keyButton);
            UniformGrid grid = new UniformGrid { Columns = 7 };
            foreach (char key in Enumerable.Range('A', 26).Select(i => (char)i))
            {
                Button cap = Button(grid, key.ToString(), delegate
                {
                    menu.IsOpen = false;
                    SetKey(key.ToString());
                });
                if (action.Key == key.ToString())
                    cap.SetResourceReference(Control.BackgroundProperty, "Selected");
            }
            var host = new MenuItem { Header = grid, StaysOpenOnClick = true };
            menu.Items.Add(host);
            MenuItem clear = new MenuItem { Header = "移除快捷键" };
            clear.Click += delegate { SetKey(""); };
            menu.Items.Add(clear);
            menu.IsOpen = true;
        }

        private void SetKey(string key)
        {
            if (key == action.Key)
                return;
            ActionDefinition next = action.Copy();
            next.Key = key;
            save(next);
        }

        private void ChooseScopes()
        {
            ContextMenu menu = Menu(scopesButton);
            for (int i = 0; i < SceneMap.Values.Length; ++i)
            {
                MenuScene scene = SceneMap.Values[i];
                MenuItem item = new MenuItem { Header = CleanerView.SceneNames[i], IsCheckable = true,
                    IsChecked = (action.Scopes & scene) != 0, IsEnabled = action.Scopes != scene };
                item.Click += delegate
                {
                    ActionDefinition next = action.Copy();
                    next.Scopes ^= scene;
                    save(next);
                };
                menu.Items.Add(item);
            }
            menu.IsOpen = true;
        }

        private static ContextMenu Menu(Button anchor)
        {
            ContextMenu menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom };
            menu.SetResourceReference(Control.BackgroundProperty, "Surface");
            menu.SetResourceReference(Control.ForegroundProperty, "Ink");
            return menu;
        }
    }
}
