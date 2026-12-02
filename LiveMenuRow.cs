using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace RightLoom
{
    internal sealed class LiveMenuRow : ListBoxItem
    {
        internal LiveMenuItem Item { get; set; }
        private readonly TextBlock title, source, arrow, locked;
        private readonly Image icon;
        private readonly Button cap;
        private readonly CheckBox toggle;
        private bool shownInMenu;
        private HotkeyState? lastState;

        // The mirror reaches 272 DIPs at desktop width. Both text columns
        // contract in a compact window while the interactive columns stay fixed.
        private static Grid Columns()
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star), MaxWidth = 272 });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
            var divider = new Border { BorderThickness = new Thickness(0,0,1,0), IsHitTestVisible = false };
            divider.SetResourceReference(Border.BorderBrushProperty, "Separator");
            grid.Children.Add(divider);
            return grid;
        }

        private static void Cell(Grid grid, FrameworkElement element, int column)
        {
            Grid.SetColumn(element, column);
            grid.Children.Add(element);
        }

        private static TextBlock Label(string text, double size, string color)
        {
            var label = Look.Text(text, size, color);
            label.TextWrapping = TextWrapping.NoWrap;
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            label.VerticalAlignment = VerticalAlignment.Center;
            return label;
        }

        internal static Grid Header()
        {
            var grid = Columns();
            grid.Height = 28;
            string[] names = { "真实右键菜单", "来源与归属", "键位", "开关" };
            for (int i = 0; i < names.Length; i++)
            {
                var label = Label(names[i], 11.5, "Muted");
                if (i < 2)
                    label.Margin = new Thickness(10,0,4,0);
                else
                    label.HorizontalAlignment = HorizontalAlignment.Center;
                Cell(grid, label, i);
            }
            var line = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Bottom };
            line.SetResourceReference(Border.BackgroundProperty, "Separator");
            Grid.SetColumnSpan(line, 4);
            grid.Children.Add(line);
            return grid;
        }

        internal LiveMenuRow(LiveMenuItem item, Action<LiveMenuItem> flip, Action<LiveMenuItem> pickKey)
        {
            Item = item;
            SetResourceReference(StyleProperty, "MenuCanvasRow");
            var row = Columns();
            Content = row;
            if (item.IsSeparator)
            {
                var line = new Border { Height = 1, Margin = new Thickness(9,4,9,4) };
                line.SetResourceReference(Border.BackgroundProperty, "Separator");
                row.Children.Add(line);
                IsHitTestVisible = Focusable = IsEnabled = false;
                return;
            }
            row.MinHeight = 28;
            var menu = new DockPanel { Margin = new Thickness(10,0,8,0) };
            icon = new Image();
            RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
            menu.Children.Add(new Border { Width = 16, Height = 16, Margin = new Thickness(0,0,8,0), Child = icon });
            arrow = Label("›", 17, "Quiet");
            arrow.Margin = new Thickness(5,0,0,0);
            DockPanel.SetDock(arrow, Dock.Right);
            menu.Children.Add(arrow);
            title = Label("", 14, "Ink");
            menu.Children.Add(title);
            row.Children.Add(menu);

            source = Label("", 12, "Quiet");
            source.Margin = new Thickness(10,0,4,0);
            Cell(row, source, 1);
            cap = StudioControls.Cap("", () => pickKey(Item));
            cap.Height = 23;
            cap.Width = 27;
            cap.Margin = new Thickness(0);
            cap.HorizontalAlignment = HorizontalAlignment.Center;
            Cell(row, cap, 2);
            toggle = new CheckBox { HorizontalAlignment = HorizontalAlignment.Center, Focusable = false };
            toggle.SetResourceReference(StyleProperty, "ToggleSwitch");
            toggle.Click += delegate
            {
                bool before = shownInMenu;
                flip(Item);
                if (before == shownInMenu)
                    toggle.IsChecked = before;
            };
            Cell(row, toggle, 3);
            locked = Label("", 11, "Muted");
            locked.HorizontalAlignment = HorizontalAlignment.Center;
            Cell(row, locked, 3);
        }

        internal void Update(bool shown, HotkeyState state)
        {
            if (Item.IsSeparator)
                return;
            title.Text = Item.MenuCaption;
            title.FontWeight = Item.IsDefault ? FontWeights.SemiBold : FontWeights.Normal;
            title.ToolTip = title.Text;
            arrow.Visibility = Item.IsSubMenu ? Visibility.Visible : Visibility.Collapsed;
            icon.Source = Item.Icon;
            source.Text = Attribution(Item);
            source.ToolTip = source.Text;
            AutomationProperties.SetName(this, title.Text);
            cap.Content = Item.Mnemonic;
            cap.ToolTip = Item.CanEditKey ? "修改标题与快捷键" : "查看键位占用";
            cap.Visibility = String.IsNullOrEmpty(Item.Mnemonic) ? Visibility.Collapsed : Visibility.Visible;
            Tag = state == HotkeyState.Conflict ? "conflict" : null;
            if (lastState != state)
                StudioControls.ColorKey(cap,state);
            lastState = state;
            shownInMenu = shown;
            toggle.Visibility = Item.CanToggle ? Visibility.Visible : Visibility.Collapsed;
            locked.Visibility = Item.CanToggle ? Visibility.Collapsed : Visibility.Visible;
            locked.Text = Item.VendorDisplay == "Windows 内置" ? "内置" : "只读";
            toggle.IsChecked = shown;
            toggle.ToolTip = (shown ? "收起 " : "恢复 ") + Item.DisplayName +
                (Item.SiblingLabels.Length > 1 ? "（同扩展 " + Item.SiblingLabels.Length + " 项）" : "");
            AutomationProperties.SetName(toggle,(string)toggle.ToolTip);
        }

        internal static string Attribution(LiveMenuItem item)
        {
            if (item.SiblingLabels.Length > 1)
                return Vendor(item) + " · 同扩展 " + item.SiblingLabels.Length + " 项";
            return item.VendorDisplay;
        }

        internal static string Vendor(LiveMenuItem item)
        {
            return (item.VendorDisplay ?? "").Split('·')[0].Trim();
        }
    }
}
