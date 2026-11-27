using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace RightLoom
{
    internal sealed class CleanerView : DockPanel
    {
        internal static readonly string[] SceneNames = { "所有文件", "文件夹", "目录空白", "桌面", "驱动器" };
        private static readonly string[] Filters = { "全部", "活跃", "已屏蔽", "Shift 收纳", "COM 扩展", "残留项" };
        private readonly ListBox list = new ListBox();
        private readonly TextBlock count = Look.Text("", 12, "Quiet");
        private readonly TextBlock empty = Look.Text("没有符合条件的菜单项", 16, "Quiet");
        private readonly ObservableCollection<MenuEntry> visible = new ObservableCollection<MenuEntry>();
        private readonly Button[] scenes;
        private readonly Button[] filters;
        private MenuIndex index = new MenuIndex();
        private int scene;
        private int filter;
        private string query = "";

        internal MenuEntry Selected
        {
            get
            {
                return (MenuEntry)list.SelectedItem;
            }
        }

        internal CleanerView(Action<MenuEntry> select, Action<MenuEntry> toggle, Action clearSearch)
        {
            Margin = new Thickness(20, 20, 18, 14);
            TextBlock title = Look.Text("高级注册表", 20, "Ink");
            title.FontWeight = FontWeights.SemiBold;
            Top(title);
            scenes = Choices(SceneNames, delegate (int i)
            {
                scene = i;
                if (query.Length > 0)
                    clearSearch();
                else
                    Rebuild();
            });
            filters = Choices(Filters, delegate (int i)
            {
                filter = i;
                Rebuild();
            });
            count.Margin = new Thickness(1, 8, 0, 0);
            SetDock(count, Dock.Bottom);
            Children.Add(count);
            list.ItemsSource = visible;
            list.BorderThickness = new Thickness(0);
            list.SetResourceReference(BackgroundProperty, "Page");
            list.SetResourceReference(ItemsControl.ItemTemplateProperty, "MenuRow");
            list.SetResourceReference(ItemsControl.ItemContainerStyleProperty, "MenuItemRow");
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
            VirtualizingPanel.SetVirtualizationMode(list, VirtualizationMode.Recycling);
            VirtualizingPanel.SetScrollUnit(list, ScrollUnit.Pixel);
            list.SelectionChanged += delegate
            {
                select(Selected);
            };
            list.AddHandler(Button.ClickEvent, new RoutedEventHandler(delegate (object sender, RoutedEventArgs e)
            {
                CheckBox button = e.OriginalSource as CheckBox;
                if (button != null && button.DataContext is MenuEntry)
                    toggle((MenuEntry)button.DataContext);
            }));
            Grid body = new Grid { Margin = new Thickness(0, 12, 0, 0) };
            body.Children.Add(list);
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            empty.VerticalAlignment = VerticalAlignment.Center;
            empty.IsHitTestVisible = false;
            body.Children.Add(empty);
            Children.Add(body);
            Rebuild();
        }

        private void Top(UIElement child)
        {
            SetDock(child, Dock.Top);
            Children.Add(child);
        }

        private Button[] Choices(string[] labels, Action<int> choose)
        {
            WrapPanel bar = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            Button[] buttons = new Button[labels.Length];
            for (int i = 0; i < buttons.Length; ++i)
            {
                int value = i;
                buttons[i] = Look.ButtonFor(labels[i], delegate
                {
                    choose(value);
                });
                buttons[i].Padding = new Thickness(8, 4, 8, 4);
                bar.Children.Add(buttons[i]);
            }
            Top(bar);
            return buttons;
        }

        internal void SetIndex(MenuIndex data)
        {
            index = data;
            Rebuild();
        }

        internal void Search(string text)
        {
            query = text.Trim();
            Rebuild();
        }

        private bool Matches(MenuEntry entry)
        {
            if (query.Length == 0 && (entry.Scenes & (MenuScene)(1 << scene)) == 0)
                return false;
            bool included = filter == 0 || (filter == 1 && entry.Active) ||
                (filter == 2 && (entry.Hidden || entry.Blocked)) || (filter == 3 && entry.Shift) ||
                (filter == 4 && entry.IsCom) || (filter == 5 && entry.Ghost);
            if (!included || query.Length == 0)
                return included;
            return new[] { entry.Title, entry.Source, entry.Path, entry.Command, entry.Badge,
                entry.IsCom ? entry.Com.Id : null, entry.Vendor == null ? null : entry.Vendor.Path }
                .Any(s => s != null && s.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0);
        }

        private void Rebuild()
        {
            MenuEntry prior = Selected;
            visible.Clear();
            foreach (MenuEntry entry in index.Entries.Where(Matches))
                visible.Add(entry);
            list.SelectedItem = prior == null ? null : visible.FirstOrDefault(e => e.Path == prior.Path);
            if (Selected == null && visible.Count > 0)
                list.SelectedIndex = 0;
            for (int i = 0; i < scenes.Length; ++i)
                scenes[i].SetResourceReference(Button.BackgroundProperty, i == scene && query.Length == 0 ? "Selected" : "Surface");
            for (int i = 0; i < filters.Length; ++i)
                filters[i].SetResourceReference(Button.BackgroundProperty, i == filter ? "Selected" : "Surface");
            UpdateCount();
        }

        private void UpdateCount()
        {
            count.Text = (query.Length == 0 ? SceneNames[scene] : "全部场景") + "  ·  " + visible.Count + " 项";
            empty.Visibility = visible.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private static T Descendant<T>(DependencyObject parent) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); ++i)
            {
                DependencyObject child = VisualTreeHelper.GetChild(parent, i);
                T found = child as T ?? Descendant<T>(child);
                if (found != null)
                    return found;
            }
            return null;
        }

        internal void UpdateRows(IEnumerable<MenuEntry> changed)
        {
            ScrollViewer scroll = Descendant<ScrollViewer>(list);
            double offset = scroll == null ? 0 : scroll.VerticalOffset;
            int selected = list.SelectedIndex;
            bool hadFocus = list.IsKeyboardFocusWithin;
            foreach (MenuEntry entry in changed)
            {
                bool shown = visible.Contains(entry);
                bool wanted = index.Entries.Contains(entry) && Matches(entry);
                if (shown && !wanted)
                    visible.Remove(entry);
                else if (!shown && wanted)
                {
                    int pos = index.Entries.TakeWhile(e => e != entry).Count(visible.Contains);
                    visible.Insert(pos, entry);
                }
            }
            if (Selected == null && selected >= 0 && visible.Count > 0)
                list.SelectedIndex = Math.Min(selected, visible.Count - 1);
            if (hadFocus && !list.IsKeyboardFocusWithin)
            {
                ListBoxItem item = list.ItemContainerGenerator.ContainerFromItem(Selected) as ListBoxItem;
                Keyboard.Focus((IInputElement)item ?? list);
            }
            if (scroll != null)
                scroll.ScrollToVerticalOffset(offset);
            UpdateCount();
        }
    }
}
