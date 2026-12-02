using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace RightLoom
{
    internal sealed class MenuIconExtractor
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct BitmapObject
        {
            internal int Type, Width, Height, Stride;
            internal ushort Planes, BitsPerPixel;
            internal IntPtr Bits;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DibHeader
        {
            internal uint Size;
            internal int Width, Height;
            internal ushort Planes, BitsPerPixel;
            internal uint Compression, ImageSize;
            internal int XPels, YPels;
            internal uint ColorsUsed, ImportantColors;
        }

        [DllImport("gdi32", ExactSpelling = true)]
        private static extern int GetObjectW(IntPtr bitmap, int size, out BitmapObject info);
        [DllImport("gdi32")]
        private static extern int GetDIBits(IntPtr dc, IntPtr bitmap, uint start, uint lines,
            [Out] byte[] pixels, ref DibHeader info, uint usage);
        [DllImport("user32")]
        private static extern IntPtr GetDC(IntPtr window);
        [DllImport("user32")]
        private static extern int ReleaseDC(IntPtr window, IntPtr dc);
        [DllImport("shell32", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern uint ExtractIconExW(string path, int index, IntPtr large, out IntPtr small, uint count);
        [DllImport("user32")]
        private static extern bool DestroyIcon(IntPtr icon);

        // HMENU and its extension own these bitmaps. Only the screen DC is ours.
        internal static string FromBitmap(IntPtr bitmap)
        {
            // A real GDI handle can have its high bit set and be sign-extended.
            // HBMMENU_CALLBACK is the specific -1 value, not every negative handle.
            long handle = bitmap.ToInt64();
            if (handle == -1 || handle == UInt32.MaxValue || unchecked((ulong)handle) <= 11)
                return null;
            BitmapObject info;
            if (GetObjectW(bitmap, Marshal.SizeOf(typeof(BitmapObject)), out info) == 0 ||
                info.Width <= 0 || info.Height <= 0 || info.Width > 1024 || info.Height > 1024)
                return null;
            var header = new DibHeader { Size = (uint)Marshal.SizeOf(typeof(DibHeader)), Width = info.Width,
                Height = -info.Height, Planes = 1, BitsPerPixel = 32 };
            byte[] pixels = new byte[info.Width * info.Height * 4];
            IntPtr dc = GetDC(IntPtr.Zero);
            if (dc == IntPtr.Zero)
                return null;
            try
            {
                if (GetDIBits(dc, bitmap, 0, (uint)info.Height, pixels, ref header, 0) != info.Height)
                    return null;
            }
            finally { ReleaseDC(IntPtr.Zero, dc); }
            bool hasAlpha = false;
            for (int i = 3; !hasAlpha && i < pixels.Length; i += 4)
                hasAlpha = pixels[i] != 0;
            if (!hasAlpha)
                for (int i = 3; i < pixels.Length; i += 4)
                    pixels[i] = 255;
            var format = hasAlpha ? PixelFormat.Format32bppPArgb : PixelFormat.Format32bppArgb;
            int longest = Math.Max(info.Width, info.Height);
            int side = longest <= 16 ? 16 : 32;
            double scale = (double)side / longest;
            int width = Math.Max(1, (int)Math.Round(info.Width * scale));
            int height = Math.Max(1, (int)Math.Round(info.Height * scale));
            var bounds = new Rectangle(0, 0, info.Width, info.Height);
            using (var source = new Bitmap(info.Width, info.Height, format))
            using (var target = new Bitmap(side, side, PixelFormat.Format32bppArgb))
            {
                BitmapData data = source.LockBits(bounds, ImageLockMode.WriteOnly, format);
                try
                {
                    int rowBytes = info.Width * 4;
                    for (int y = 0; y < info.Height; ++y)
                        Marshal.Copy(pixels, y * rowBytes, IntPtr.Add(data.Scan0, y * data.Stride), rowBytes);
                }
                finally
                {
                    source.UnlockBits(data);
                }
                using (var graphics = Graphics.FromImage(target))
                using (var attributes = new ImageAttributes())
                {
                    graphics.CompositingMode = CompositingMode.SourceCopy;
                    graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    graphics.PixelOffsetMode = PixelOffsetMode.Half;
                    attributes.SetWrapMode(WrapMode.TileFlipXY);
                    var destination = new Rectangle((side - width) / 2, (side - height) / 2, width, height);
                    graphics.DrawImage(source, destination, 0, 0, info.Width, info.Height, GraphicsUnit.Pixel, attributes);
                }
                return MenuIconPng.Encode(target);
            }
        }

        internal static string Encode(BitmapSource source)
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            using (var stream = new MemoryStream())
            {
                encoder.Save(stream);
                return Convert.ToBase64String(stream.ToArray());
            }
        }

        internal static BitmapSource Decode(string png)
        {
            if (String.IsNullOrEmpty(png))
                return null;
            using (var stream = new MemoryStream(Convert.FromBase64String(png), false))
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = stream;
                image.EndInit();
                image.Freeze();
                return image;
            }
        }

        private readonly Dictionary<string, BitmapSource> cache =
            new Dictionary<string, BitmapSource>(StringComparer.OrdinalIgnoreCase);

        internal BitmapSource FromRegistration(MenuEntry entry)
        {
            if (entry == null || entry.IsCom)
                return null;
            string location = Environment.ExpandEnvironmentVariables(entry.Icon ?? "").Trim().TrimStart('@');
            int comma = location.LastIndexOf(',');
            int index = 0;
            if (comma >= 0 && Int32.TryParse(location.Substring(comma + 1), out index))
                location = location.Substring(0, comma);
            var icon = FromFile(location.Trim().Trim('"'), index);
            return icon ?? FromFile(VendorIdentifier.BinaryPath(entry.Command), 0);
        }

        private BitmapSource FromFile(string path, int index)
        {
            // A stale or unreadable optional icon must not discard the menu.
            try
            {
                if (String.IsNullOrWhiteSpace(path))
                    return null;
                path = path.Replace('/', '\\');
                if (path == Path.GetFileName(path))
                    path = Path.Combine(Environment.SystemDirectory, path);
                if (path.Length < 3 || path[1] != ':' || path[2] != '\\' || !File.Exists(path))
                    return null;
                return CachedIcon(path, index);
            }
            catch (Exception error)
            {
                if (!(error is IOException || error is UnauthorizedAccessException || error is ArgumentException ||
                    error is NotSupportedException || error is COMException || error is System.Security.SecurityException))
                    throw;
                return null;
            }
        }

        private BitmapSource CachedIcon(string path, int index)
        {
            string key = path + "|" + index.ToString(CultureInfo.InvariantCulture) + "|" + File.GetLastWriteTimeUtc(path).Ticks;
            lock (cache)
            {
                BitmapSource result;
                if (cache.TryGetValue(key, out result))
                    return result;
                IntPtr icon = IntPtr.Zero;
                try
                {
                    uint count = ExtractIconExW(path, index, IntPtr.Zero, out icon, 1);
                    if (count == 1 && icon != IntPtr.Zero)
                    {
                        result = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                        result.Freeze();
                    }
                }
                finally
                {
                    if (icon != IntPtr.Zero)
                        DestroyIcon(icon);
                }
                if (cache.Count >= 128)
                    cache.Clear();
                cache.Add(key, result);
                return result;
            }
        }
    }
}
