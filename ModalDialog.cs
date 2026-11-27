using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System;

namespace RightLoom
{
    internal sealed class ModalDialog : Window
    {
        internal ModalDialog(Window owner, Look look, string title, string message, bool confirm,
            UIElement fields = null, Func<bool> validate = null, string warningAction = null)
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
            body.Children.Add(new ScrollViewer { Content = explanation, MaxHeight = SystemParameters.WorkArea.Height * 0.45,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            if (fields != null)
                body.Children.Add(fields);
            StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            if (confirm)
                row.Children.Add(new Button { Content = "取消", IsCancel = true, Margin = new Thickness(0, 0, 8, 0) });
            Button accept = new Button { Content = confirm ? "确认" : "知道了", IsDefault = true };
            accept.SetResourceReference(Button.BackgroundProperty, "Selected");
            if (warningAction != null)
            {
                accept.Content = warningAction;
                accept.SetResourceReference(Button.ForegroundProperty, "Danger");
                accept.SetResourceReference(Button.BackgroundProperty, "ConflictSurface");
            }
            accept.Click += delegate
            {
                if (validate == null || validate())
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

        internal static bool Ask(Window owner, Look look, string title, string text, bool confirm, string warningAction = null)
        {
            return ShowShaded(owner, new ModalDialog(owner, look, title, text, confirm, warningAction: warningAction));
        }

        internal static string EditCaption(Window owner, Look look, MenuEntry entry)
        {
            StackPanel fields = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
            TextBox title = Field(fields, "菜单标题", entry.Title);
            TextBox hotkey = Field(fields, "快捷键（留空可移除）", MnemonicParser.Extract(entry.Caption).ToString());
            hotkey.MaxLength = 1;
            TextBlock error = Look.Text("", 13, "Danger");
            fields.Children.Add(error);
            string caption = null;
            ModalDialog dialog = new ModalDialog(owner, look, "修改标题与快捷键", "标题会显示在选中场景的右键菜单中。", true, fields,
                delegate
                {
                    string key = hotkey.Text.Trim();
                    if (String.IsNullOrWhiteSpace(title.Text) || (key.Length > 0 && !MnemonicParser.IsKey(key[0])))
                    {
                        error.Text = "请输入标题，快捷键可使用一个英文字母或数字。";
                        return false;
                    }
                    caption = title.Text.Trim().Replace("&", "&&") +
                        (key.Length == 0 ? "" : "(&" + Char.ToUpperInvariant(key[0]) + ")");
                    return true;
                });
            dialog.Loaded += delegate
            {
                title.Focus();
                title.SelectAll();
            };
            return ShowShaded(owner, dialog) ? caption : null;
        }

        internal static TextBox Field(Panel panel, string label, string value)
        {
            panel.Children.Add(Look.Text(label, 13, "Quiet"));
            TextBox box = new TextBox { Text = value, Margin = new Thickness(0, 4, 0, 10), Padding = new Thickness(6) };
            box.SetResourceReference(TextBox.BackgroundProperty, "Surface");
            box.SetResourceReference(TextBox.ForegroundProperty, "Ink");
            panel.Children.Add(box);
            return box;
        }

        internal static bool ShowShaded(Window owner, ModalDialog dialog)
        {
            Grid shell = owner.Content as Grid;
            Border shade = new Border { Background = new SolidColorBrush(Color.FromArgb(65, 0, 0, 0)) };
            Grid.SetColumnSpan(shade, 8);
            Grid.SetRowSpan(shade, 8);
            if (shell != null)
                shell.Children.Add(shade);
            try
            {
                return dialog.ShowDialog() == true;
            }
            finally
            {
                if (shell != null)
                    shell.Children.Remove(shade);
            }
        }
    }
}
