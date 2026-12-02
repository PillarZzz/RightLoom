using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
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

    internal sealed class ProbeClient : IDisposable
    {
        private readonly string executable;
        private readonly object requests = new object();
        private readonly object lifetime = new object();
        private ProbeWorker worker;
        private string session;
        private bool busy;
        private bool disposed;

        internal int WorkerId { get { lock (lifetime) return worker == null ? 0 : worker.Id; } }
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
            lock (requests)
                return ReadOne(target, attribute, timeout);
        }

        private ProbeOutcome ReadOne(ProbeTarget target, bool attribute, int timeout)
        {
            try
            {
                lock (lifetime)
                {
                    if (disposed)
                        throw new ObjectDisposedException("ProbeClient");
                    string activeSession = Environment.GetEnvironmentVariable("RIGHTLOOM_TEST_ID") + "|" + Path.GetTempPath();
                    if (worker != null && (worker.Exited || session != activeSession))
                        Retire();
                    if (worker == null)
                    {
                        worker = new ProbeWorker(executable);
                        session = activeSession;
                    }
                    busy = true;
                }
                var response = worker.Exchange(target, attribute);
                if (!response.Wait(timeout))
                {
                    lock (lifetime) worker.Stop(false);
                    try { response.GetAwaiter().GetResult(); }
                    catch (Exception) { }
                    throw new TimeoutException("探测超时");
                }
                var result = response.GetAwaiter().GetResult();
                if (result.Error != null || result.Items == null || result.Items.Count == 0 ||
                    result.Items.Any(i => i == null || i.RawText == null))
                    throw new InvalidDataException(result.Error ?? "此场景未返回菜单");
                return new ProbeOutcome(result, "已融合真实菜单 · " + result.Items.Count + " 项");
            }
            catch (Exception error)
            {
                lock (lifetime) Retire();
                return ProbeOutcome.Fallback(error.GetBaseException().Message);
            }
            finally
            {
                lock (lifetime) busy = false;
            }
        }

        private void Retire()
        {
            var previous = worker;
            worker = null;
            if (previous != null)
                previous.Dispose();
        }

        public void Dispose()
        {
            lock (lifetime)
            {
                disposed = true;
                if (worker != null)
                    worker.Stop(!busy);
            }
            lock (requests)
            lock (lifetime)
                Retire();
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
