using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal static class Branding
{
    static Color ColorOf(string hex)
    {
        Color color = (Color)ColorConverter.ConvertFromString(hex);
        return color;
    }

    static Brush Ink(string hex)
    {
        var brush = new SolidColorBrush(ColorOf(hex));
        return brush;
    }

    static void Stroke(DrawingContext dc, string path, string color, double width)
    {
        var pen = new Pen(Ink(color), width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        dc.DrawGeometry(null, pen, Geometry.Parse(path));
    }

    // White dragon drawn as a branching route with a two-way tail, on a red roundel.
    static void Emblem(DrawingContext dc, double x, double y, double size, bool connected)
    {
        dc.PushTransform(new TranslateTransform(x,y));
        dc.PushTransform(new ScaleTransform(size/100, size/100));
        dc.DrawEllipse(new LinearGradientBrush(ColorOf("#C62D38"), ColorOf("#78111B"), 65), null, new Point(50,50), 49,49);
        dc.DrawGeometry(Brushes.White, null, Geometry.Parse(
            "M 22 70 C 22 51 35 46 51 46 C 61 46 63 39 56 34 L 48 29 L 39 30 L 44 24 L 35 21 " +
            "L 48 19 L 42 11 L 60 17 L 67 23 L 80 27 L 76 34 L 66 33 " +
            "C 80 44 69 57 53 57 C 40 57 34 61 34 70 L 41 70 L 28 85 L 15 70 Z"));
        dc.DrawGeometry(Ink("#8D1724"), null, Geometry.Parse("M 58 22 L 65 26 L 60 27 Z"));
        dc.DrawGeometry(Ink("#FFC0A6"), null, Geometry.Parse(
            "M 22 43 C 26 29 42 30 48 36 L 53 41 L 39 42 C 32 41 28 44 24 48 Z " +
            "M 46 62 L 59 61 Q 64 67 72 67 L 72 60 L 86 72 L 72 84 L 72 77 Q 51 77 46 62 Z"));
        if (connected)
        {
            dc.DrawEllipse(Ink("#09844A"), new Pen(Brushes.White, 4), new Point(68,68), 30,30);
            Stroke(dc, "M 51 68 L 63 80 L 85 56", "#FFFFFF", 10);
        }
        dc.Pop(); dc.Pop();
    }

    static void Lines(DrawingContext dc, double x, double y)
    {
        dc.PushTransform(new TranslateTransform(x, y));
        for (int i = 0; i < 10; ++i)
        {
            dc.PushTransform(new TranslateTransform(0, i * 6));
            Stroke(dc, "M -3 0 C 93 0 59 -72 185 -72 M 45 -9 C 84 -5 102 53 185 53", "#D75358", 0.9);
            dc.Pop();
        }
        dc.Pop();
    }

    static BitmapSource Render(int width, int height, Action<DrawingContext> draw)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) draw(dc);
        var bmp = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        return bmp;
    }

    static void Encode(BitmapSource image, BitmapEncoder encoder, Stream stream)
    {
        encoder.Frames.Add(BitmapFrame.Create(image));
        encoder.Save(stream);
    }

    static void Icon(string file, bool connected)
    {
        int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };
        using (var output = new BinaryWriter(File.Create(@"build\" + file + ".ico")))
        using (var images = new MemoryStream())
        {
            output.Write((ushort)0); output.Write((ushort)1); output.Write((ushort)sizes.Length);
            foreach (int size in sizes)
            {
                var image = Render(size, size, dc => Emblem(dc, 0, 0, size, connected));
                int offset = (int)images.Position;
                if (size == 256) Encode(image, new PngBitmapEncoder(), images);
                else
                {
                    // Windows shell and System.Drawing expect a DIB plus AND mask for small icons.
                    var dib = new BinaryWriter(images);
                    int stride = size * 4;
                    var pixels = new byte[stride * size];
                    new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0).CopyPixels(pixels, stride, 0);
                    dib.Write(40); dib.Write(size); dib.Write(size * 2);
                    dib.Write((ushort)1); dib.Write((ushort)32);
                    dib.Write(0); dib.Write(pixels.Length); dib.Write(new byte[16]);
                    for (int y = size - 1; y >= 0; y--) dib.Write(pixels, y * stride, stride);
                    dib.Write(new byte[((size + 31) / 32) * 4 * size]);
                }
                output.Write((byte)size); output.Write((byte)size);
                output.Write((ushort)0); output.Write((ushort)1); output.Write((ushort)32);
                output.Write((int)images.Position - offset);
                output.Write(6 + sizes.Length * 16 + offset);
            }
            output.Write(images.ToArray());
        }
    }

    static void Background(string name, int height, Action<DrawingContext> draw)
    {
        var image = Render(493, height, draw);
        var rgb = new FormatConvertedBitmap(image, PixelFormats.Bgr24, null, 0);
        using (var file = File.Create(@"build\" + name + ".bmp")) Encode(rgb, new BmpBitmapEncoder(), file);
        using (var file = File.Create(@"build\" + name + ".png")) Encode(image, new PngBitmapEncoder(), file);
    }

    [STAThread]
    public static void Main()
    {
        Icon("WGSplit", false);
        Icon("Connected", true);
        using (var file = File.Create(@"build\Emblem.png"))
            Encode(Render(192,192,dc => Emblem(dc,0,0,192,false)), new PngBitmapEncoder(), file);
        Background("Welcome", 312, dc => {
            dc.DrawRectangle(Brushes.White,null,new Rect(0,0,493,312));
            dc.PushClip(new RectangleGeometry(new Rect(0,0,164,312)));
            dc.DrawRectangle(new LinearGradientBrush(ColorOf("#70101E"),ColorOf("#B4202F"),65),null,new Rect(0,0,164,312));
            Lines(dc, 0, 217);
            dc.DrawEllipse(Brushes.White, null, new Point(82,96), 49,49);
            Emblem(dc, 36, 50, 92, false);
            dc.Pop();
        });
        Background("Banner", 58, dc => {
            dc.DrawRectangle(Brushes.White,null,new Rect(0,0,493,58));
            dc.DrawRectangle(Ink("#971D29"),null,new Rect(0,0,5,58));
            Emblem(dc,434,6,46,false);
        });
    }
}
