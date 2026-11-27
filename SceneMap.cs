using System;

namespace RightLoom
{
    internal static class SceneMap
    {
        internal static readonly string[] Classes = { "*", "Directory", @"Directory\Background", "DesktopBackground", "Drive" };
        internal static readonly MenuScene[] Values = { MenuScene.AllFiles, MenuScene.Folders,
            MenuScene.DirectoryBackground, MenuScene.DesktopBackground, MenuScene.Drives };

        internal static string Describe(MenuScene scopes)
        {
            var names = new System.Collections.Generic.List<string>();
            for (int i = 0; i < Values.Length; ++i)
                if ((scopes & Values[i]) != 0)
                    names.Add(CleanerView.SceneNames[i]);
            return String.Join("、", names);
        }

        internal static MenuScene Parse(string value)
        {
            string[] aliases = { "file", "folder", "directory-background", "desktop", "drive" };
            for (int i = 0; i < Values.Length; ++i)
                if (String.Equals(value, Values[i].ToString(), StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(value, Classes[i], StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(value, aliases[i], StringComparison.OrdinalIgnoreCase))
                    return Values[i];
            throw new ArgumentException("未知的菜单场景。");
        }
    }
}
