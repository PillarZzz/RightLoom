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
            string[] names = { "01-workbench-light", "02-workbench-dark", "03-workbench-png-conflict", "04-actions-light",
                "05-junk-guard-light", "06-junk-guard-dark", "07-history-light" };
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
                    TestHarness.Require(pixels.PixelWidth == 1280 && pixels.PixelHeight == 800, name + " dimensions");
                    int[] colors = new int[pixels.PixelWidth * pixels.PixelHeight];
                    pixels.CopyPixels(colors, pixels.PixelWidth * 4, 0);
                    int rail = name.Contains("dark") ? 0x13161C : 0xEFEFF3;
                    int page = name.Contains("dark") ? 0x0F1115 : 0xF6F7F9;
                    TestHarness.Require((colors[760 * 1280 + 20] & 0xFFFFFF) == rail && colors.Count(c => (c & 0xFFFFFF) == page) > 10000,
                        name + " renders the exact Studio rail and canvas colors");
                    if (name.Contains("conflict"))
                        TestHarness.Require(colors.Count(c => (c & 0xFFFFFF) == 0xFEF2F2) > 1800,
                            "PNG conflict keyboard and inspector render coral conflict surfaces");
                    TestHarness.Require(colors.Where(c => (uint)c >> 24 != 0).Distinct().Take(32).Count() == 32,
                        name + " contains visible nonuniform content");
                }
            }
        }
    }
}
