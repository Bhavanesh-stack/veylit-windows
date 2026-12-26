using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Veylit.Services;

/// <summary>
/// Builds and freezes a single 128x128 monochrome noise tile ImageBrush once at startup.
/// Zero per-frame allocations or shader/blur overhead on Intel UHD graphics.
/// </summary>
public static class GrainOverlayService
{
    private static readonly Lazy<ImageBrush> CachedBrush = new(CreateFrozenGrainBrush);

    public static ImageBrush Brush => CachedBrush.Value;

    private static ImageBrush CreateFrozenGrainBrush()
    {
        const int size = 128;
        byte[] pixels = new byte[size * size * 4];

        // Deterministic lightweight LCG noise for subtle matte texture.
        uint seed = 0x5EEDBEEFu;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            seed = unchecked(seed * 1664525u + 1013904223u);
            byte luma = (byte)(190 + ((seed >> 24) & 0x3F));
            byte alpha = (byte)(((seed >> 16) & 0x03) + 5); // 5..8 alpha (~2.5-3%)

            // Premultiplied BGRA
            byte premul = (byte)((luma * alpha) / 255);
            pixels[i + 0] = premul;
            pixels[i + 1] = premul;
            pixels[i + 2] = premul;
            pixels[i + 3] = alpha;
        }

        var bitmap = new WriteableBitmap(size, size, 96, 96, PixelFormats.Pbgra32, null);
        bitmap.WritePixels(new Int32Rect(0, 0, size, size), pixels, size * 4, 0);
        bitmap.Freeze();

        var brush = new ImageBrush(bitmap)
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, size, size),
            ViewportUnits = BrushMappingMode.Absolute,
            Stretch = Stretch.None
        };
        brush.Freeze();
        return brush;
    }
}
