using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace RightLoom
{
    internal static class TextClipboard
    {
        private const uint UnicodeText = 13;

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern Owner CreateWindowEx(int styleEx, string className, string title, int style,
            int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
        [DllImport("user32.dll")]
        private static extern bool DestroyWindow(IntPtr window);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool OpenClipboard(Owner window);
        [DllImport("user32.dll")]
        private static extern bool CloseClipboard();
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool EmptyClipboard();
        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetClipboardData(uint format, Memory data);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern Memory GlobalAlloc(uint flags, UIntPtr size);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GlobalLock(Memory data);
        [DllImport("kernel32.dll")]
        private static extern bool GlobalUnlock(Memory data);
        [DllImport("kernel32.dll")]
        private static extern IntPtr GlobalFree(IntPtr data);

        private sealed class Owner : SafeHandleZeroOrMinusOneIsInvalid
        {
            public Owner() : base(true)
            {
            }
            protected override bool ReleaseHandle()
            {
                return DestroyWindow(handle);
            }
        }

        private sealed class Memory : SafeHandleZeroOrMinusOneIsInvalid
        {
            public Memory() : base(true)
            {
            }
            protected override bool ReleaseHandle()
            {
                return GlobalFree(handle) == IntPtr.Zero;
            }
        }

        internal static void Write(string text)
        {
            byte[] bytes = Encoding.Unicode.GetBytes(text + "\0");
            // A message-only STATIC window supplies ownership without showing UI or
            // pumping a dispatcher. Windows takes over a movable block on success.
            using (Owner owner = CreateWindowEx(0, "STATIC", null, 0, 0, 0, 0, 0,
                new IntPtr(-3), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero))
            using (Memory memory = GlobalAlloc(2, new UIntPtr((uint)bytes.Length)))
            {
                if (owner.IsInvalid || memory.IsInvalid)
                    throw new Win32Exception();
                IntPtr pointer = GlobalLock(memory);
                if (pointer == IntPtr.Zero)
                    throw new Win32Exception();
                try
                {
                    Marshal.Copy(bytes, 0, pointer, bytes.Length);
                }
                finally
                {
                    GlobalUnlock(memory);
                }

                for (int retry = 0; !OpenClipboard(owner); ++retry)
                {
                    if (retry == 30)
                        throw new Win32Exception();
                    Thread.Sleep(10);
                }
                try
                {
                    if (!EmptyClipboard() || SetClipboardData(UnicodeText, memory) == IntPtr.Zero)
                        throw new Win32Exception();
                    memory.SetHandleAsInvalid();
                }
                finally
                {
                    CloseClipboard();
                }
            }
        }
    }
}
