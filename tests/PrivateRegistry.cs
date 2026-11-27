using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace RightLoom.Tests
{
    // Override HKCU only inside the test harness. All Win32 key/value operations
    // still go through the shipping gateway and the 64-bit Windows registry API.
    internal sealed class PrivateRegistry : IDisposable
    {
        private static readonly IntPtr CurrentUser = new IntPtr(unchecked((int)0x80000001));
        private readonly SafeRegistryHandle hive;

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        private static extern int RegLoadAppKey(string file, out SafeRegistryHandle result,
            int access, int options, int reserved);

        [DllImport("advapi32.dll")]
        private static extern int RegOverridePredefKey(IntPtr predefined, IntPtr replacement);

        internal PrivateRegistry(string directory)
        {
            int result = RegLoadAppKey(Path.Combine(directory, "registry.hiv"), out hive, 0xF003F, 1, 0);
            if (result != 0)
            {
                if (hive != null)
                    hive.Dispose();
                throw new Win32Exception(result, "Could not create the private registry hive.");
            }
            result = RegOverridePredefKey(CurrentUser, hive.DangerousGetHandle());
            if (result != 0)
            {
                hive.Dispose();
                throw new Win32Exception(result);
            }
        }

        public void Dispose()
        {
            try
            {
                int result = RegOverridePredefKey(CurrentUser, IntPtr.Zero);
                if (result != 0)
                    throw new Win32Exception(result);
            }
            finally
            {
                hive.Dispose();
            }
        }
    }
}
