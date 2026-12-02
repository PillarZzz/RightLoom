using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace RightLoom
{
    internal static class MenuSequence
    {
        internal static List<T> Clean<T>(IEnumerable<T> rows, Func<T, bool> separator, Func<T, string> title) where T : class
        {
            var result = new List<T>();
            T pending = null;
            foreach (T row in rows)
            {
                if (separator(row))
                {
                    if (result.Count > 0 && pending == null)
                        pending = row;
                }
                else if (!String.IsNullOrWhiteSpace(title(row)))
                {
                    if (pending != null)
                        result.Add(pending);
                    pending = null;
                    result.Add(row);
                }
            }
            return result;
        }
    }

    internal sealed class ProbeTarget
    {
        internal readonly MenuScene Scene;
        internal readonly string Extension;
        internal readonly string CustomPath;

        private ProbeTarget(MenuScene scene, string extension, string path)
        {
            Scene = scene;
            Extension = extension;
            CustomPath = path;
        }

        internal static ProbeTarget Preset(string name)
        {
            switch ((name ?? "").ToLowerInvariant())
            {
                case "txt": case "png": case "zip": case "pdf":
                    return new ProbeTarget(MenuScene.AllFiles, "." + name.ToLowerInvariant(), null);
                case "dir-bg": return ForScene(MenuScene.DirectoryBackground);
                case "desktop-bg": return ForScene(MenuScene.DesktopBackground);
                default: return ForScene(SceneMap.Parse(name));
            }
        }

        internal static ProbeTarget ForScene(MenuScene scene)
        {
            return new ProbeTarget(scene, scene == MenuScene.AllFiles ? ".txt" : "", null);
        }

        internal void CreateSample(string path)
        {
            if (CustomPath != null)
                throw new InvalidOperationException("自选文件无需创建样本。");
            if (Scene != MenuScene.AllFiles)
            {
                Directory.CreateDirectory(path);
                return;
            }
            // Some handlers inspect content in addition to the file suffix.
            byte[] content;
            switch (Extension)
            {
                case ".png":
                    content = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAIAAACQd1PeAAAADElEQVR4nGP49esXAAXgAu+YSct+AAAAAElFTkSuQmCC");
                    break;
                case ".zip":
                    content = Convert.FromBase64String("UEsDBBQAAAAAAAAAIQD/zyTRCgAAAAoAAAAKAAAAc2FtcGxlLnR4dFJpZ2h0TG9vbQpQSwECFAAUAAAAAAAAACEA/88k0QoAAAAKAAAACgAAAAAAAAAAAAAAgAEAAAAAc2FtcGxlLnR4dFBLBQYAAAAAAQABADgAAAAyAAAAAAA=");
                    break;
                case ".pdf":
                    content = System.Text.Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n" +
                        "2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n" +
                        "3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 72 72] /Resources << >> >>\nendobj\n" +
                        "xref\n0 4\n0000000000 65535 f \n0000000009 00000 n \n0000000058 00000 n \n0000000115 00000 n \n" +
                        "trailer\n<< /Size 4 /Root 1 0 R >>\nstartxref\n201\n%%EOF\n");
                    break;
                default:
                    content = System.Text.Encoding.ASCII.GetBytes("RightLoom\n");
                    break;
            }
            File.WriteAllBytes(path, content);
        }

        internal static ProbeTarget FromPath(string path)
        {
            string full = Path.GetFullPath(path);
            if (Directory.Exists(full))
                return new ProbeTarget(String.Equals(full, Path.GetPathRoot(full), StringComparison.OrdinalIgnoreCase) ?
                    MenuScene.Drives : MenuScene.Folders, "", full);
            if (File.Exists(full))
                return new ProbeTarget(MenuScene.AllFiles, Path.GetExtension(full), full);
            throw new FileNotFoundException("探测目标不存在。", full);
        }
    }

    internal enum LiveMenuKind
    {
        RightLoomAction, StaticCommand, ClassicComHandler, Win11ModernExtension, SystemBuiltin
    }

    internal sealed class LiveMenuItem
    {
        internal string DisplayName;
        internal string Mnemonic;
        internal string MenuCaption;
        internal bool IsSeparator;
        internal bool IsSubMenu;
        internal bool IsDefault;
        internal System.Windows.Media.Imaging.BitmapSource Icon;
        internal LiveMenuKind Kind;
        internal string VendorDisplay;
        internal MenuEntry RegistryEntry;
        internal string TargetClsid;
        internal string ServerPath;
        internal string[] SiblingLabels = new string[0];
        internal bool CanToggle;
        internal bool CanShift;
        internal bool CanEditKey;

        internal void SetCaption(string display, string key, string raw)
        {
            DisplayName = display;
            Mnemonic = key != null && key.Length == 1 && key[0] >= 'A' && key[0] <= 'Z' ? key : "";
            MenuCaption = display;
            if (display == null || String.IsNullOrEmpty(key) || key.Length != 1 || !MnemonicParser.IsKey(key[0]))
                return;
            string caption = (raw ?? "").Split('\t')[0].TrimEnd();
            string ending = caption.EndsWith("...", StringComparison.Ordinal) ? "..." :
                caption.EndsWith("…", StringComparison.Ordinal) ? "…" : "";
            foreach (string hint in new[] { "(" + key + ")", "（" + key + "）" })
            {
                if (display.EndsWith(hint, StringComparison.OrdinalIgnoreCase) ||
                    display.EndsWith(hint + ending, StringComparison.OrdinalIgnoreCase))
                    return;
                if (caption.EndsWith(hint.Insert(1,"&") + ending, StringComparison.OrdinalIgnoreCase) &&
                    display.EndsWith(ending, StringComparison.Ordinal))
                {
                    MenuCaption = display.Substring(0, display.Length - ending.Length) + hint + ending;
                    return;
                }
            }
            MenuCaption = display + "(" + key + ")";
        }

        internal LiveMenuItem Copy()
        {
            return (LiveMenuItem)MemberwiseClone();
        }
    }

    internal sealed class LiveHotkeySlot
    {
        internal readonly char Key;
        internal readonly List<LiveMenuItem> Owners = new List<LiveMenuItem>();

        internal LiveHotkeySlot(char key)
        {
            Key = key;
        }

        internal HotkeyState State
        {
            get
            {
                if (Owners.Count == 0)
                    return HotkeyState.Free;
                return Owners.Count == 1 ? HotkeyState.Unique : HotkeyState.Conflict;
            }
        }
    }

    internal sealed class LiveMenuDocument
    {
        internal string Notice;
        internal string ProbeError;
        internal readonly List<LiveMenuItem> VisibleItems = new List<LiveMenuItem>();
        internal readonly List<LiveMenuItem> SuppressedItems = new List<LiveMenuItem>();
        internal readonly LiveHotkeySlot[] HotkeySlots = Enumerable.Range('A', 26)
            .Select(k => new LiveHotkeySlot((char)k)).ToArray();

        internal void UpdateSlots()
        {
            foreach (var slot in HotkeySlots)
                slot.Owners.Clear();
            foreach (var row in VisibleItems)
                IndexKey(row);
        }

        internal void AddVisible(LiveMenuItem row)
        {
            VisibleItems.Add(row);
            IndexKey(row);
        }

        private void IndexKey(LiveMenuItem row)
        {
            string key = row.Mnemonic;
            if (!row.IsSeparator && key != null && key.Length == 1 && key[0] >= 'A' && key[0] <= 'Z')
                HotkeySlots[key[0] - 'A'].Owners.Add(row);
        }
    }
}
