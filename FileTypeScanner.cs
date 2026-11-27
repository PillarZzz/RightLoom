using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace RightLoom
{
    internal sealed class FileTypeScanner
    {
        private readonly IRegistryGateway gateway;
        private readonly MergedRegistry merged;
        private readonly RegistryScanner scanner;

        internal FileTypeScanner(IRegistryGateway gateway, bool fixedLocalOnly = false)
        {
            this.gateway = gateway;
            merged = new MergedRegistry(gateway);
            scanner = new RegistryScanner(gateway, fixedLocalOnly: fixedLocalOnly);
        }

        internal static bool ValidExtension(string extension)
        {
            return ValidComponent(extension) && extension.Length > 1 && extension[0] == '.' &&
                extension != "..";
        }

        private static bool ValidComponent(string value)
        {
            return !String.IsNullOrWhiteSpace(value) && value.Length <= 255 &&
                value.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && value != "." && value != "..";
        }

        internal MenuIndex Scan(string extension, bool handlersOnly = false)
        {
            var index = new MenuIndex();
            if (String.IsNullOrEmpty(extension))
                return index;
            if (!ValidExtension(extension))
                throw new ArgumentException("无效的文件扩展名。");

            string path = @"Classes\" + extension;
            var scopes = new Dictionary<string, MenuScene>(StringComparer.OrdinalIgnoreCase);
            scopes[extension] = MenuScene.AllFiles;
            scopes[@"SystemFileAssociations\" + extension] = MenuScene.AllFiles;
            RegistryScanner.ReadBranch(index, path, delegate
            {
                string progId = merged.Text(path, "");
                if (ValidComponent(progId))
                    scopes[progId] = MenuScene.AllFiles;
            });
            RegistryScanner.ReadBranch(index, ChoicePath(extension), delegate
            {
                string choice = UserProgId(extension);
                if (choice != null)
                    scopes[choice] = MenuScene.AllFiles;
            });
            RegistryScanner.ReadBranch(index, path, delegate
            {
                string perceived = merged.Text(path, "PerceivedType");
                if (ValidComponent(perceived))
                    scopes[@"SystemFileAssociations\" + perceived] = MenuScene.AllFiles;
            });
            MenuIndex found = scanner.ScanScopes(scopes, handlersOnly);
            found.Unreadable.AddRange(index.Unreadable);
            return found;
        }

        private static string ChoicePath(string extension)
        {
            return WindowsRegistryGateway.FileExts + extension + @"\UserChoice";
        }

        private string UserProgId(string extension)
        {
            RegistryData choice = gateway.Read(false, ChoicePath(extension), "ProgId");
            return choice != null && choice.Kind == Microsoft.Win32.RegistryValueKind.String &&
                ValidComponent(choice.Scalar) ? choice.Scalar : null;
        }

        internal MenuIndex ForTarget(ProbeTarget target, bool handlersOnly = false)
        {
            MenuIndex common = scanner.ScanScene(target.Scene, handlersOnly);
            if (target.Scene == MenuScene.AllFiles)
            {
                MenuIndex specific = Scan(target.Extension, handlersOnly);
                var paths = new HashSet<string>(common.Entries.Select(e => e.Path), StringComparer.OrdinalIgnoreCase);
                foreach (MenuEntry entry in specific.Entries)
                    if (paths.Add(entry.Path))
                        common.Add(entry);
                common.Unreadable.AddRange(specific.Unreadable);
            }
            return common;
        }

        internal string ClassFor(ProbeTarget target)
        {
            if (target.Scene != MenuScene.AllFiles)
                return "Directory";
            string extension = target.Extension;
            if (!ValidExtension(extension))
                return "*";
            string choice = UserProgId(extension);
            if (choice != null)
                return choice;
            string id = merged.Text(@"Classes\" + extension, "");
            return ValidComponent(id) ? id : extension;
        }
    }
}
