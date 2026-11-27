using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;

namespace RightLoom.Tests
{
    internal static class HeadlessRunnerChecks
    {
        private static string Gate
        {
            get
            {
                return @"Local\RightLoom.Checks." + TestHarness.Token;
            }
        }

        private static Process Start(string exe, params string[] args)
        {
            return Process.Start(new ProcessStartInfo(exe, String.Join(" ", args.Select(ActionRunner.Quote)))
            {
                WorkingDirectory = TestHarness.Sandbox,
                UseShellExecute = false,
                CreateNoWindow = true
            });
        }

        internal static void Sender(string index, string path)
        {
            using (EventWaitHandle gate = EventWaitHandle.OpenExisting(Gate))
            {
                File.WriteAllText(Path.Combine(TestHarness.Sandbox, index + ".ready"), "");
                if (!gate.WaitOne(8000))
                    throw new TimeoutException();
                RunnerBatch.Collect("copy-path-no-quotes", TestHarness.Token, path, 50, delegate (IEnumerable<string> paths)
                {
                    // Each output file represents one actual invocation of consume.
                    File.WriteAllText(Path.Combine(TestHarness.Sandbox, index + ".batch"), String.Join("\r\n", paths));
                });
            }
        }

        private static void Pipe()
        {
            string sandbox = TestHarness.Sandbox;
            string harness = Assembly.GetExecutingAssembly().Location;
            List<Process> children = new List<Process>();
            using (EventWaitHandle gate = new EventWaitHandle(false, EventResetMode.ManualReset, Gate))
            {
                try
                {
                    string[] paths = { @"C:\c", @"C:\A", @"C:\b", @"C:\A", @"C:\C" };
                    for (int i = 0; i < paths.Length; ++i)
                        children.Add(Start(harness, sandbox, "sender", i.ToString(), paths[i]));
                    Stopwatch clock = Stopwatch.StartNew();
                    while (Directory.GetFiles(sandbox, "*.ready").Length != paths.Length && clock.ElapsedMilliseconds < 7000)
                        Thread.Sleep(5);
                    gate.Set();
                    foreach (Process child in children)
                        if (!child.WaitForExit(10000) || child.ExitCode != 0)
                            throw new InvalidOperationException("Pipe sender failed.");
                    string[] outputs = Directory.GetFiles(sandbox, "*.batch");
                    TestHarness.Require(outputs.Length == 1 && File.ReadAllText(outputs[0]) == "C:\\A\r\nC:\\b\r\nC:\\C",
                        "five processes elect one writer in the 50 ms pipe group with stable case-insensitive deduplication");
                }
                finally
                {
                    foreach (Process child in children)
                    {
                        if (!child.HasExited)
                        {
                            child.Kill();
                            child.WaitForExit();
                        }
                        child.Dispose();
                    }
                }
            }
        }

        internal static void Run()
        {
            string directory = TestHarness.Sandbox;
            string file = Path.Combine(directory, "空 格 & {ext}.dat");
            File.WriteAllBytes(file, new byte[] { 97, 98, 99 });
            TestHarness.Require(ActionRunner.ConvertPath("copy-path-no-quotes", file) == file &&
                ActionRunner.ConvertPath("copy-path-slash", file) == file.Replace('\\', '/') &&
                ActionRunner.ConvertPath("copy-file-name", file) == Path.GetFileName(file) &&
                ActionRunner.ConvertPath("copy-file-stem", file) == Path.GetFileNameWithoutExtension(file),
                "all path conversions preserve literal argument text");
            TestHarness.Require(ActionRunner.ConvertPath("copy-sha256", file) ==
                "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", "streamed SHA256 matches known digest");
            ProcessStartInfo wt = ActionRunner.LaunchInfo("open-wt", null, file);
            TestHarness.Require(wt.FileName == "wt.exe" && wt.Arguments == "-d " + ActionRunner.Quote(directory) &&
                ActionRunner.LaunchInfo("open-wt", null, directory).WorkingDirectory == directory, "terminal starts in selected directory");
            string template = ActionRunner.Quote(Assembly.GetExecutingAssembly().Location) + " " +
                ActionRunner.Quote(directory) + " capture {path} {dir} {name} {ext}";
            using (Process child = Start(TestHarness.Shipped, "--run", "custom-cmd", "--template", template, file))
                TestHarness.Require(child.WaitForExit(5000) && child.ExitCode == 0, "shipping custom command starts successfully");
            string receipt = Path.Combine(directory, "captured");
            Stopwatch clock = Stopwatch.StartNew();
            while (!File.Exists(receipt) && clock.ElapsedMilliseconds < 5000)
                Thread.Sleep(10);
            TestHarness.Require(File.ReadAllLines(receipt).SequenceEqual(new[] { file, directory, Path.GetFileName(file), ".dat" }),
                "custom command passes four exact arguments including shell punctuation and literal placeholder text");
            TestHarness.Require(App.Main(new[] { "--run", "unknown", file }) == 2 &&
                App.Main(new[] { "--run", "copy-file-name", "--batch-ms", "-1", file }) == 2, "invalid runner arguments return usage status");
            Pipe();
            TestHarness.Require(!AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "PresentationFramework"),
                "headless action dispatch does not load WPF");
        }
    }
}
