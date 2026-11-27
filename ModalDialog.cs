using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RightLoom
{
    internal sealed class ModalDialog : Window
    {
        private ModalDialog(Window owner, Look look, string title, string message, bool confirm)
        {
            Owner = owner;
            Title = title;
            Width = 400;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStyle = WindowStyle.None;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            look.Frame(this);
            StackPanel body = new StackPanel { Margin = new Thickness(26) };
            TextBlock heading = Look.Text(title, 21, "Ink");
            heading.FontWeight = FontWeights.SemiBold;
            body.Children.Add(heading);
            TextBlock explanation = Look.Text(message, 14, "Quiet");
            explanation.Margin = new Thickness(0, 12, 0, 22);
            body.Children.Add(explanation);
            StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            if (confirm)
                row.Children.Add(new Button { Content = "取消", IsCancel = true, Margin = new Thickness(0, 0, 8, 0) });
            Button accept = new Button { Content = confirm ? "确认" : "知道了", IsDefault = true };
            accept.SetResourceReference(Button.BackgroundProperty, "Selected");
            accept.Click += delegate
            {
                DialogResult = true;
            };
            row.Children.Add(accept);
            body.Children.Add(row);
            Content = body;
            PreviewKeyDown += delegate (object sender, System.Windows.Input.KeyEventArgs e)
            {
                if (e.Key == System.Windows.Input.Key.Escape)
                    DialogResult = false;
            };
        }

        internal static bool Ask(Window owner, Look look, string title, string text, bool confirm)
        {
            Grid shell = owner.Content as Grid;
            Border shade = new Border { Background = new SolidColorBrush(Color.FromArgb(65, 0, 0, 0)) };
            Grid.SetColumnSpan(shade, 8);
            Grid.SetRowSpan(shade, 8);
            if (shell != null)
                shell.Children.Add(shade);
            try
            {
                return new ModalDialog(owner, look, title, text, confirm).ShowDialog() == true;
            }
            finally
            {
                if (shell != null)
                    shell.Children.Remove(shade);
            }
        }
    }
}
