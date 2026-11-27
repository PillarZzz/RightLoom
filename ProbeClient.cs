using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace RightLoom
{
    internal sealed class ProbeOutcome
    {
        internal readonly ProbeResult Result;
        internal readonly string Message;
        internal bool Live { get { return Result != null; } }

        internal ProbeOutcome(ProbeResult result, string message)
        {
            Result = result;
            Message = message;
        }

        internal static ProbeOutcome Fallback(string reason)
        {
            return new ProbeOutcome(null, "仅注册表分析 · " + reason);
        }
    }

    internal sealed class ProbeClient
    {
        private readonly string executable;
        private readonly Dictionary<MenuScene, Task<ProbeOutcome>> pending = new Dictionary<MenuScene, Task<ProbeOutcome>>();

        internal ProbeClient(string executable)
        {
            this.executable = executable;
        }

        internal Task<ProbeOutcome> ReadAsync(MenuScene scene)
        {
            lock (pending)
            {
                Task<ProbeOutcome> task;
                if (!pending.TryGetValue(scene, out task) || task.IsCompleted)
                {
                    task = Task.Run(() => Read(scene));
                    pending[scene] = task;
                }
                return task;
            }
        }

        internal ProbeOutcome Read(MenuScene scene)
        {
            return Read(ProbeTarget.ForScene(scene));
        }

        internal Task<ProbeOutcome> ReadAsync(ProbeTarget target, bool attribute = true, int timeout = 6000)
        {
            return Task.Run(() => Read(target, attribute, timeout));
        }

        internal ProbeOutcome Read(ProbeTarget target, bool attribute = true, int timeout = 6000)
        {
            string temp = Path.Combine(Path.GetTempPath(), "RightLoom-" + Guid.NewGuid().ToString("N"));
            string sample = Path.Combine(temp, "sample" + target.Extension);
            string output = Path.Combine(temp, "menu.json");
            try
            {
                Directory.CreateDirectory(temp);
                if (target.CustomPath == null)
                    target.CreateSample(sample);
                string arguments = "--probe " + target.Scene + " " + ActionRunner.Quote(target.CustomPath ?? sample) +
                    " --out " + ActionRunner.Quote(output) + (attribute ? "" : " --no-attribute");
                return Run(new ProcessStartInfo(executable, arguments), output, timeout, true);
            }
            catch (Exception error)
            {
                return ProbeOutcome.Fallback(error.Message);
            }
            finally
            {
                Cleanup(temp, sample, output);
            }
        }

        private static void Cleanup(string temp, string target, string output)
        {
            for (int attempt = 0; attempt < 3 && Directory.Exists(temp); ++attempt)
            {
                try
                {
                    File.Delete(output);
                    // A killed writer can leave an atomic JSON staging file.
                    foreach (string pendingFile in Directory.GetFiles(temp, "menu.json.*.tmp"))
                        File.Delete(pendingFile);
                    if (Directory.Exists(target))
                        Directory.Delete(target);
                    else
                        File.Delete(target);
                    Directory.Delete(temp);
                    return;
                }
                catch (IOException)
                {
                    Thread.Sleep(20);
                }
                catch (UnauthorizedAccessException)
                {
                    return;
                }
            }
        }

        internal static ProbeOutcome Run(ProcessStartInfo start, string output, int timeout, bool privateCheckpoint = false)
        {
            start.UseShellExecute = false;
            start.CreateNoWindow = true;
            try
            {
                using (Process child = Process.Start(start))
                {
                    bool expired = !child.WaitForExit(timeout);
                    if (expired)
                    {
                        try
                        {
                            child.Kill();
                        }
                        catch (InvalidOperationException)
                        {
                            // The child exited between the deadline and Kill.
                        }
                        child.WaitForExit(300);
                        if (!privateCheckpoint || !File.Exists(output))
                            return ProbeOutcome.Fallback("探测超时");
                    }
                    if (!File.Exists(output) || new FileInfo(output).Length > 4 * 1024 * 1024)
                        return ProbeOutcome.Fallback("探针未返回菜单");
                    ProbeResult result = AtomicJson.Read<ProbeResult>(output);
                    if (result == null || (!expired && child.ExitCode != 0) || result.Error != null || result.Items == null ||
                        result.Items.Count == 0 || result.Items.Any(i => i == null || i.RawText == null))
                        return ProbeOutcome.Fallback(result == null || result.Error == null ? "此场景未返回菜单" : result.Error);
                    return new ProbeOutcome(result, "已融合真实菜单 · " + result.Items.Count + " 项" +
                        (expired ? " · 部分扩展归因超时" : ""));
                }
            }
            catch (Exception error)
            {
                return ProbeOutcome.Fallback(error.Message);
            }
        }
    }
}
