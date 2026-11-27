using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace RightLoom.Tests
{
    // Explicit lpDesktop on every clipboard writer, including grandchildren.
    internal sealed class PrivateProcess : IDisposable
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct Startup
        {
            internal int Size;
            internal string Reserved, Desktop, Title;
            internal int X, Y, Width, Height, Columns, Rows, Fill, Flags;
            internal short Show, ReservedSize;
            internal IntPtr ReservedData, Input, Output, Error;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ProcessInfo
        {
            internal IntPtr Process, Thread;
            internal int Pid, Tid;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CreateProcess(string exe, StringBuilder command, IntPtr pa, IntPtr ta,
            bool inherit, uint flags, IntPtr environment, string cwd, ref Startup startup, out ProcessInfo info);

        [DllImport("kernel32.dll")]
        private static extern uint WaitForSingleObject(SafeWaitHandle process, uint timeout);
        [DllImport("kernel32.dll")]
        private static extern bool GetExitCodeProcess(SafeWaitHandle process, out uint code);
        [DllImport("kernel32.dll")]
        private static extern bool TerminateProcess(SafeWaitHandle process, uint code);
        [DllImport("user32.dll")]
        private static extern IntPtr GetProcessWindowStation();
        [DllImport("user32.dll")]
        private static extern IntPtr GetThreadDesktop(uint id);
        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool GetUserObjectInformation(IntPtr handle, int index, StringBuilder output, int bytes, out int needed);

        private readonly SafeWaitHandle process;
        private static string desktop;

        private static string ObjectName(IntPtr handle)
        {
            StringBuilder result = new StringBuilder(256);
            int needed;
            if (!GetUserObjectInformation(handle, 2, result, result.Capacity * 2, out needed))
                throw new Win32Exception();
            return result.ToString();
        }

        internal static void VerifyStation()
        {
            string actual = ObjectName(GetProcessWindowStation()) + "\\" + ObjectName(GetThreadDesktop(GetCurrentThreadId()));
            string expected = "RightLoomQA" + TestHarness.Token + @"\Checks" + TestHarness.Token;
            if (actual != expected || Environment.GetEnvironmentVariable("RIGHTLOOM_TEST_DESKTOP") != expected)
                throw new InvalidOperationException("Private station and desktop are required.");
            desktop = actual;
        }

        internal PrivateProcess(params string[] args)
        {
            if (desktop == null)
                throw new InvalidOperationException("Unverified desktop.");
            Startup startup = new Startup { Size = Marshal.SizeOf(typeof(Startup)), Desktop = desktop };
            StringBuilder command = new StringBuilder(ActionRunner.Quote(TestHarness.Shipped) + " " +
                String.Join(" ", args.Select(ActionRunner.Quote)));
            ProcessInfo info;
            if (!CreateProcess(TestHarness.Shipped, command, IntPtr.Zero, IntPtr.Zero, false, 0x08000000,
                IntPtr.Zero, TestHarness.Sandbox, ref startup, out info))
                throw new Win32Exception();
            using (SafeWaitHandle thread = new SafeWaitHandle(info.Thread, true))
                process = new SafeWaitHandle(info.Process, true);
        }

        internal void Finish()
        {
            uint code;
            if (WaitForSingleObject(process, 10000) != 0)
                throw new TimeoutException("Runner timed out.");
            if (!GetExitCodeProcess(process, out code) || code != 0)
                throw new IOException("Runner exit " + code);
        }

        public void Dispose()
        {
            if (WaitForSingleObject(process, 0) == 258)
            {
                TerminateProcess(process, 124);
                WaitForSingleObject(process, 5000);
            }
            process.Dispose();
        }
    }
}
