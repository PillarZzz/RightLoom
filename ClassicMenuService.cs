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
            return ExplorerRestart.Run(new WindowsExplorerShellControl());
        }
    }

    internal enum ExplorerRestartResult { Restarted, Cancelled }

    internal interface IExplorerShellControl
    {
        void StopSessionExplorers();
        bool ShellReady();
        void StartShell();
        void Delay(int milliseconds);
    }

    internal static class ExplorerRestart
    {
        internal const string RecoveryMessage = "桌面或任务栏尚未恢复。请按 Ctrl+Shift+Esc 打开任务管理器，选择“运行新任务”，输入 explorer.exe 并按回车。";

        internal static ExplorerRestartResult Run(IExplorerShellControl control)
        {
            try
            {
                control.StopSessionExplorers();
            }
            finally
            {
                // Winlogon may already be starting a replacement even if shutdown reported an error.
                if (!WaitForShell(control, 2500))
                {
                    control.Delay(400);
                    if (!control.ShellReady())
                    {
                        try
                        {
                            control.StartShell();
                        }
                        catch (Exception error)
                        {
                            throw new InvalidOperationException(RecoveryMessage, error);
                        }
                        if (!WaitForShell(control, 5000))
                            throw new InvalidOperationException(RecoveryMessage);
                    }
                }
            }
            return ExplorerRestartResult.Restarted;
        }

        private static bool WaitForShell(IExplorerShellControl control, int timeout)
        {
            for (int elapsed = 0; elapsed < timeout; elapsed += 100)
            {
                if (control.ShellReady())
                    return true;
                control.Delay(100);
            }
            return control.ShellReady();
        }
    }

    internal sealed class WindowsExplorerShellControl : IExplorerShellControl
    {
        [DllImport("user32.dll")]
        private static extern IntPtr GetShellWindow();

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string className, string windowName);

        public bool ShellReady()
        {
            return GetShellWindow() != IntPtr.Zero && FindWindow("Shell_TrayWnd", null) != IntPtr.Zero;
        }

        public void StopSessionExplorers()
        {
            int session;
            using (Process current = Process.GetCurrentProcess())
                session = current.SessionId;

            // Take one snapshot so a replacement started by Winlogon is never targeted.
            Process[] candidates = Process.GetProcessesByName("explorer");
            try
            {
                foreach (Process process in candidates)
                {
                    if (process.SessionId != session)
                        continue;
                    try
                    {
                        if (process.HasExited)
                            continue;
                        process.Kill();
                        if (!process.WaitForExit(3000))
                            throw new TimeoutException("资源管理器未能在 3 秒内退出，请稍后再试。");
                    }
                    catch (InvalidOperationException)
                    {
                        if (!process.HasExited)
                            throw;
                    }
                    catch (Win32Exception)
                    {
                        if (!process.HasExited)
                            throw;
                    }
                }
            }
            finally
            {
                foreach (Process process in candidates)
                    process.Dispose();
            }
        }

        internal static ProcessStartInfo ShellStartInfo()
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            return new ProcessStartInfo(path)
            {
                UseShellExecute = false,
                WorkingDirectory = Environment.SystemDirectory
            };
        }

        public void StartShell()
        {
            using (Process.Start(ShellStartInfo())) { }
        }

        public void Delay(int milliseconds)
        {
            Thread.Sleep(milliseconds);
        }
    }
}
