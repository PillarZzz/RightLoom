using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace RightLoom.Tests
{
    internal static class ProbeChecks
    {
        internal static void Run()
        {
            string temp = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar);
            if (!String.Equals(temp, Path.Combine(TestHarness.Sandbox, "Temp"), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Probe cleanup requires the private temporary directory.");
            try
            {
                RunChildren();
            }
            finally
            {
                foreach (string file in Directory.GetFiles(temp, "probe-*.hiv"))
                    File.Delete(file);
            }
            TestHarness.Require(Directory.GetFiles(temp, "probe-*.hiv").Length == 0, "parent cleans private hives after probe processes exit");
        }

        private static void RunChildren()
        {
            string root = Path.Combine(TestHarness.Sandbox, "probe seed");
            Directory.CreateDirectory(root);
            using (PrivateRegistry hive = new PrivateRegistry(root))
            {
                var gateway = WindowsRegistryGateway.ForSession();
                var seed = new TransactionStore(gateway, root);
                seed.Apply("private shell class", new[]
                {
                    MenuFixture.Set(@"Classes\*\shell\LoomFixture", "MUIVerb", "Fixture action (&F)"),
                    MenuFixture.Set(@"Classes\*\shell\LoomFixture\command", "", "\"unused program.exe\" \"%1\"")
                });
            }
            string seedFile = Path.Combine(Path.GetTempPath(), "classes-" + TestHarness.Token + ".hiv");
            File.Copy(Path.Combine(root, "registry.hiv"), seedFile);
            var client = new ProbeClient(TestHarness.Shipped);
            foreach (var scene in new[] { MenuScene.AllFiles, MenuScene.Folders })
            {
                ProbeOutcome result = client.Read(scene);
                TestHarness.Require(result.Live && result.Result.Items.Count > 2, "shipping shell probe returns actual " + scene +
                    " menu: " + result.Message);
                TestHarness.Require(result.Result.Items.Any(i => i.Verb == "delete" && i.Mnemonic.Length == 1) &&
                    result.Result.Items.Select(i => i.Position).SequenceEqual(result.Result.Items.Select(i => i.Position).OrderBy(n => n)),
                    "shell command offsets yield system verbs and localized mnemonics in menu order");
                if (scene == MenuScene.AllFiles)
                {
                    AtomicJson.Save(Path.Combine(TestHarness.Sandbox, "real-menu.json"), result.Result);
                    TestHarness.Require(result.Result.Items.Any(i => i.Verb == "LoomFixture" && i.Mnemonic == "F"),
                        "shipping probe sees a verb registered only in the private classes hive");
                }
            }
            TestHarness.Require(!Directory.EnumerateDirectories(Path.GetTempPath(), "RightLoom-*").Any(),
                "probe samples and their directories are removed");
            foreach (MenuScene scene in new[] { MenuScene.DirectoryBackground, MenuScene.DesktopBackground, MenuScene.Drives })
            {
                ProbeResult result = Stdout(scene, root);
                TestHarness.Require(result.Items != null && (scene != MenuScene.Drives || result.Items.Count > 0),
                    scene + " returns structured JSON: " + (result.Error ?? result.Items.Count + " items"));
            }
            string output = Path.Combine(root, "invalid.json");
            var bad = new ProcessStartInfo(TestHarness.Shipped, "--probe file " +
                ActionRunner.Quote(Path.Combine(root, "absent")) + " --out " + ActionRunner.Quote(output));
            TestHarness.Require(!ProbeClient.Run(bad, output, 3000).Live && AtomicJson.Read<ProbeResult>(output).Items.Count == 0,
                "invalid target returns structured empty result and registry fallback");
            TestHarness.Require(Stdout(MenuScene.Folders, root).Items.Count > 2, "stdout is valid UTF-8 JSON");
            var slow = new ProcessStartInfo(typeof(TestHarness).Assembly.Location,
                ActionRunner.Quote(TestHarness.Sandbox) + " sleep");
            Stopwatch watch = Stopwatch.StartNew();
            TestHarness.Require(ProbeClient.Run(slow, output, 3000).Message.Contains("超时") &&
                watch.ElapsedMilliseconds >= 2900 && watch.ElapsedMilliseconds < 4300, "three-second kill deadline");
            File.Delete(output);
            var crash = new ProcessStartInfo(typeof(TestHarness).Assembly.Location, ActionRunner.Quote(TestHarness.Sandbox) + " failed-child");
            TestHarness.Require(!ProbeClient.Run(crash, output, 3000).Live, "child exit without output falls back");
        }

        private static ProbeResult Stdout(MenuScene scene, string target)
        {
            var stdout = new ProcessStartInfo(TestHarness.Shipped, "--probe " + scene + " " + ActionRunner.Quote(target))
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8
            };
            using (Process child = Process.Start(stdout))
            {
                var reading = child.StandardOutput.ReadToEndAsync();
                if (!child.WaitForExit(3000))
                {
                    child.Kill();
                    child.WaitForExit();
                    throw new TimeoutException("stdout probe exceeded deadline");
                }
                var json = new JavaScriptSerializer().Deserialize<ProbeResult>(reading.Result);
                if (json == null || child.ExitCode != (json.Error == null ? 0 : 1))
                    throw new InvalidDataException("Unstructured probe failure in " + scene);
                return json;
            }
        }
    }
}
