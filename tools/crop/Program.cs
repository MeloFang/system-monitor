using System;
using System.Drawing;
using System.Drawing.Imaging;

namespace Crop;

// crop <src> <dst> <x> <y> <w> <h> [scale]
internal static class Program
{
    private static void Main(string[] args)
    {
        if (args.Length < 6) { Console.WriteLine("usage: crop <src> <dst> <x> <y> <w> <h> [scale]"); return; }
        string src = args[0], dst = args[1];
        int x = int.Parse(args[2]), y = int.Parse(args[3]), w = int.Parse(args[4]), h = int.Parse(args[5]);
        double k = args.Length > 6 ? double.Parse(args[6]) : 2.0;

        using var img = Image.FromFile(src);
        int ow = (int)Math.Round(w * k), oh = (int)Math.Round(h * k);
        using var bmp = new Bitmap(ow, oh);
        using (var g = Graphics.FromImage(bmp))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
            g.DrawImage(img, new Rectangle(0, 0, ow, oh), new Rectangle(x, y, w, h), GraphicsUnit.Pixel);
        }
        bmp.Save(dst, ImageFormat.Png);
        Console.WriteLine($"crop {dst} {ow}x{oh}");
    }
}
