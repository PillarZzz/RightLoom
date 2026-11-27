using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace RightLoom.Tests
{
    internal static class RunnerChecks
    {
        [DllImport("user32.dll")]
        private static extern bool OpenClipboard(IntPtr owner);
        [DllImport("user32.dll")]
        private static extern bool CloseClipboard();

        internal static void Run()
        {
            PrivateProcess.VerifyStation();
            string file = Path.Combine(TestHarness.Sandbox, "路径 & (中).txt");
            File.WriteAllBytes(file, new byte[] { 97, 98, 99 });
            Single("copy-path-no-quotes", file, file);
            Single("copy-path-slash", file, file.Replace('\\', '/'));
            Single("copy-file-name", file, Path.GetFileName(file));
            Single("copy-file-stem", file, Path.GetFileNameWithoutExtension(file));
            Single("copy-sha256", file, "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad");
            Multi(file, 180);
            Multi(file, 50);
            ClipboardRetry(file);
            TestHarness.Require(!AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "PresentationFramework"),
                "runner entry point executes without loading WPF");
        }

        private static void Single(string action, string path, string expected)
        {
            Stopwatch elapsed = Stopwatch.StartNew();
            using (PrivateProcess runner = new PrivateProcess("--run", action, path))
                runner.Finish();
            TestHarness.Require(Clipboard.GetText() == expected, action + " via production EXE (" + elapsed.ElapsedMilliseconds + " ms)");
        }

        private static void Multi(string path, int batch)
        {
            string first = Path.Combine(TestHarness.Sandbox, "Alpha.txt");
            string middle = Path.Combine(TestHarness.Sandbox, "bravo.txt");
            string group = Guid.NewGuid().ToString("N");
            List<PrivateProcess> processes = new List<PrivateProcess>();
            try
            {
                foreach (string file in new[] { path, middle, first, path, first })
                    processes.Add(new PrivateProcess("--run", "copy-path-no-quotes", "--pipe", group,
                        "--batch-ms", batch.ToString(), file));
                foreach (PrivateProcess runner in processes)
                    runner.Finish();
            }
            finally
            {
                foreach (PrivateProcess runner in processes)
                    runner.Dispose();
            }
            TestHarness.Require(Clipboard.GetText() == String.Join("\r\n", new[] { first, middle, path }),
                "concurrent selection is deduplicated, ordered and CRLF-joined (" + batch + " ms)");
        }

        private static void ClipboardRetry(string path)
        {
            using (ManualResetEvent ready = new ManualResetEvent(false))
            {
                bool acquired = false;
                Thread locker = new Thread(new ThreadStart(delegate
                {
                    acquired = OpenClipboard(IntPtr.Zero);
                    try
                    {
                        ready.Set();
                        Thread.Sleep(75);
                    }
                    finally
                    {
                        if (acquired)
                            CloseClipboard();
                    }
                }));
                locker.Start();
                try
                {
                    ready.WaitOne();
                    int code = App.Main(new[] { "--run", "copy-file-name", "--batch-ms", "0", path });
                    TestHarness.Require(acquired && code == 0 && Clipboard.GetText() == Path.GetFileName(path),
                        "STA clipboard writer retries a transient clipboard lock");
                }
                finally
                {
                    locker.Join();
                }
            }
        }
    }
}
