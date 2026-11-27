using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace RightLoom
{
    internal sealed class HotkeyStudioView : DockPanel
    {
        private readonly KeyboardMatrixControl matrix;
        private readonly TextBlock status = Look.Text("", 12, "Accent");
        private readonly TextBlock heading = Look.Text("", 18, "Ink");
        private readonly StackPanel owners = new StackPanel();
        private readonly TextBlock evidence = Look.Text("", 13, "Quiet");
        private readonly TextBlock legend = Look.Text("", 12, "Quiet");
        private readonly Button[] scopes = new Button[5];
        private readonly Action<HotkeyOwner, Resolution, char> resolve;
        private readonly Action<MenuScene, char> bind;
        private readonly Action<MenuScene> probe;
        private HotkeySlot[] slots;
        private readonly Dictionary<HotkeyOwner, FrameworkElement> rows = new Dictionary<HotkeyOwner, FrameworkElement>();
        private readonly Button bindButton;
        internal MenuScene Scene { get; private set; }
        internal char Selected { get; private set; }

        internal HotkeyStudioView(Action<MenuScene> probe, Action<HotkeyOwner, Resolution, char> resolve,
            Action<MenuScene, char> bind)
        {
            this.probe = probe;
            this.resolve = resolve;
            this.bind = bind;
            Scene = MenuScene.AllFiles;
            Selected = 'F';
            Margin = new Thickness(22, 16, 15, 12);
            StackPanel top = new StackPanel();
            SetDock(top, Dock.Top);
            Children.Add(top);
            DockPanel header = new DockPanel();
            Button retry = Look.ButtonFor("重新探测", () => probe(Scene));
            SetDock(retry, Dock.Right);
            header.Children.Add(retry);
            Border badge = Look.Surface(status, "Selected", new Thickness(0));
            badge.CornerRadius = new CornerRadius(12);
            badge.Padding = new Thickness(10, 4, 10, 4);
            badge.VerticalAlignment = VerticalAlignment.Center;
            badge.Margin = new Thickness(4, 0, 8, 0);
            SetDock(badge, Dock.Right);
            header.Children.Add(badge);
            TextBlock title = Look.Text("快捷键台", 26, "Ink");
            title.FontWeight = FontWeights.SemiBold;
            header.Children.Add(title);
            top.Children.Add(header);
            WrapPanel bar = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            for (int i = 0; i < scopes.Length; ++i)
            {
                MenuScene scene = SceneMap.Values[i];
                scopes[i] = Look.ButtonFor(CleanerView.SceneNames[i], () => Open(scene, Selected));
                scopes[i].Padding = new Thickness(10, 5, 10, 5);
                bar.Children.Add(scopes[i]);
            }
            top.Children.Add(bar);
            legend.Margin = new Thickness(0, 10, 0, 0);
            top.Children.Add(legend);
            matrix = new KeyboardMatrixControl(Select);
            top.Children.Add(matrix);
            top.Children.Add(heading);
            bindButton = Look.ButtonFor("绑定动作到此键", () => this.bind(Scene, Selected));
            bindButton.HorizontalAlignment = HorizontalAlignment.Left;
            owners.Children.Add(bindButton);
            Grid lower = new Grid { Margin = new Thickness(0, 5, 0, 0) };
            lower.ColumnDefinitions.Add(new ColumnDefinition());
            lower.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.38, GridUnitType.Star) });
            lower.Children.Add(new ScrollViewer { Content = owners, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            StackPanel details = new StackPanel();
            details.Children.Add(Look.Text("菜单来源", 14, "Ink"));
            evidence.Margin = new Thickness(0, 8, 0, 0);
            details.Children.Add(evidence);
            Border side = Look.Surface(new ScrollViewer { Content = details, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
                "Rail", new Thickness(0));
            side.Padding = new Thickness(12);
            side.Margin = new Thickness(8, 0, 0, 0);
            side.CornerRadius = new CornerRadius(7);
            Grid.SetColumn(side, 1);
            lower.Children.Add(side);
            Children.Add(lower);
            SizeChanged += delegate
            {
                matrix.Columns = ActualHeight < 450 ? 9 : 7;
            };
        }

        internal void Open(MenuScene scene, char key)
        {
            Preselect(scene, key);
            probe(scene);
        }

        internal void Preselect(MenuScene scene, char key)
        {
            Scene = scene;
            Selected = key;
            for (int i = 0; i < scopes.Length; ++i)
                scopes[i].SetResourceReference(Button.BackgroundProperty, SceneMap.Values[i] == scene ? "Selected" : "Surface");
        }

        internal void Present(HotkeySlot[] next, string message)
        {
            slots = next;
            owners.IsEnabled = message != "正在探测…";
            legend.Text = "独占直达  " + next.Count(s => s.State == HotkeyState.Unique) + "     键位冲突  " +
                next.Count(s => s.State == HotkeyState.Conflict) + "     空闲  " + next.Count(s => s.State == HotkeyState.Free);
            status.Text = message.Length > 30 ? "仅注册表分析" : message;
            status.ToolTip = message;
            Select(Selected);
        }

        private void Select(char key)
        {
            Selected = key;
            if (slots == null)
                return;
            matrix.Show(slots, key);
            HotkeySlot slot = slots[key - 'A'];
            evidence.Text = slot.Owners.Count == 0 ? "此场景中未发现占用 " + key + " 的菜单项。" :
                String.Join("\n\n", slot.Owners.Select(SourceDetail));
            heading.Text = key + "   " + (slot.State == HotkeyState.Free ? "空闲键位" : slot.State == HotkeyState.Unique ?
                "独占直达" : "键位冲突 · " + slot.Owners.Count + " 项");
            foreach (var removed in rows.Keys.Except(slot.Owners).ToList())
            {
                owners.Children.Remove(rows[removed]);
                rows.Remove(removed);
            }
            bindButton.Visibility = slot.State == HotkeyState.Free ? Visibility.Visible : Visibility.Collapsed;
            foreach (HotkeyOwner owner in slot.Owners.Where(o => !rows.ContainsKey(o)))
            {
                FrameworkElement row = Row(owner);
                owners.Children.Add(row);
                rows.Add(owner, row);
            }
            var free = slots.FirstOrDefault(s => s.State == HotkeyState.Free);
            foreach (FrameworkElement row in rows.Values)
            {
                Button rekey = row.Tag as Button;
                if (rekey != null)
                {
                    rekey.Visibility = free == null ? Visibility.Collapsed : Visibility.Visible;
                    if (free != null)
                        rekey.Content = "改为 " + free.Key;
                }
            }
        }

        private string SourceDetail(HotkeyOwner owner)
        {
            if (owner.Entry != null)
                return owner.Title + "\n" + SceneMap.Describe(owner.Entry.Scenes) + " · " + owner.Label +
                    "\n" + owner.Entry.RegistryPath;
            return owner.Title + "\n" + SceneMap.Describe(Scene) + " · " +
                (owner.Source == HotkeySource.SystemBuiltin ? "资源管理器内置命令" : "由右键菜单提供，注册来源未确认");
        }

        private FrameworkElement Row(HotkeyOwner owner)
        {
            DockPanel line = new DockPanel();
            Button rekey = null;
            if (owner.Source != HotkeySource.SystemBuiltin && owner.Entry != null)
            {
                WrapPanel buttons = new WrapPanel();
                SetDock(buttons, Dock.Right);
                line.Children.Add(buttons);
                if (owner.Entry.IsCom)
                    Add(buttons, "屏蔽 COM", () => resolve(owner, Resolution.Block, Selected));
                else
                {
                    rekey = Add(buttons, "改键", delegate
                    {
                        HotkeySlot free = slots.FirstOrDefault(s => s.State == HotkeyState.Free);
                        if (free != null)
                            resolve(owner, Resolution.Rekey, free.Key);
                    });
                    Add(buttons, "移入 Shift", () => resolve(owner, Resolution.Shift, Selected));
                    Add(buttons, "隐藏", () => resolve(owner, Resolution.Hide, Selected));
                }
            }
            StackPanel name = new StackPanel();
            name.Children.Add(Look.Text(owner.Title, 15, "Ink"));
            name.Children.Add(Look.Text(owner.Label, 12, "Quiet"));
            line.Children.Add(name);
            Border card = Look.Surface(line, "Surface", new Thickness(1));
            card.Tag = rekey;
            card.CornerRadius = new CornerRadius(7);
            card.Padding = new Thickness(12, 8, 8, 8);
            card.Margin = new Thickness(0, 0, 0, 4);
            return card;
        }

        private static Button Add(Panel panel, string text, Action click)
        {
            Button button = Look.ButtonFor(text, click);
            button.Padding = new Thickness(8, 4, 8, 4);
            panel.Children.Add(button);
            return button;
        }
    }
}
