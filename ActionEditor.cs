using System;
using System.Windows;
using System.Windows.Controls;

namespace RightLoom
{
    internal static class ActionEditor
    {
        internal static ActionDefinition Edit(Window owner, Look look, ActionDefinition original)
        {
            bool create = original == null;
            ActionDefinition value = create ? new ActionDefinition { Id = "custom-" + Guid.NewGuid().ToString("N") } : original.Copy();
            bool builtin = ActionCatalog.IsBuiltin(value.Id);
            StackPanel fields = new StackPanel();
            TextBox title = ModalDialog.Field(fields, "菜单标题", value.Title ?? "");
            TextBox key = ModalDialog.Field(fields, "快捷键（A–Z，可留空）", value.Key);
            key.MaxLength = 1;
            TextBox template = builtin ? null : ModalDialog.Field(fields, "命令模板（{path}、{dir}、{name}、{ext}）", value.Template ?? "");
            fields.Children.Add(Look.Text("右键场景", 13, "Quiet"));
            WrapPanel scopes = new WrapPanel();
            CheckBox[] boxes = new CheckBox[5];
            for (int i = 0; i < boxes.Length; ++i)
            {
                boxes[i] = Box(CleanerView.SceneNames[i], (value.Scopes & SceneMap.Values[i]) != 0);
                scopes.Children.Add(boxes[i]);
            }
            fields.Children.Add(scopes);
            CheckBox multiple = Box("允许多选", value.Multiple);
            fields.Children.Add(multiple);
            TextBlock error = Look.Text("", 13, "Danger");
            fields.Children.Add(error);
            ModalDialog dialog = new ModalDialog(owner, look, create ? "新建自定义动作" : "编辑动作", builtin ?
                "设置此动作出现的场景及其快捷键。" : "填写要启动的程序及参数，路径占位符会随选中项替换。", true, fields, delegate
            {
                value.Title = title.Text.Trim();
                value.Key = key.Text;
                value.Multiple = multiple.IsChecked == true;
                value.Scopes = 0;
                for (int i = 0; i < boxes.Length; ++i)
                    if (boxes[i].IsChecked == true)
                        value.Scopes |= SceneMap.Values[i];
                value.Template = builtin ? null : template.Text.Trim();
                try
                {
                    value.Validate();
                    return true;
                }
                catch (ArgumentException invalid)
                {
                    error.Text = invalid.Message;
                    return false;
                }
            });
            return ModalDialog.ShowShaded(owner, dialog) ? value : null;
        }

        private static CheckBox Box(string text, bool flag)
        {
            CheckBox box = new CheckBox { Content = text, IsChecked = flag, Margin = new Thickness(0, 5, 12, 8) };
            box.SetResourceReference(Control.ForegroundProperty, "Ink");
            return box;
        }
    }
}
