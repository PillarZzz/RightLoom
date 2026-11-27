using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.IO;
using System.Threading;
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

        internal ExplorerRestartResult RestartExplorer(Func<bool> confirm)
        {
            if (!confirm())
                return ExplorerRestartResult.Cancelled;
            using (var control = new WindowsExplorerShellControl())
                return ExplorerRestart.Run(control);
        }
    }

    internal enum ExplorerRestartResult { Restarted, Busy, Cancelled }

    internal interface IExplorerShellControl
    {
        IntPtr ShellWindow();
        void RequestExit(IntPtr desktop);
        bool WaitForOriginalExit(int milliseconds);
        void StartShell();
        void Delay(int milliseconds);
    }

    internal static class ExplorerRestart
    {
        private const int PollMs = 100;
        private const int TimeoutMs = 4000;
        internal const string BusyMessage = "资源管理器当前正忙，未强行关闭；请稍后再试。";
        internal const string RecoveryMessage = "已尝试重新启动资源管理器；若桌面尚未出现，请按 Ctrl+Shift+Esc 打开任务管理器运行新任务 explorer.exe。";

        internal static ExplorerRestartResult Run(IExplorerShellControl control)
        {
            bool exited = false;
            bool recovered = false;
            try
            {
                IntPtr desktop = control.ShellWindow();
                if (desktop != IntPtr.Zero)
                {
                    control.RequestExit(desktop);
                    for (int elapsed = 0; elapsed < TimeoutMs && !exited; elapsed += PollMs)
                        exited = control.WaitForOriginalExit(PollMs);
                }
            }
            finally
            {
                if (control.ShellWindow() == IntPtr.Zero)
                {
                    try
                    {
                        control.StartShell();
                        for (int elapsed = 0; elapsed < TimeoutMs && control.ShellWindow() == IntPtr.Zero; elapsed += PollMs)
                            control.Delay(PollMs);
                        recovered = control.ShellWindow() != IntPtr.Zero;
                    }
                    catch (Exception error)
                    {
                        throw new InvalidOperationException(RecoveryMessage, error);
                    }
                    if (!recovered)
                        throw new InvalidOperationException(RecoveryMessage);
                }
            }
            return exited || recovered ? ExplorerRestartResult.Restarted : ExplorerRestartResult.Busy;
        }
    }

    internal sealed class WindowsExplorerShellControl : IExplorerShellControl, IDisposable
    {
        private Process original;

        [DllImport("user32.dll")]
        private static extern IntPtr GetShellWindow();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string className, string windowName);
        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

        public IntPtr ShellWindow()
        {
            return GetShellWindow();
        }

        public void RequestExit(IntPtr desktop)
        {
            IntPtr tray = FindWindow("Shell_TrayWnd", null);
            uint desktopPid, trayPid;
            if (tray == IntPtr.Zero || GetWindowThreadProcessId(desktop, out desktopPid) == 0 ||
                GetWindowThreadProcessId(tray, out trayPid) == 0 || trayPid != desktopPid)
                throw new InvalidOperationException("无法确认桌面和任务栏属于同一资源管理器，请稍后再试。");

            original = Process.GetProcessById((int)desktopPid);
            // Keep the original process handle open throughout polling, even if Windows starts a replacement.
            if (original.Handle == IntPtr.Zero || !String.Equals(original.ProcessName, "explorer", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("当前桌面使用其他外壳。");
            if (!PostMessage(tray, 0x05B4, IntPtr.Zero, IntPtr.Zero))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        public bool WaitForOriginalExit(int milliseconds)
        {
            return original.WaitForExit(milliseconds);
        }

        public void StartShell()
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            using (Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })) { }
        }

        public void Delay(int milliseconds)
        {
            Thread.Sleep(milliseconds);
        }

        public void Dispose()
        {
            if (original != null)
                original.Dispose();
        }
    }
}
