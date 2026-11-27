using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace RightLoom
{
    // Predefined-key overrides are process-local. A shell probe must establish
    // its own mappings before activating COM or asking the shell for a menu.
    internal sealed class PrivateUserHive : IDisposable
    {
        private static readonly IntPtr CurrentUser = new IntPtr(unchecked((int)0x80000001));
        private static readonly IntPtr ClassesRoot = new IntPtr(unchecked((int)0x80000000));
        private readonly SafeRegistryHandle hive;
        private readonly string file;
        private RegistryKey classKey;
        private bool classes;

        [DllImport("advapi32", CharSet = CharSet.Unicode)]
        private static extern int RegLoadAppKey(string file, out SafeRegistryHandle result, int access, int options, int reserved);
        [DllImport("advapi32")]
        private static extern int RegOverridePredefKey(IntPtr predefined, IntPtr replacement);

        internal static PrivateUserHive ForTestSession()
        {
            string token = Environment.GetEnvironmentVariable("RIGHTLOOM_TEST_ID");
            if (token == null)
                return null;
            Guid.ParseExact(token, "N");
            string file = Path.Combine(Path.GetTempPath(), "probe-" + Guid.NewGuid().ToString("N") + ".hiv");
            string seed = Path.Combine(Path.GetTempPath(), "classes-" + token + ".hiv");
            if (File.Exists(seed))
                File.Copy(seed, file);
            return new PrivateUserHive(file, token);
        }

        private PrivateUserHive(string file, string token)
        {
            this.file = file;
            int code = RegLoadAppKey(file, out hive, 0xf003f, 1, 0);
            if (code != 0)
            {
                if (hive != null)
                    hive.Dispose();
                throw new Win32Exception(code);
            }
            try
            {
                Check(RegOverridePredefKey(CurrentUser, hive.DangerousGetHandle()));
                using (RegistryKey user = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64))
                    classKey = user.CreateSubKey(@"Software\RightLoom.Test." + token + @"\User\Classes");
                Check(RegOverridePredefKey(ClassesRoot, classKey.Handle.DangerousGetHandle()));
                classes = true;
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private static void Check(int code)
        {
            if (code != 0)
                throw new Win32Exception(code);
        }

        public void Dispose()
        {
            try
            {
                if (classes)
                    Check(RegOverridePredefKey(ClassesRoot, IntPtr.Zero));
                Check(RegOverridePredefKey(CurrentUser, IntPtr.Zero));
            }
            finally
            {
                if (classKey != null)
                    classKey.Dispose();
                hive.Dispose();
                // Shell extensions may retain handles until the process exits.
                try
                {
                    File.Delete(file);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
