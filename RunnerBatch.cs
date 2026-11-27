using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;

namespace RightLoom
{
    internal static class RunnerBatch
    {
        private const int MaxBytes = 4 * 32768;
        private static readonly Encoding Wire = new UTF8Encoding(false, true);

        internal static void Collect(string action, string group, string path, int idleMs, Action<IEnumerable<string>> consume)
        {
            string sid = AppPaths.Sid;
            string name;
            using (SHA256 hash = SHA256.Create())
                name = "RightLoom.Run." + BitConverter.ToString(hash.ComputeHash(Wire.GetBytes(
                    sid + "/" + ProcessSession() + "/" + action + "/" + group))).Replace("-", "");
            using (Mutex election = new Mutex(false, @"Local\" + name))
            {
                Stopwatch elapsed = Stopwatch.StartNew();
                do
                {
                    bool leader;
                    try
                    {
                        leader = election.WaitOne(0);
                    }
                    catch (AbandonedMutexException)
                    {
                        leader = true;
                    }
                    if (leader)
                    {
                        try
                        {
                            Receive(name, sid, path, idleMs, consume);
                        }
                        finally
                        {
                            election.ReleaseMutex();
                        }
                        return;
                    }
                    if (Submit(name, path))
                        return;
                } while (elapsed.ElapsedMilliseconds < 10000);
                throw new TimeoutException("The selection could not be delivered.");
            }
        }

        private static int ProcessSession()
        {
            using (Process current = Process.GetCurrentProcess())
                return current.SessionId;
        }

        private static bool Submit(string name, string path)
        {
            using (NamedPipeClientStream pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut,
                PipeOptions.Asynchronous, TokenImpersonationLevel.Identification))
            {
                try
                {
                    pipe.Connect(30);
                    byte[] data = Wire.GetBytes(path);
                    if (data.Length > MaxBytes)
                        throw new ArgumentOutOfRangeException("path");
                    byte[] length = BitConverter.GetBytes(data.Length);
                    pipe.Write(length, 0, length.Length);
                    pipe.Write(data, 0, data.Length);
                    return Read(pipe, 1)[0] == 1;
                }
                catch (TimeoutException)
                {
                    return false;
                }
                catch (IOException)
                {
                    return false;
                }
            }
        }

        private static byte[] Read(PipeStream pipe, int length)
        {
            byte[] data = new byte[length];
            int offset = 0;
            Stopwatch elapsed = Stopwatch.StartNew();
            while (offset < length)
            {
                IAsyncResult read = pipe.BeginRead(data, offset, length - offset, null, null);
                using (WaitHandle ready = read.AsyncWaitHandle)
                {
                    if (!ready.WaitOne((int)Math.Max(0L, 1000L - elapsed.ElapsedMilliseconds)))
                        throw new TimeoutException("Incomplete pipe message.");
                    int count = pipe.EndRead(read);
                    if (count == 0)
                        throw new EndOfStreamException();
                    offset += count;
                }
            }
            return data;
        }

        private static void Receive(string name, string sid, string first, int idleMs, Action<IEnumerable<string>> consume)
        {
            List<string> paths = new List<string> { first };
            PipeSecurity acl = new PipeSecurity();
            acl.SetAccessRuleProtection(true, false);
            acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(sid), PipeAccessRights.FullControl, AccessControlType.Allow));
            using (NamedPipeServerStream pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 4096, 4096, acl))
            {
                while (true)
                {
                    IAsyncResult pending = pipe.BeginWaitForConnection(null, null);
                    using (WaitHandle ready = pending.AsyncWaitHandle)
                    {
                        if (!ready.WaitOne(idleMs))
                            break;
                        pipe.EndWaitForConnection(pending);
                    }
                    try
                    {
                        int length = BitConverter.ToInt32(Read(pipe, 4), 0);
                        if (length > 0 && length <= MaxBytes)
                        {
                            paths.Add(Wire.GetString(Read(pipe, length)));
                            pipe.WriteByte(1);
                        }
                    }
                    catch (IOException)
                    {
                        /* A caller can exit before sending its frame. */
                    }
                    catch (TimeoutException)
                    {
                    }
                    catch (DecoderFallbackException)
                    {
                    }
                    finally
                    {
                        pipe.Disconnect();
                    }
                }
            }
            consume(paths.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ThenBy(p => p, StringComparer.Ordinal)
                .Distinct(StringComparer.OrdinalIgnoreCase));
        }
    }
}
