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
        int GetUIObjectOf(IntPtr owner, uint count, ref IntPtr child, ref Guid iid, IntPtr reserved, out IntPtr result);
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

    [ComImport, Guid("000214E8-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IShellExtInit
    {
        [PreserveSig]
        int Initialize(IntPtr folder, [MarshalAs(UnmanagedType.Interface)] System.Runtime.InteropServices.ComTypes.IDataObject data,
            IntPtr progId);
    }

    internal static class ShellMenuNative
    {
        internal static object UiObject(IShellFolder folder, IntPtr child, Guid iid)
        {
            IntPtr result = IntPtr.Zero;
            try
            {
                Marshal.ThrowExceptionForHR(folder.GetUIObjectOf(IntPtr.Zero, 1, ref child, ref iid, IntPtr.Zero, out result));
                return Marshal.GetObjectForIUnknown(result);
            }
            finally
            {
                if (result != IntPtr.Zero)
                    Marshal.Release(result);
            }
        }

        [DllImport("ole32", ExactSpelling = true)]
        internal static extern int CoCreateInstance(ref Guid clsid, IntPtr outer, uint context, ref Guid iid,
            out IntPtr instance);

        // Use the interface ABI for vendor objects. An in-process managed
        // extension may implement a different .NET type with the same COM IID.
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        internal delegate int InitializeHandler(IntPtr self, IntPtr folder, IntPtr dataObject, IntPtr key);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        internal delegate int QueryHandlerMenu(IntPtr self, IntPtr menu, uint index, uint first, uint last, uint flags);

        internal static Delegate FirstInterfaceMethod(IntPtr pointer, Type signature)
        {
            // Slot three follows the three methods of IUnknown on both interfaces.
            IntPtr method = Marshal.ReadIntPtr(Marshal.ReadIntPtr(pointer), 3 * IntPtr.Size);
            return Marshal.GetDelegateForFunctionPointer(method, signature);
        }

        [DllImport("shell32", ExactSpelling = true)]
        private static extern bool ILRemoveLastID(IntPtr pidl);

        [DllImport("shell32", ExactSpelling = true)]
        private static extern IntPtr ILClone(IntPtr pidl);

        [DllImport("shell32", ExactSpelling = true)]
        internal static extern void ILFree(IntPtr pidl);

        internal static IntPtr CloneParent(IntPtr item)
        {
            IntPtr parent = ILClone(item);
            if (parent == IntPtr.Zero)
                throw new OutOfMemoryException();
            if (ILRemoveLastID(parent))
                return parent;
            ILFree(parent);
            throw new ArgumentException("目标没有父目录。");
        }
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
