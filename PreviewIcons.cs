using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RightLoom
{
    // Small, self-contained illustrations for the synthetic preview menu.
    internal static class PreviewIcons
    {
        private static readonly Dictionary<string,string> images = new Dictionary<string,string>();

        internal static string Png(string name)
        {
            if (name == null)
                return null;
            lock (images)
            {
                string png;
                if (!images.TryGetValue(name, out png))
                {
                    var visual = new DrawingVisual();
                    using (DrawingContext dc = visual.RenderOpen())
                        Draw(dc, name);
                    var bitmap = new RenderTargetBitmap(16, 16, 96, 96, PixelFormats.Pbgra32);
                    bitmap.Render(visual);
                    images.Add(name, png = MenuIconExtractor.Encode(bitmap));
                }
                return png;
            }
        }

        private static Brush Ink(string hex)
        {
            return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        }

        private static void Shape(DrawingContext dc, Brush brush, string path)
        {
            dc.DrawGeometry(brush, null, Geometry.Parse(path));
        }

        private static void Tile(DrawingContext dc, string color)
        {
            dc.DrawRoundedRectangle(Ink(color), null, new Rect(0.5, 0.5, 15, 15), 3.5, 3.5);
        }

        private static void Draw(DrawingContext dc, string name)
        {
            switch (name)
            {
                case "Copilot":
                    Shape(dc, new LinearGradientBrush(Colors.DeepSkyBlue, Colors.MediumSeaGreen, 60),
                        "M0,9 L2,3 Q2.5,2 4,2 H8 L6,6 H4 L3,10 Q2,13 0,12 Z");
                    Shape(dc, new LinearGradientBrush(Colors.DodgerBlue, Colors.MediumPurple, 35),
                        "M2,11 Q3,13 4,9 L6,3 Q6.5,1 8,1 H12 L9,12 Q8.5,14 7,14 H3 Z");
                    Shape(dc, new LinearGradientBrush(Colors.Gold, Colors.HotPink, 70),
                        "M8,13 Q9,14 10,10 L12,4 H14 Q16,4 15,7 L13,13 Q12.5,15 11,15 H7 Z");
                    break;
                case "Foxit":
                    Tile(dc, "#F48724");
                    Shape(dc, Brushes.White, "M3,12 Q4,4 13,3 Q8,5 8,7 L12,7 L8,9 L6,9 L5,12 Z");
                    break;
                case "Bandizip":
                    Tile(dc, "#287CE6");
                    Shape(dc, Ink("#B2DBFF"), "M2,4 H14 V6 H2 Z M2,10 H14 V12 H2 Z");
                    Shape(dc, Brushes.White, "M7,2 H9 V4 H7 Z M9,4 H11 V6 H9 Z M7,6 H9 V8 H7 Z M7,9 H11 V13 H7 Z");
                    Shape(dc, Ink("#154C94"), "M8,10 H10 V12 H8 Z");
                    break;
                case "Baidu":
                    dc.DrawEllipse(null, new Pen(Ink("#247CFF"), 2.6), new Point(5.2,8.5), 3.5,3.3);
                    dc.DrawEllipse(null, new Pen(Ink("#247CFF"), 2.6), new Point(10.8,8.5), 3.5,3.3);
                    Shape(dc, Ink("#FF5366"), "M7,4 Q9,1 12,3 L10,6 Z");
                    break;
                case "ima":
                    Tile(dc, "#22272E");
                    Shape(dc, Ink("#BCF58A"), "M3,8 Q3,4 6,5 L8,7 L10,5 Q13,4 13,8 Q13,12 10,12 L8,10 L6,12 Q3,12 3,8 Z");
                    dc.DrawEllipse(Brushes.Black, null, new Point(5.6,8), 0.8,1.2);
                    dc.DrawEllipse(Brushes.Black, null, new Point(10.4,8), 0.8,1.2);
                    break;
                case "Photos":
                    Tile(dc, "#59B8EE");
                    dc.DrawEllipse(Ink("#FFF3C7"), null, new Point(11.5,4.5), 1.7,1.7);
                    Shape(dc, Ink("#1666CB"), "M1,12 L5,6 L9,11 L11,8 L15,12 Q15,15 12,15 H4 Q1,15 1,12 Z");
                    break;
                case "PixPin":
                    Tile(dc, "#8054D8");
                    Shape(dc, Brushes.White, "M4,3 H11 L13,5 V9 L10,12 H7 V14 H4 Z M7,6 V9 H9 L10,8 V6 Z");
                    break;
                default:
                    throw new ArgumentOutOfRangeException("name");
            }
        }
    }
}
