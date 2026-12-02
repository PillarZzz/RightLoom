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
        public bool IsSeparator { get; set; }
        public bool IsDefault { get; set; }
        public string IconPng { get; set; }
        public bool IsModernCommand { get; set; }
        public string OwnerClsid { get; set; }
        public int Position { get; set; }

        internal static ProbeItem Create(string text, string verb, bool submenu, int position)
        {
            string title = text.Split('\t')[0];
            Guid id;
            bool modern = Guid.TryParseExact(verb, "B", out id);
            return new ProbeItem { RawText = text, DisplayName = MnemonicParser.Display(title),
                IsModernCommand = modern, OwnerClsid = modern ? id.ToString("B").ToUpperInvariant() : null,
                Mnemonic = MnemonicParser.Extract(title).ToString(), Verb = verb, IsSubMenu = submenu, Position = position };
        }
    }

    internal sealed class ProbeResult
    {
        public List<ProbeItem> Items { get; set; }
        public string Error { get; set; }
        public List<ProbeAttribution> Attributions { get; set; }

        public ProbeResult()
        {
            Items = new List<ProbeItem>();
            Attributions = new List<ProbeAttribution>();
        }
    }

    internal static class MenuProbe
    {
        [DllImport("ole32.dll")]
        private static extern int OleInitialize(IntPtr reserved);
        [DllImport("ole32.dll")]
        private static extern void OleUninitialize();

        internal static int InApartment(Func<int> action)
        {
            ShellMenuNative.SetErrorMode(0x0001 | 0x0002);
            using (PrivateUserHive isolation = PrivateUserHive.ForTestSession())
            {
                Marshal.ThrowExceptionForHR(OleInitialize(IntPtr.Zero));
                try { return action(); }
                finally { OleUninitialize(); }
            }
        }

        internal static int Worker()
        {
            return InApartment(delegate
            {
                var json = new JavaScriptSerializer();
                var hints = new HandlerHints();
                using (var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8))
                using (var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)))
                {
                    string line;
                    while ((line = input.ReadLine()) != null)
                    {
                        var reply = new ProbeReply();
                        try
                        {
                            var request = json.Deserialize<ProbeRequest>(line);
                            reply.Id = request.Id;
                            var scene = ProbeTarget.Preset(request.Scene).Scene;
                            reply.Result = Capture(scene, request.Path);
                            if (request.Attribute && (scene == MenuScene.AllFiles || scene == MenuScene.Folders))
                                HandlerAttribution.Collect(ProbeTarget.FromPath(request.Path), reply.Result,
                                    request.Preset && scene == MenuScene.AllFiles ? hints : null);
                        }
                        catch (Exception error)
                        {
                            reply.Result = new ProbeResult { Error = error.Message };
                        }
                        output.WriteLine(json.Serialize(reply));
                        output.Flush();
                        if (reply.Result.Error != null)
                            break;
                    }
                }
                return 0;
            });
        }

        internal static int Run(string[] args)
        {
            return InApartment(() => RunCommand(args));
        }

        private static int RunCommand(string[] args)
        {
            if (args.Length < 2)
                return 2;
            bool shortForm = args.Length == 2 || args[2].StartsWith("--", StringComparison.Ordinal);
            string output = null;
            bool attribute = true;
            for (int i = shortForm ? 2 : 3; i < args.Length; ++i)
            {
                if (args[i] == "--out" && i + 1 < args.Length)
                    output = Path.GetFullPath(args[++i]);
                else if (args[i] == "--no-attribute")
                    attribute = false;
                else if (args[i] == "--attribute")
                {
                    attribute = true;
                    if (i + 1 < args.Length && Boolean.TryParse(args[i + 1], out attribute))
                        ++i;
                    else
                        attribute = true;
                }
                else
                    return 2;
            }
            ProbeResult result;
            try
            {
                if (shortForm)
                {
                    ProbeTarget target = File.Exists(args[1]) || Directory.Exists(args[1]) ?
                        ProbeTarget.FromPath(args[1]) : ProbeTarget.Preset(args[1]);
                    using (var client = new ProbeClient(typeof(App).Assembly.Location))
                    {
                        ProbeOutcome outcome = client.Read(target, attribute);
                        result = outcome.Result ?? new ProbeResult { Error = outcome.Message };
                    }
                }
                else
                {
                    MenuScene scene = ProbeTarget.Preset(args[1]).Scene;
                    result = Capture(scene, args[2]);
                    if (attribute && (scene == MenuScene.AllFiles || scene == MenuScene.Folders))
                    {
                        if (output != null)
                            AtomicJson.Save(output, result);
                        HandlerAttribution.Collect(ProbeTarget.FromPath(args[2]), result, null);
                    }
                }
            }
            catch (Exception error)
            {
                result = new ProbeResult { Error = error.Message };
            }
            if (output != null)
                AtomicJson.Save(output, result);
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
                    context = (IContextMenu)ShellMenuNative.UiObject(folder, child, menuId);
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
            return Read(menu => context.QueryContextMenu(menu, 0, 1, 0x7fff, 0), context);
        }

        internal static ProbeResult Read(Func<IntPtr, int> populate, IContextMenu verbs = null, bool readIcons = true)
        {
            ProbeResult result = new ProbeResult();
            IntPtr menu = ShellMenuNative.CreatePopupMenu();
            if (menu == IntPtr.Zero)
                throw new Win32Exception();
            try
            {
                Marshal.ThrowExceptionForHR(populate(menu));
                int count = ShellMenuNative.GetMenuItemCount(menu);
                if (count < 0)
                    throw new Win32Exception();
                for (int i = 0; i < count; ++i)
                {
                    ShellMenuNative.ItemInfo info = new ShellMenuNative.ItemInfo();
                    info.size = (uint)Marshal.SizeOf(info);
                    info.mask = 0x100 | 0x40 | 0x4 | 0x2 | 0x01; // FTYPE, STRING, SUBMENU, ID, STATE
                    if (readIcons)
                        info.mask |= 0x80 | 0x08; // BITMAP, CHECKMARKS
                    if (!ShellMenuNative.GetMenuItemInfoW(menu, (uint)i, true, ref info))
                        throw new Win32Exception();
                    if ((info.type & 0x800) != 0)
                    {
                        ProbeItem separator = ProbeItem.Create("", "", false, i);
                        separator.IsSeparator = true;
                        result.Items.Add(separator);
                        continue;
                    }
                    info.length = checked(info.length + 1);
                    info.text = Marshal.AllocCoTaskMem(checked((int)info.length * 2));
                    try
                    {
                        if (!ShellMenuNative.GetMenuItemInfoW(menu, (uint)i, true, ref info))
                            throw new Win32Exception();
                        StringBuilder verb = new StringBuilder(512);
                        bool known = verbs != null && info.id >= 1 && info.id <= 0x7fff &&
                            verbs.GetCommandString(new UIntPtr(info.id - 1), 4, IntPtr.Zero, verb, 512) == 0;
                        var item = ProbeItem.Create(Marshal.PtrToStringUni(info.text, (int)info.length),
                            known ? verb.ToString() : "", info.submenu != IntPtr.Zero, i);
                        if (!String.IsNullOrWhiteSpace(item.DisplayName))
                        {
                            item.IsDefault = (info.state & 0x1000) != 0;
                            if (readIcons)
                            {
                                try
                                {
                                    item.IconPng = MenuIconExtractor.FromBitmap(info.bitmap) ??
                                        MenuIconExtractor.FromBitmap(info.uncheckedBitmap);
                                }
                                catch (Exception)
                                {
                                    // A broken extension bitmap must not discard its command or subsequent items.
                                }
                            }
                            result.Items.Add(item);
                        }
                    }
                    finally
                    {
                        Marshal.FreeCoTaskMem(info.text);
                    }
                }
                result.Items = MenuSequence.Clean(result.Items, i => i.IsSeparator, i => i.DisplayName);
                return result;
            }
            finally
            {
                ShellMenuNative.DestroyMenu(menu);
            }
        }
    }
}
