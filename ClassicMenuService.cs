using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace RightLoom
{
    internal sealed class ClassicMenuService
    {
        private const string Registration = @"Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}";
        internal const string Key = Registration + @"\InprocServer32";
        private readonly IRegistryGateway registry;
        private readonly TransactionStore store;
        private readonly Action notify;

        internal ClassicMenuService(IRegistryGateway registry, TransactionStore store, Action notify)
        {
            this.registry = registry;
            this.store = store;
            this.notify = notify;
        }

        internal bool Enabled()
        {
            return RegistryData.Equal(registry.Read(false, Key, ""), RegistryData.From(RegistryValueKind.String, ""));
        }

        internal string SetEnabled(bool enabled)
        {
            if (Enabled() == enabled)
                return null;
            string id = store.SetOverride(enabled ? "启用经典菜单" : "恢复新版菜单", Key, "",
                enabled ? RegistryData.From(RegistryValueKind.String, "") : null, new[] { Key, Registration });
            if (id != null)
                notify();
            return id;
        }

        internal void RestartExplorer(Func<bool> confirm)
        {
            if (!confirm())
                return;
            ExplorerRestart.Run();
        }
    }

    internal static class ExplorerRestart
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct ApplicationId
        {
            internal uint ProcessId;
            internal System.Runtime.InteropServices.ComTypes.FILETIME Start;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
        private static extern int RmStartSession(out uint session, uint flags, StringBuilder key);
        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
        private static extern int RmRegisterResources(uint session, uint files, IntPtr paths,
            uint count, ApplicationId[] applications, uint services, IntPtr names);
        [DllImport("rstrtmgr.dll")]
        private static extern int RmShutdown(uint session, uint flags, IntPtr callback);
        [DllImport("rstrtmgr.dll")]
        private static extern int RmRestart(uint session, uint flags, IntPtr callback);
        [DllImport("rstrtmgr.dll")]
        private static extern int RmEndSession(uint session);

        private static void Check(int result)
        {
            if (result != 0)
                throw new Win32Exception(result);
        }

        internal static void Run()
        {
            uint pid;
            if (GetWindowThreadProcessId(GetShellWindow(), out pid) == 0)
                throw new InvalidOperationException("找不到当前桌面的资源管理器。");
            ApplicationId target = new ApplicationId { ProcessId = pid };
            using (Process shell = Process.GetProcessById((int)pid))
            {
                if (!String.Equals(shell.ProcessName, "explorer", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("当前桌面使用其他外壳。");
                long fileTime = shell.StartTime.ToFileTimeUtc();
                target.Start.dwLowDateTime = (int)fileTime;
                target.Start.dwHighDateTime = (int)(fileTime >> 32);
            }
            uint session;
            Check(RmStartSession(out session, 0, new StringBuilder(33)));
            try
            {
                Check(RmRegisterResources(session, 0, IntPtr.Zero, 1, new[] { target }, 0, IntPtr.Zero));
                // RmShutdownOnlyRegistered: proceed only if Windows can restart the shell.
                Check(RmShutdown(session, 0x10, IntPtr.Zero));
                Check(RmRestart(session, 0, IntPtr.Zero));
            }
            finally
            {
                RmEndSession(session);
            }
        }
    }
}
