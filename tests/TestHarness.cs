using System;
using System.IO;
using System.Text;

namespace RightLoom.Tests
{
    internal static class TestHarness
    {
        internal static string Sandbox;
        internal static string Token;
        internal static string Shipped;
        private static int passed;

        internal static void Require(bool condition, string description)
        {
            if (!condition)
                throw new InvalidOperationException(description);
            Log("PASS  " + description);
            ++passed;
        }

        private static void Log(string text)
        {
            File.AppendAllText(Path.Combine(Sandbox, "checks.log"), text + Environment.NewLine, new UTF8Encoding(false));
        }

        [STAThread]
        internal static int Main(string[] args)
        {
            if (args.Length < 2)
                return 2;
            Sandbox = Path.GetFullPath(args[0]);
            Token = Guid.ParseExact(Environment.GetEnvironmentVariable("RIGHTLOOM_TEST_ID"), "N").ToString("N");
            Shipped = Environment.GetEnvironmentVariable("RIGHTLOOM_TEST_EXE");
            try
            {
                if (AppPaths.Data != Path.Combine(Sandbox, "Data") ||
                    AppPaths.LocalData != Path.Combine(Sandbox, "Local") || !File.Exists(Shipped))
                    throw new InvalidOperationException("Missing test environment.");
                if (args[1] == "transactions")
                {
                    using (PrivateRegistry registry = new PrivateRegistry(Sandbox))
                        TransactionChecks.Run();
                }
                else if (args[1] == "headless")
                    HeadlessRunnerChecks.Run();
                else if (args[1] == "guard-profile")
                    GuardAndProfileChecks.Run();
                else if (args[1] == "visual")
                    VisualChecks.Run(args[2]);
                else if (args[1] == "probes")
                    ProbeChecks.Run();
                else if (args[1] == "attribute-fixture")
                    return ProbeChecks.AttributeFixture(args[2]);
                else if (args[1] == "live-engine")
                {
                    string directory = Directory.CreateDirectory(Path.Combine(Sandbox, "live-engine")).FullName;
                    using (var hive = new PrivateRegistry(directory))
                    {
                        var fixture = new MenuFixture(directory);
                        LiveMenuChecks.Run(fixture);
                        SafeJunkChecks.Run(fixture);
                    }
                }
                else if (args[1] == "sleep")
                    System.Threading.Thread.Sleep(20000);
                else if (args[1] == "menus")
                {
                    using (PrivateRegistry registry = new PrivateRegistry(Sandbox))
                    {
                        MenuFixture fixture = new MenuFixture();
                        ScannerChecks.Run(fixture);
                        new OverrideChecks(fixture).Run();
                        HotkeyChecks.Run(fixture);
                        ActionsChecks.Run(fixture);
                        WorkbenchChecks.Run(fixture);
                    }
                }
                else if (args[1] == "sender")
                {
                    HeadlessRunnerChecks.Sender(args[2], args[3]);
                    return 0;
                }
                else if (args[1] == "capture")
                {
                    File.WriteAllLines(Path.Combine(Sandbox, "capture.tmp"), new ArraySegment<string>(args, 2, args.Length - 2));
                    File.Move(Path.Combine(Sandbox, "capture.tmp"), Path.Combine(Sandbox, "captured"));
                    return 0;
                }
                else if (args[1] == "runner")
                {
                    RunnerChecks.Run();
                    WorkbenchChecks.CheckKeyboardFocus();
                }
                else
                    return 2;
                Log(passed + " checks passed (" + args[1] + ").");
                return 0;
            }
            catch (Exception error)
            {
                Log("FAIL  " + error);
                return 1;
            }
        }
    }
}
