using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;

namespace RightLoom
{
    // GDI+ Image.Save also requires codec registration on some Windows versions.
    // Probe thumbnails need only the 8-bit RGBA, non-interlaced PNG layout.
    internal static class MenuIconPng
    {
        internal static string Encode(Bitmap icon)
        {
            int rowBytes = icon.Width * 4;
            byte[] rows = new byte[(rowBytes + 1) * icon.Height];
            var bounds = new Rectangle(0, 0, icon.Width, icon.Height);
            BitmapData data = icon.LockBits(bounds, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                for (int y = 0; y < icon.Height; ++y)
                {
                    int start = y * (rowBytes + 1) + 1; // Leave filter byte zero.
                    Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), rows, start, rowBytes);
                    for (int i = start; i < start + rowBytes; i += 4)
                    {
                        byte blue = rows[i];
                        rows[i] = rows[i + 2];
                        rows[i + 2] = blue;
                    }
                }
            }
            finally
            {
                icon.UnlockBits(data);
            }

            using (var png = new MemoryStream())
            using (var header = new MemoryStream())
            using (var compressed = new MemoryStream())
            {
                png.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, 0, 8);
                WriteUInt32(header, (uint)icon.Width);
                WriteUInt32(header, (uint)icon.Height);
                header.Write(new byte[] { 8, 6, 0, 0, 0 }, 0, 5);
                WriteChunk(png, "IHDR", header.ToArray());

                // .NET Framework emits raw DEFLATE. PNG requires a zlib wrapper.
                compressed.WriteByte(0x78);
                compressed.WriteByte(0x9c);
                using (var deflate = new DeflateStream(compressed, CompressionMode.Compress, true))
                    deflate.Write(rows, 0, rows.Length);
                uint a = 1, b = 0;
                foreach (byte value in rows)
                {
                    a = (a + value) % 65521;
                    b = (b + a) % 65521;
                }
                WriteUInt32(compressed, (b << 16) | a);
                WriteChunk(png, "IDAT", compressed.ToArray());
                WriteChunk(png, "IEND", new byte[0]);
                return Convert.ToBase64String(png.ToArray());
            }
        }

        private static void WriteChunk(Stream stream, string name, byte[] payload)
        {
            WriteUInt32(stream, (uint)payload.Length);
            uint crc = UInt32.MaxValue;
            foreach (byte[] part in new[] { Encoding.ASCII.GetBytes(name), payload })
            {
                stream.Write(part, 0, part.Length);
                foreach (byte value in part)
                {
                    crc ^= value;
                    for (int bit = 0; bit < 8; ++bit)
                        crc = (crc & 1) == 0 ? crc >> 1 : (crc >> 1) ^ 0xedb88320u;
                }
            }
            WriteUInt32(stream, ~crc);
        }

        private static void WriteUInt32(Stream stream, uint value)
        {
            stream.WriteByte((byte)(value >> 24));
            stream.WriteByte((byte)(value >> 16));
            stream.WriteByte((byte)(value >> 8));
            stream.WriteByte((byte)value);
        }
    }
}
