using System;
using System.Runtime.InteropServices;
using System.Text;

namespace RightLoom
{
    [ComImport, Guid("000214E6-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IShellFolder
    {
        void ParseDisplayName();
        void EnumObjects();
        void BindToObject();
        void BindToStorage();
        void CompareIDs();
        [PreserveSig]
        int CreateViewObject(IntPtr owner, ref Guid iid, out IntPtr context);
        void GetAttributesOf();
        [PreserveSig]
        int GetUIObjectOf(IntPtr owner, uint count, ref IntPtr child, ref Guid iid, IntPtr reserved, out IContextMenu context);
    }

    [ComImport, Guid("000214E4-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IContextMenu
    {
        [PreserveSig]
        int QueryContextMenu(IntPtr menu, uint index, uint first, uint last, uint flags);
        void InvokeCommand();
        [PreserveSig]
        int GetCommandString(UIntPtr offset, uint flags, IntPtr reserved,
            [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder verb, uint capacity);
    }

    internal static class ShellMenuNative
    {
        [DllImport("kernel32")]
        internal static extern uint SetErrorMode(uint mode);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct ItemInfo
        {
            internal uint size, mask, type, state, id;
            internal IntPtr submenu, checkedBitmap, uncheckedBitmap, data, text;
            internal uint length;
            internal IntPtr bitmap;
        }

        [DllImport("shell32", CharSet = CharSet.Unicode, ExactSpelling = true)]
        internal static extern int SHParseDisplayName(string path, IntPtr bind, out IntPtr pidl, uint flags, IntPtr attrs);
        [DllImport("shell32", ExactSpelling = true)]
        internal static extern int SHBindToParent(IntPtr pidl, ref Guid iid, out IShellFolder folder, out IntPtr child);
        [DllImport("shell32", ExactSpelling = true)]
        internal static extern int SHBindToObject(IntPtr parent, IntPtr pidl, IntPtr bind, ref Guid iid, out IShellFolder folder);
        [DllImport("user32", SetLastError = true)]
        internal static extern IntPtr CreatePopupMenu();
        [DllImport("user32")]
        internal static extern bool DestroyMenu(IntPtr menu);
        [DllImport("user32", SetLastError = true)]
        internal static extern int GetMenuItemCount(IntPtr menu);
        [DllImport("user32", ExactSpelling = true, SetLastError = true)]
        internal static extern bool GetMenuItemInfoW(IntPtr menu, uint position, bool byPosition, ref ItemInfo info);
    }
}
