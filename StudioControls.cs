using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RightLoom
{
    internal static class StudioControls
    {
        internal static void Primary(Button button)
        {
            button.SetResourceReference(Control.BackgroundProperty, "Accent");
            button.SetResourceReference(Control.ForegroundProperty, "Surface");
            button.FontWeight = FontWeights.SemiBold;
        }

        internal static void ColorKey(Button button, HotkeyState state)
        {
            string surface = state == HotkeyState.Free ? "SurfaceSubtle" : state == HotkeyState.Unique ? "UniqueSurface" : "ConflictSurface";
            string ink = state == HotkeyState.Free ? "Quiet" : state == HotkeyState.Unique ? "Success" : "Danger";
            button.SetResourceReference(Control.BackgroundProperty, surface);
            button.SetResourceReference(Control.ForegroundProperty, ink);
            button.SetResourceReference(Control.BorderBrushProperty, state == HotkeyState.Free ? "Line" : ink);
        }

        internal static Button Cap(string label, Action click)
        {
            var button = Look.ButtonFor(label, click);
            button.SetResourceReference(FrameworkElement.StyleProperty, "Keycap");
            return button;
        }

        internal static TextBlock Heading(string text, double size)
        {
            var label = Look.Text(text, size, "Ink");
            label.FontWeight = FontWeights.SemiBold;
            return label;
        }

        internal static void Top(DockPanel parent, UIElement child)
        {
            DockPanel.SetDock(child, Dock.Top);
            parent.Children.Add(child);
        }
    }

    internal sealed class Segments : Border
    {
        private readonly Button[] options;

        internal Segments(string[] labels, Action<int> select)
        {
            SetResourceReference(StyleProperty, "SegmentedBar");
            HorizontalAlignment = HorizontalAlignment.Left;
            var strip = new WrapPanel();
            Child = strip;
            options = new Button[labels.Length];
            for (int i = 0; i < labels.Length; i++)
            {
                int index = i;
                var button = Look.ButtonFor(labels[i], () => select(index));
                button.Padding = new Thickness(10,5,10,5);
                button.Margin = new Thickness(0);
                options[i] = button;
                strip.Children.Add(button);
            }
            Select(0);
        }

        internal void Label(int index, string text)
        {
            options[index].Content = text;
        }

        internal void Select(int index)
        {
            for (int i = 0; i < options.Length; i++)
            {
                Button button = options[i];
                button.Background = Brushes.Transparent;
                if (index == i)
                    button.SetResourceReference(Control.BackgroundProperty, "Surface");
                button.SetResourceReference(Control.ForegroundProperty, index == i ? "Ink" : "Quiet");
                button.FontWeight = index == i ? FontWeights.SemiBold : FontWeights.Normal;
            }
        }
    }
}
