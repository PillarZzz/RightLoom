using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RightLoom
{
    internal sealed class SidebarView : Border
    {
        internal static readonly string[] Titles = { "菜单清理", "快捷键台", "动作库", "快照巡检", "操作历史" };
        private static readonly string[] Icons = { "overview", "keys", "actions", "snapshot", "history" };
        private readonly Button[] links = new Button[Titles.Length];

        internal SidebarView(Action<int> navigate)
        {
            SetResourceReference(BackgroundProperty, "Rail");
            SetResourceReference(BorderBrushProperty, "Line");
            BorderThickness = new Thickness(0, 0, 1, 0);
            StackPanel rail = new StackPanel { Margin = new Thickness(12, 24, 12, 0) };
            Child = rail;
            StackPanel brand = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 0, 0, 36) };
            brand.Children.Add(new Image { Source = (ImageSource)FindResource("AppMark"), Width = 36, Height = 36 });
            StackPanel name = new StackPanel { Margin = new Thickness(8, 0, 0, 0) };
            name.Children.Add(Look.Text(App.DisplayName, 20, "Ink"));
            name.Children.Add(Look.Text(App.EnglishName, 12, "Quiet"));
            brand.Children.Add(name);
            rail.Children.Add(brand);
            for (int i = 0; i < Titles.Length; ++i)
            {
                int page = i;
                Button button = Look.ButtonFor(Titles[i], delegate
                {
                    navigate(page);
                });
                StackPanel label = new StackPanel { Orientation = Orientation.Horizontal };
                label.Children.Add(Look.Icon(Icons[i]));
                label.Children.Add(Look.Text(Titles[i], 14, "Ink"));
                button.Content = label;
                System.Windows.Automation.AutomationProperties.SetName(button, Titles[i]);
                button.HorizontalContentAlignment = HorizontalAlignment.Left;
                button.Margin = new Thickness(0, 0, 0, 6);
                links[i] = button;
                rail.Children.Add(button);
            }
        }

        internal void SelectPage(int page)
        {
            for (int i = 0; i < links.Length; ++i)
                links[i].SetResourceReference(Button.BackgroundProperty, i == page ? "Selected" : "Rail");
        }
    }
}
