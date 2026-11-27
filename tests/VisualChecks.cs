using System;
using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RightLoom.Tests
{
    internal static class VisualChecks
    {
        internal static void Run(string directory)
        {
            string[] names = { "01-cleaner-light", "02-cleaner-dark", "03-hotkeys-light", "04-hotkeys-dark",
                "05-actions-light", "06-guard-light", "07-history-light" };
            TestHarness.Require(Directory.GetFiles(directory, "*.png").Length == names.Length, "exactly seven shipping previews");
            byte[] signature = { 137, 80, 78, 71, 13, 10, 26, 10 };
            foreach (string name in names)
            {
                using (FileStream stream = File.OpenRead(Path.Combine(directory, name + ".png")))
                {
                    byte[] header = new byte[8];
                    TestHarness.Require(stream.Read(header, 0, 8) == 8 && header.SequenceEqual(signature), name + " PNG signature");
                    stream.Position = 0;
                    var decoder = new PngBitmapDecoder(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                    var pixels = new FormatConvertedBitmap(decoder.Frames.Single(), PixelFormats.Bgra32, null, 0);
                    TestHarness.Require(pixels.PixelWidth >= 1000 && pixels.PixelHeight >= 640, name + " dimensions");
                    int[] colors = new int[pixels.PixelWidth * pixels.PixelHeight];
                    pixels.CopyPixels(colors, pixels.PixelWidth * 4, 0);
                    TestHarness.Require(colors.Where(c => (uint)c >> 24 != 0).Distinct().Take(32).Count() == 32,
                        name + " contains visible nonuniform content");
                }
            }
        }
    }
}
