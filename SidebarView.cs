using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RightLoom
{
    internal sealed class SidebarView : Border
    {
        internal static readonly string[] Titles = { "右键工作台", "快捷动作", "清理与巡检", "历史与迁移" };
        private static readonly string[] Icons = { "overview", "actions", "snapshot", "history" };
        private readonly Border[] marks = new Border[Titles.Length];
        private readonly Button[] links = new Button[Titles.Length];

        internal SidebarView(Action<int> navigate)
        {
            SetResourceReference(BackgroundProperty, "Rail");
            SetResourceReference(BorderBrushProperty, "Line");
            BorderThickness = new Thickness(0);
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
                marks[i] = new Border { Width = 3, Height = 18, CornerRadius = new CornerRadius(2), Margin = new Thickness(0,0,11,0) };
                marks[i].SetResourceReference(Border.BackgroundProperty, "Accent");
                label.Children.Add(marks[i]);
                label.Children.Add(Look.Icon(Icons[i]));
                button.Padding = new Thickness(0,10,4,10);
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
                {
                links[i].Background = Brushes.Transparent;
                if (i == page)
                    links[i].SetResourceReference(Button.BackgroundProperty, "Selected");
                marks[i].Visibility = i == page ? Visibility.Visible : Visibility.Hidden;
            }
        }
    }
}
