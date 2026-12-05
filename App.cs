using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using System.Threading;
using System.Windows;

[assembly: AssemblyTitle(RightLoom.App.FullTitle)]
[assembly: AssemblyProduct(RightLoom.App.EnglishName)]
[assembly: AssemblyVersion("2.0.2.0")]
[assembly: AssemblyFileVersion("2.0.2.0")]
[assembly: TargetFramework(".NETFramework,Version=v4.8")]
[assembly: InternalsVisibleTo("RightLoomChecks")]

namespace RightLoom
{
    internal static class App
    {
        internal const string DisplayName = "右枢";
        internal const string EnglishName = "RightLoom";
        internal const string FullTitle = "右枢 · RightLoom";

        [STAThread]
        internal static int Main(string[] args)
        {
            AppContext.SetSwitch("Switch.System.IO.UseLegacyPathHandling", false);
            AppContext.SetSwitch("Switch.System.IO.BlockLongPaths", false);
            try
            {
                if (args.Length == 0)
                {
                    using (PrivateUserHive isolation = PrivateUserHive.ForTestSession())
                        return Desktop();
                }
                switch (args[0])
                {
                    case "--run":
                        return ActionRunner.Run(args);
                    case "--probe":
                        return MenuProbe.Run(args);
                    case "--probe-worker":
                        return MenuProbe.Worker();
                    case "--probe-handler":
                        try
                        {
                            return HandlerAttribution.Worker(args);
                        }
                        catch (Exception)
                        {
                            // The coordinator simply omits this handler.
                            return 1;
                        }
                    case "--preview":
                        if (args.Length != 2 || String.IsNullOrWhiteSpace(args[1]))
                            return 2;
                        PreviewRenderer.Run(args[1]);
                        return 0;
                    default:
                        return 2;
                }
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error.Message);
                return 1;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int Desktop()
        {
            string instance = @"Local\RightLoom.UI." + AppPaths.Sid;
            string test = Environment.GetEnvironmentVariable("RIGHTLOOM_TEST_ID");
            if (test != null)
                instance += "." + Guid.ParseExact(test, "N").ToString("N");
            bool first;
            using (EventWaitHandle wake = new EventWaitHandle(false, EventResetMode.AutoReset, instance + ".Wake"))
            using (Mutex ownership = new Mutex(true, instance, out first))
            {
                if (!first)
                {
                    NativeMethods.PermitActivation();
                    wake.Set();
                    return 0;
                }
                try
                {
                    Application app = new Application();
                    Settings settings = Settings.Load();
                    using (Look look = new Look(app, settings.Theme))
                    {
                        MainWindow window = new MainWindow(look, settings);
                        RegisteredWaitHandle listener = ThreadPool.RegisterWaitForSingleObject(wake, delegate
                        {
                            if (!app.Dispatcher.HasShutdownStarted)
                                app.Dispatcher.BeginInvoke(new Action(window.Wake));
                        }, null, Timeout.Infinite, false);
                        try
                        {
                            return app.Run(window);
                        }
                        finally
                        {
                            listener.Unregister(null);
                        }
                    }
                }
                finally
                {
                    ownership.ReleaseMutex();
                }
            }
        }
    }
}
