using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace NamcoLumenViewaaa.Formats;

public static class BitmapUtil
{
    public static Bitmap FromArgb(uint[] pixels, int width, int height)
    {
        var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        var bd = bmp.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly,
                              PixelFormat.Format32bppArgb);
        try
        {
            var asInt = System.Runtime.CompilerServices.Unsafe.As<int[]>(pixels);
            if (bd.Stride == width * 4)
                Marshal.Copy(asInt, 0, bd.Scan0, width * height);
            else
                for (int y = 0; y < height; y++)
                    Marshal.Copy(asInt, y * width, bd.Scan0 + y * bd.Stride, width);
        }
        finally { bmp.UnlockBits(bd); }
        return bmp;
    }
}
