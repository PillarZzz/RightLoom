using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace RightLoom
{
    internal sealed class KeyboardMatrixControl : UniformGrid
    {
        private readonly Button[] caps = new Button[26];
        private readonly TextBlock[] labels = new TextBlock[26];
        private readonly TextBlock[] letters = new TextBlock[26];
        internal char Selected { get; private set; }

        internal KeyboardMatrixControl(Action<char> select)
        {
            Columns = 7;
            Margin = new Thickness(0, 10, 0, 14);
            for (int i = 0; i < caps.Length; ++i)
            {
                char key = (char)('A' + i);
                Button button = Look.ButtonFor("", () => select(key));
                button.Padding = new Thickness(6, 4, 6, 5);
                button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                button.Margin = new Thickness(0, 0, 5, 5);
                StackPanel legend = new StackPanel();
                letters[i] = Look.Text(key.ToString(), 19, "Ink");
                letters[i].FontWeight = FontWeights.SemiBold;
                labels[i] = Look.Text("", 11, "Quiet");
                labels[i].TextWrapping = TextWrapping.NoWrap;
                labels[i].TextTrimming = TextTrimming.CharacterEllipsis;
                legend.Children.Add(letters[i]);
                legend.Children.Add(labels[i]);
                button.Content = legend;
                caps[i] = button;
                Children.Add(button);
            }
        }

        internal void Show(HotkeySlot[] slots, char selected)
        {
            Selected = selected;
            for (int i = 0; i < slots.Length; ++i)
            {
                HotkeySlot slot = slots[i];
                string label = slot.State == HotkeyState.Free ? "空闲" : slot.State == HotkeyState.Unique ?
                    slot.Owners[0].Title : slot.Owners.Count + " 项冲突";
                if (labels[i].Text != label)
                    labels[i].Text = label;
                string role = slot.State == HotkeyState.Conflict ? "Danger" : slot.State == HotkeyState.Unique ? "Success" : "Quiet";
                letters[i].SetResourceReference(TextBlock.ForegroundProperty, role);
                labels[i].SetResourceReference(TextBlock.ForegroundProperty, role);
                string surface = slot.State == HotkeyState.Conflict ? "ConflictSurface" :
                    slot.State == HotkeyState.Unique ? "UniqueSurface" : "Surface";
                if (slot.Key == selected)
                    surface = slot.State == HotkeyState.Conflict ? "SelectedConflict" : "Selected";
                caps[i].SetResourceReference(Button.BackgroundProperty, surface);
                caps[i].ToolTip = slot.Key + " · " + label;
                System.Windows.Automation.AutomationProperties.SetName(caps[i], (string)caps[i].ToolTip);
            }
        }
    }
}
