using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.ExceptionServices;
using System.Security;
using System.Text;
using System.Web.Script.Serialization;

namespace RightLoom
{
    internal sealed class ProbeItem
    {
        public string RawText { get; set; }
        public string DisplayName { get; set; }
        public string Mnemonic { get; set; }
        public string Verb { get; set; }
        public bool IsSubMenu { get; set; }
        public int Position { get; set; }

        internal static ProbeItem Create(string text, string verb, bool submenu, int position)
        {
            string title = text.Split('\t')[0];
            return new ProbeItem { RawText = text, DisplayName = MnemonicParser.Display(title),
                Mnemonic = MnemonicParser.Extract(title).ToString(), Verb = verb, IsSubMenu = submenu, Position = position };
        }
    }

    internal sealed class ProbeResult
    {
        public List<ProbeItem> Items { get; set; }
        public string Error { get; set; }

        public ProbeResult()
        {
            Items = new List<ProbeItem>();
        }
    }

    internal static class MenuProbe
    {
        internal static int Run(string[] args)
        {
            if (args.Length != 3 && !(args.Length == 5 && args[3] == "--out"))
                return 2;
            ProbeResult result;
            ShellMenuNative.SetErrorMode(0x0001 | 0x0002);
            try
            {
                using (PrivateUserHive isolation = PrivateUserHive.ForTestSession())
                {
                    MenuScene scene = SceneMap.Parse(args[1]);
                    result = Capture(scene, args[2]);
                }
            }
            catch (Exception error)
            {
                result = new ProbeResult { Error = error.Message };
            }
            if (args.Length == 5)
                AtomicJson.Save(Path.GetFullPath(args[4]), result);
            else
            {
                using (StreamWriter writer = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)))
                    writer.WriteLine(new JavaScriptSerializer().Serialize(result));
            }
            return result.Error == null ? 0 : 1;
        }

        private static ProbeResult Capture(MenuScene scene, string path)
        {
            bool file = scene == MenuScene.AllFiles;
            if (file ? !File.Exists(path) : !Directory.Exists(path))
                throw new IOException("探测目标不存在或与场景不符。");
            bool background = scene == MenuScene.DirectoryBackground || scene == MenuScene.DesktopBackground;
            path = Path.GetFullPath(path);
            if (scene == MenuScene.DesktopBackground)
                path = "shell:Desktop";
            if (scene == MenuScene.Drives)
                path = Path.GetPathRoot(path);
            IntPtr pidl = IntPtr.Zero;
            IShellFolder folder = null;
            IContextMenu context = null;
            Guid folderId = typeof(IShellFolder).GUID;
            Guid menuId = typeof(IContextMenu).GUID;
            try
            {
                Marshal.ThrowExceptionForHR(ShellMenuNative.SHParseDisplayName(path, IntPtr.Zero, out pidl, 0, IntPtr.Zero));
                if (background)
                {
                    Marshal.ThrowExceptionForHR(ShellMenuNative.SHBindToObject(IntPtr.Zero, pidl, IntPtr.Zero, ref folderId, out folder));
                    context = BackgroundMenu(folder, menuId);
                }
                else
                {
                    IntPtr child;
                    Marshal.ThrowExceptionForHR(ShellMenuNative.SHBindToParent(pidl, ref folderId, out folder, out child));
                    Marshal.ThrowExceptionForHR(folder.GetUIObjectOf(IntPtr.Zero, 1, ref child, ref menuId, IntPtr.Zero, out context));
                }
                return Read(context);
            }
            finally
            {
                if (context != null)
                    Marshal.ReleaseComObject(context);
                if (folder != null)
                    Marshal.ReleaseComObject(folder);
                Marshal.FreeCoTaskMem(pidl);
            }
        }

        private static IContextMenu BackgroundMenu(IShellFolder folder, Guid menuId)
        {
            IntPtr pointer = IntPtr.Zero;
            try
            {
                pointer = CreateBackground(folder, menuId);
                if (pointer == IntPtr.Zero)
                    throw new NotSupportedException("此目录不提供空白处菜单。");
                return (IContextMenu)Marshal.GetObjectForIUnknown(pointer);
            }
            finally
            {
                if (pointer != IntPtr.Zero)
                    Marshal.Release(pointer);
            }
        }

        // Some filesystem folders fault inside CreateViewObject when the shell
        // class is unavailable. End this one-shot probe without using its output
        // pointer. The desktop process never installs a native exception handler.
        [HandleProcessCorruptedStateExceptions, SecurityCritical]
        private static IntPtr CreateBackground(IShellFolder folder, Guid menuId)
        {
            IntPtr pointer;
            try
            {
                Marshal.ThrowExceptionForHR(folder.CreateViewObject(IntPtr.Zero, ref menuId, out pointer));
            }
            catch (AccessViolationException)
            {
                throw new NotSupportedException("系统未能创建此场景的空白处菜单。");
            }
            return pointer;
        }

        private static ProbeResult Read(IContextMenu context)
        {
            ProbeResult result = new ProbeResult();
            IntPtr menu = ShellMenuNative.CreatePopupMenu();
            if (menu == IntPtr.Zero)
                throw new Win32Exception();
            try
            {
                Marshal.ThrowExceptionForHR(context.QueryContextMenu(menu, 0, 1, 0x7fff, 0));
                int count = ShellMenuNative.GetMenuItemCount(menu);
                if (count < 0)
                    throw new Win32Exception();
                for (int i = 0; i < count; ++i)
                {
                    ShellMenuNative.ItemInfo info = new ShellMenuNative.ItemInfo();
                    info.size = (uint)Marshal.SizeOf(info);
                    info.mask = 0x100 | 0x40 | 0x4 | 0x2; // FTYPE, STRING, SUBMENU, ID
                    if (!ShellMenuNative.GetMenuItemInfoW(menu, (uint)i, true, ref info))
                        throw new Win32Exception();
                    if ((info.type & 0x800) != 0)
                        continue;
                    info.length = checked(info.length + 1);
                    info.text = Marshal.AllocCoTaskMem(checked((int)info.length * 2));
                    try
                    {
                        if (!ShellMenuNative.GetMenuItemInfoW(menu, (uint)i, true, ref info))
                            throw new Win32Exception();
                        StringBuilder verb = new StringBuilder(512);
                        bool known = info.id >= 1 && info.id <= 0x7fff &&
                            context.GetCommandString(new UIntPtr(info.id - 1), 4, IntPtr.Zero, verb, 512) == 0;
                        result.Items.Add(ProbeItem.Create(Marshal.PtrToStringUni(info.text, (int)info.length),
                            known ? verb.ToString() : "", info.submenu != IntPtr.Zero, i));
                    }
                    finally
                    {
                        Marshal.FreeCoTaskMem(info.text);
                    }
                }
                return result;
            }
            finally
            {
                ShellMenuNative.DestroyMenu(menu);
            }
        }
    }
}
