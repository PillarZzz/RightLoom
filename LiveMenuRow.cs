using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace RightLoom
{
    internal sealed class LiveMenuRow : ListBoxItem
    {
        internal LiveMenuItem Item { get; set; }
        private readonly TextBlock title;
        private readonly TextBlock source;
        private readonly Button cap;
        private readonly CheckBox toggle;
        private readonly TextBlock locked;
        private bool shownInMenu;
        private HotkeyState? lastState;

        internal LiveMenuRow(LiveMenuItem item, Action<LiveMenuItem> flip, Action<LiveMenuItem> pickKey)
        {
            Item = item;
            SetResourceReference(StyleProperty, "MenuCanvasRow");
            if (item.IsSeparator)
            {
                var line = new Border { Height = 1, Margin = new Thickness(10,4,10,4) };
                line.SetResourceReference(Border.BackgroundProperty, "Separator");
                Content = line;
                IsHitTestVisible = Focusable = false;
                IsEnabled = false;
                return;
            }
            var row = new Grid { Margin = new Thickness(10,3,9,3), MinHeight = 28 };
            foreach (var width in new[] { new GridLength(17), new GridLength(1, GridUnitType.Star),
                GridLength.Auto, new GridLength(43) })
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
            var dot = new Border { Width = 6, Height = 6, CornerRadius = new CornerRadius(3),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            dot.SetResourceReference(Border.BackgroundProperty, item.Kind == LiveMenuKind.SystemBuiltin ? "Muted" :
                item.Kind == LiveMenuKind.RightLoomAction ? "Success" : "Accent");
            row.Children.Add(dot);
            var names = new Grid { VerticalAlignment = VerticalAlignment.Center };
            names.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MaxWidth = 245 });
            names.ColumnDefinitions.Add(new ColumnDefinition());
            title = Look.Text("", 14, "Ink");
            source = Look.Text("", 11, "Quiet");
            foreach (TextBlock label in new[] { title, source })
            {
                label.TextWrapping = TextWrapping.NoWrap;
                label.TextTrimming = TextTrimming.CharacterEllipsis;
                label.VerticalAlignment = VerticalAlignment.Center;
                names.Children.Add(label);
            }
            source.Margin = new Thickness(10,0,4,0);
            Grid.SetColumn(source,1);
            Grid.SetColumn(names,1);
            row.Children.Add(names);
            cap = StudioControls.Cap("", () => pickKey(Item));
            cap.Height = 24;
            cap.Width = 27;
            cap.Margin = new Thickness(2,0,8,0);
            Grid.SetColumn(cap,2);
            row.Children.Add(cap);
            toggle = new CheckBox { HorizontalAlignment = HorizontalAlignment.Center, Focusable = false };
            toggle.SetResourceReference(StyleProperty, "ToggleSwitch");
            toggle.Click += delegate
            {
                // A refused transaction leaves the model authoritative.
                bool before = shownInMenu;
                flip(Item);
                if (before == shownInMenu)
                    toggle.IsChecked = before;
            };
            Grid.SetColumn(toggle,3);
            row.Children.Add(toggle);
            locked = Look.Text(item.Kind == LiveMenuKind.SystemBuiltin && item.VendorDisplay == "Windows 内置" ? "内置" : "只读", 11,"Muted");
            locked.HorizontalAlignment = HorizontalAlignment.Center;
            locked.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(locked,3);
            row.Children.Add(locked);
            Content = row;
        }

        internal void Update(bool shown, HotkeyState state)
        {
            if (Item.IsSeparator)
                return;
            string label = Item.DisplayName + (Item.IsSubMenu ? "   ›" : "");
            if (lastState == state && shownInMenu == shown && title.Text == label && source.Text == Attribution(Item) &&
                Object.Equals(cap.Content,Item.Mnemonic) && (toggle.Visibility == Visibility.Visible) == Item.CanToggle)
                return;
            title.Text = label;
            source.Text = Attribution(Item);
            ToolTip = Item.DisplayName + "  ·  " + source.Text;
            AutomationProperties.SetName(this, Item.DisplayName);
            cap.Content = Item.Mnemonic;
            cap.ToolTip = Item.CanEditKey ? "修改标题与快捷键" : "查看键位占用";
            cap.Visibility = String.IsNullOrEmpty(Item.Mnemonic) ? Visibility.Collapsed : Visibility.Visible;
            Tag = state == HotkeyState.Conflict ? "conflict" : null;
            if (lastState != state)
                StudioControls.ColorKey(cap,state);
            lastState = state;
            shownInMenu = shown;
            toggle.Visibility = Item.CanToggle ? Visibility.Visible : Visibility.Collapsed;
            locked.Visibility = toggle.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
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
