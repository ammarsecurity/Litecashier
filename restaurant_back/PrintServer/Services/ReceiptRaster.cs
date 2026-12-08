using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace PrintServer.Services;

/// <summary>Converts a rendered receipt bitmap into ESC/POS raster commands (GS v 0).</summary>
[SupportedOSPlatform("windows")]
internal static class ReceiptRaster
{
    private const int DarkThreshold = 165;
    private const int BandRows = 96;

    public static bool HasInk(Bitmap bitmap)
    {
        var (pixels, stride) = ReadPixels(bitmap);
        var dark = 0;
        for (var y = 0; y < bitmap.Height; y += 2)
        {
            var row = y * stride;
            for (var x = 0; x < bitmap.Width; x += 2)
            {
                if (IsDark(pixels, row + x * 4) && ++dark >= 20)
                    return true;
            }
        }

        return false;
    }

    /// <summary>ESC @, the receipt as raster bands, feed, partial cut.</summary>
    public static byte[] BuildEscPos(Bitmap bitmap)
    {
        var (pixels, stride) = ReadPixels(bitmap);
        var width = bitmap.Width;
        var (top, bottom) = FindInkRows(pixels, stride, width, bitmap.Height);
        var bytesPerRow = (width + 7) / 8;

        using var output = new MemoryStream(bytesPerRow * (bottom - top + 1) + 64);
        output.Write(new byte[] { 0x1B, 0x40 });       // ESC @  initialize
        output.Write(new byte[] { 0x1B, 0x61, 0x00 }); // ESC a 0 left aligned (image is full width)

        for (var y0 = top; y0 <= bottom; y0 += BandRows)
        {
            var rows = Math.Min(BandRows, bottom - y0 + 1);
            output.Write(new byte[]
            {
                0x1D, 0x76, 0x30, 0x00,
                (byte)(bytesPerRow & 0xFF), (byte)(bytesPerRow >> 8),
                (byte)(rows & 0xFF), (byte)(rows >> 8)
            });

            var line = new byte[bytesPerRow];
            for (var y = y0; y < y0 + rows; y++)
            {
                Array.Clear(line);
                var row = y * stride;
                for (var x = 0; x < width; x++)
                {
                    if (IsDark(pixels, row + x * 4))
                        line[x >> 3] |= (byte)(0x80 >> (x & 7));
                }

                output.Write(line);
            }
        }

        output.Write(new byte[] { 0x1B, 0x64, 0x04 });       // ESC d 4  feed 4 lines
        output.Write(new byte[] { 0x1D, 0x56, 0x42, 0x00 }); // GS V B 0 partial cut
        return output.ToArray();
    }

    private static (int Top, int Bottom) FindInkRows(byte[] pixels, int stride, int width, int height)
    {
        int RowHasInk(int y)
        {
            var row = y * stride;
            for (var x = 0; x < width; x++)
            {
                if (IsDark(pixels, row + x * 4))
                    return 1;
            }
            return 0;
        }

        var top = 0;
        while (top < height - 1 && RowHasInk(top) == 0)
            top++;

        var bottom = height - 1;
        while (bottom > top && RowHasInk(bottom) == 0)
            bottom--;

        return (Math.Max(0, top - 8), Math.Min(height - 1, bottom + 16));
    }

    private static bool IsDark(byte[] bgra, int offset)
    {
        // Treat transparent pixels as paper.
        if (bgra[offset + 3] < 128)
            return false;
        var lum = (bgra[offset + 2] * 299 + bgra[offset + 1] * 587 + bgra[offset] * 114) / 1000;
        return lum < DarkThreshold;
    }

    private static (byte[] Pixels, int Stride) ReadPixels(Bitmap bitmap)
    {
        var rect = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
        var data = bitmap.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var pixels = new byte[data.Stride * bitmap.Height];
            Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
            return (pixels, data.Stride);
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }
}
