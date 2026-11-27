using System.Reflection;
using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

[assembly: AssemblyCompany("Loom Fixture Software")]
[assembly: AssemblyProduct("Fixture Extension")]
[assembly: AssemblyDescription("Private test module")]

namespace MenuFixture
{
    [ComVisible(true), Guid("000214E8-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IFixtureInit
    {
        [PreserveSig]
        int Initialize(IntPtr folder, IntPtr data, IntPtr progId);
    }

    [ComVisible(true), Guid("000214E4-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IFixtureMenu
    {
        [PreserveSig]
        int QueryContextMenu(IntPtr menu, uint index, uint first, uint last, uint flags);
        [PreserveSig]
        int InvokeCommand(IntPtr arguments);
        [PreserveSig]
        int GetCommandString(UIntPtr offset, uint flags, IntPtr reserved, IntPtr text, uint capacity);
    }

    [ComVisible(true), Guid("C3828270-7C81-4BC8-9122-05EDCEEA9C38"), ClassInterface(ClassInterfaceType.None)]
    public sealed class Extension : IFixtureInit, IFixtureMenu
    {
        private bool hasSelection;

        [DllImport("user32", CharSet = CharSet.Unicode)]
        private static extern bool InsertMenuW(IntPtr menu, uint at, uint flags, UIntPtr command, string label);

        [DllImport("shell32", CharSet = CharSet.Unicode)]
        private static extern bool SHGetPathFromIDListW(IntPtr pidl, StringBuilder path);

        public int Initialize(IntPtr folder, IntPtr data, IntPtr progId)
        {
            hasSelection = false;
            if (folder == IntPtr.Zero || data == IntPtr.Zero || progId == IntPtr.Zero)
                return unchecked((int)0x80070057);
            var parent = new StringBuilder(260);
            if (!SHGetPathFromIDListW(folder, parent) || !System.IO.Directory.Exists(parent.ToString()))
                return unchecked((int)0x80070003);
            // The caller owns the HKEY and IDataObject references. Inspect
            // the actual registration and CF_HDROP format the worker supplied.
            using (var borrowed = new SafeRegistryHandle(progId, false))
            using (var key = RegistryKey.FromHandle(borrowed))
            {
                if (!String.Equals(key.GetValue("FixtureMarker") as string, "private selection"))
                    return unchecked((int)0x80070002);
            }
            object wrapper = Marshal.GetObjectForIUnknown(data);
            try
            {
                var format = new FORMATETC
                {
                    cfFormat = 15,
                    dwAspect = DVASPECT.DVASPECT_CONTENT,
                    lindex = -1,
                    tymed = TYMED.TYMED_HGLOBAL
                };
                hasSelection = ((IDataObject)wrapper).QueryGetData(ref format) == 0;
            }
            finally
            {
                if (Marshal.IsComObject(wrapper))
                    Marshal.ReleaseComObject(wrapper);
            }
            return hasSelection ? 0 : unchecked((int)0x80040064);
        }

        public int QueryContextMenu(IntPtr menu, uint index, uint first, uint last, uint flags)
        {
            if (menu == IntPtr.Zero)
                return unchecked((int)0x80070057);
            if (!hasSelection || first >= last)
                return 0;
            return InsertMenuW(menu, index, 0x400, new UIntPtr(first), "归因测试一(&J)") &&
                InsertMenuW(menu, index + 1, 0x400, new UIntPtr(first + 1), "归因测试二(&K)") ? 2 : -1;
        }

        public int InvokeCommand(IntPtr arguments)
        {
            return unchecked((int)0x80004001);
        }

        public int GetCommandString(UIntPtr offset, uint flags, IntPtr reserved, IntPtr text, uint capacity)
        {
            return unchecked((int)0x80004001);
        }
    }
}
