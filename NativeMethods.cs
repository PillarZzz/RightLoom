using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace RightLoom
{
    internal static class NativeMethods
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        internal static bool Frame(IntPtr window, bool dark)
        {
            int mode = dark ? 1 : 0;
            int round = 2;
            if (DwmSetWindowAttribute(window, 20, ref mode, 4) != 0)
                DwmSetWindowAttribute(window, 19, ref mode, 4);
            DwmSetWindowAttribute(window, 33, ref round, 4);
            // DWM consumes COLORREF (BGR), matching the Rail and Ink brushes.
            int caption = dark ? 0x001C1613 : 0x00F3EFEF;
            int text = dark ? 0x00F6F4F3 : 0x00271811;
            int captionResult = DwmSetWindowAttribute(window, 35, ref caption, 4);
            int textResult = DwmSetWindowAttribute(window, 36, ref text, 4);
            return captionResult == 0 && textResult == 0;
        }

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        private static extern int SHLoadIndirectString(string source, StringBuilder output, uint count, IntPtr reserved);

        internal static string ResolveTitle(string source)
        {
            if (String.IsNullOrEmpty(source) || source[0] != '@')
                return source;
            StringBuilder output = new StringBuilder(2048);
            return SHLoadIndirectString(source, output, (uint)output.Capacity, IntPtr.Zero) == 0 ? output.ToString() : source;
        }

        [DllImport("shell32.dll")]
        private static extern void SHChangeNotify(int change, uint flags, IntPtr first, IntPtr second);

        internal static void NotifyShell()
        {
            SHChangeNotify(0x08000000, 0x1000, IntPtr.Zero, IntPtr.Zero);
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string className, string title);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

        [DllImport("user32.dll")]
        private static extern bool AllowSetForegroundWindow(uint process);

        internal static void PermitActivation()
        {
            uint process;
            IntPtr window = FindWindow(null, App.FullTitle);
            if (window != IntPtr.Zero && GetWindowThreadProcessId(window, out process) != 0)
                AllowSetForegroundWindow(process);
        }

        internal static void CopyText(string text)
        {
            TextClipboard.Write(text);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CommandLineToArgvW(string command, out int count);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr memory);

        internal static string[] SplitCommand(string command)
        {
            int count;
            using (Argv args = new Argv(CommandLineToArgvW(command, out count)))
            {
                if (args.IsInvalid)
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                string[] result = new string[count];
                for (int i = 0; i < count; ++i)
                    result[i] = Marshal.PtrToStringUni(Marshal.ReadIntPtr(args.DangerousGetHandle(), i * IntPtr.Size));
                return result;
            }
        }

        private sealed class Argv : Microsoft.Win32.SafeHandles.SafeHandleZeroOrMinusOneIsInvalid
        {
            internal Argv(IntPtr pointer) : base(true)
            {
                SetHandle(pointer);
            }
            protected override bool ReleaseHandle()
            {
                return LocalFree(handle) == IntPtr.Zero;
            }
        }
    }
}
