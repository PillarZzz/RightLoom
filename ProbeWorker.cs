using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Microsoft.Win32.SafeHandles;

namespace RightLoom
{
    internal sealed class ProbeRequest
    {
        public int Id { get; set; }
        public string Scene { get; set; }
        public string Path { get; set; }
        public bool Attribute { get; set; }
        public bool Preset { get; set; }
    }

    internal sealed class ProbeReply
    {
        public int Id { get; set; }
        public ProbeResult Result { get; set; }
    }

    internal sealed class ProbeWorker : IDisposable
    {
        private readonly Process child;
        private readonly SafeFileHandle job;
        private readonly JavaScriptSerializer json = new JavaScriptSerializer();
        private readonly string directory = Path.Combine(Path.GetTempPath(), "RightLoom-" + Guid.NewGuid().ToString("N"));
        private readonly HashSet<string> samples = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private int sequence;
        internal bool Exited { get { return child.HasExited; } }
        internal int Id { get { return child.Id; } }

        internal ProbeWorker(string executable)
        {
            child = Process.Start(new ProcessStartInfo(executable, "--probe-worker")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
                RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8
            });
            try { job = ProbeJob.Attach(child); }
            catch
            {
                try
                {
                    if (!child.HasExited)
                        child.Kill();
                    child.WaitForExit();
                }
                finally { ClosePipes(); }
                throw;
            }
        }

        private string Sample(ProbeTarget target)
        {
            if (target.CustomPath != null)
                return target.CustomPath;
            string path = Path.Combine(directory, "sample" + target.Extension);
            if (samples.Add(path))
            {
                Directory.CreateDirectory(directory);
                target.CreateSample(path);
            }
            return path;
        }

        internal async Task<ProbeResult> Exchange(ProbeTarget target, bool attribute)
        {
            var request = new ProbeRequest { Id = ++sequence, Scene = target.Scene.ToString(), Path = Sample(target),
                Attribute = attribute, Preset = target.CustomPath == null };
            byte[] bytes = Encoding.UTF8.GetBytes(json.Serialize(request) + "\n");
            var input = child.StandardInput.BaseStream;
            await input.WriteAsync(bytes, 0, bytes.Length).ConfigureAwait(false);
            await input.FlushAsync().ConfigureAwait(false);
            var reply = json.Deserialize<ProbeReply>(await ReadLine().ConfigureAwait(false));
            if (reply == null || reply.Id != request.Id || reply.Result == null)
                throw new InvalidDataException("探针响应与请求不符");
            return reply.Result;
        }

        private async Task<string> ReadLine()
        {
            // One outstanding request means the worker cannot send another
            // reply until after this newline. Bound memory even for bad stdout.
            var line = new StringBuilder();
            var buffer = new char[4096];
            while (line.Length < json.MaxJsonLength)
            {
                int count = await child.StandardOutput.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false);
                if (count == 0)
                    throw new EndOfStreamException("探针已退出");
                int end = Array.IndexOf(buffer, '\n', 0, count);
                line.Append(buffer, 0, end < 0 ? count : end);
                if (end >= 0)
                    return line.ToString();
            }
            throw new InvalidDataException("探针响应过长");
        }

        internal void Stop(bool graceful)
        {
            if (graceful && !child.HasExited)
            {
                try { child.StandardInput.Close(); }
                catch (IOException) { }
                child.WaitForExit(250);
            }
            job.Dispose();
            child.WaitForExit();
        }

        public void Dispose()
        {
            try { Stop(false); }
            finally
            {
                ClosePipes();
                CleanSamples();
            }
        }

        private void CleanSamples()
        {
            for (int attempt = 0; attempt < 3 && Directory.Exists(directory); attempt++)
            {
                try
                {
                    foreach (string path in samples)
                    {
                        if (Directory.Exists(path))
                            Directory.Delete(path);
                        else
                            File.Delete(path);
                    }
                    Directory.Delete(directory);
                    return;
                }
                catch (IOException) { Thread.Sleep(20); }
                catch (UnauthorizedAccessException) { return; }
            }
        }

        private void ClosePipes()
        {
            try { child.StandardInput.Dispose(); }
            finally
            {
                child.StandardOutput.Dispose();
                child.Dispose();
            }
        }
    }
}
