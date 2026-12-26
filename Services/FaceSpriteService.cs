using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Veylit.Models;

namespace Veylit.Services;

/// <summary>
/// One-time startup sprite-sheet processor for assets/face.jpg.
/// Converts black-on-white ink into crisp white-on-transparent BitmapSources
/// and auto-slices every face via row/column projection splitting.
/// Zero runtime per-frame allocations.
/// </summary>
public static class FaceSpriteService
{
    private static readonly Lazy<List<BitmapSource>> CachedFaces = new(LoadAndSliceFaces);

    // Verified 0-based indices across the 52 faces in assets/face.jpg:
    // Row 0: 0..5 | Row 1: 6..11 | Row 2: 12..18 | Row 3: 19..25
    // Row 4: 26..32 | Row 5: 33..38 | Row 6: 39..44 | Row 7: 45..51
    private static readonly int[] IdlePool = [1, 2, 21, 13];
    private static readonly int[] PeekPool = [3, 6, 16, 17];
    private static readonly int[] TaskDonePool = [0, 8, 9, 31, 32, 33, 34, 39, 40];
    private static readonly int[] DeepWorkPool = [14, 7, 2, 21];
    private static readonly int[] SurprisedPool = [5, 10, 18, 28, 37, 45, 48];
    private static readonly int[] SleepyPool = [12, 13, 15, 22, 51];
    private static readonly int[] ProudPool = [9, 14, 19, 24, 41, 42, 49];
    private static readonly int[] BlinkPool = [12, 22, 13];
    private static readonly int[] SillyPool = [26, 38, 41, 42, 47, 17];

    private static readonly Dictionary<MiniEyeMood, int[]> MoodPools = new()
    {
        [MiniEyeMood.Happy] = [1, 8, 32, 39, 40],
        [MiniEyeMood.Calm] = [2, 13, 19, 21, 16],
        [MiniEyeMood.Focused] = [6, 7, 14, 3],
        [MiniEyeMood.Wink] = [9, 26, 41, 42, 49],
        [MiniEyeMood.Tired] = [12, 15, 22, 51]
    };

    public static IReadOnlyList<BitmapSource> Faces => CachedFaces.Value;

    public static int Count => CachedFaces.Value.Count;

    public static BitmapSource? GetFace(int index)
    {
        var list = CachedFaces.Value;
        if (list.Count == 0) return null;
        int safe = ((index % list.Count) + list.Count) % list.Count;
        return list[safe];
    }

    public static int PickIndexForExpression(MascotExpression expression, bool randomize)
    {
        int[] pool = expression switch
        {
            MascotExpression.Idle => IdlePool,
            MascotExpression.Peek => PeekPool,
            MascotExpression.TaskDone => TaskDonePool,
            MascotExpression.DeepWork => DeepWorkPool,
            MascotExpression.Proud => ProudPool,
            MascotExpression.Blink => BlinkPool,
            MascotExpression.Surprised => SurprisedPool,
            MascotExpression.Sleepy => SleepyPool,
            _ => IdlePool
        };

        int count = CachedFaces.Value.Count;
        if (count == 0) return 0;

        int chosen = randomize
            ? pool[Random.Shared.Next(pool.Length)]
            : pool[0];

        return Math.Clamp(chosen, 0, count - 1);
    }

    public static int PickRandomSillyIndex()
    {
        int count = CachedFaces.Value.Count;
        if (count == 0) return 0;
        return Math.Clamp(SillyPool[Random.Shared.Next(SillyPool.Length)], 0, count - 1);
    }

    public static int PickRandomAnyIndex(int? excludeIndex = null)
    {
        int count = CachedFaces.Value.Count;
        if (count <= 1) return 0;

        int next;
        do
        {
            next = Random.Shared.Next(count);
        } while (excludeIndex.HasValue && next == excludeIndex.Value);

        return next;
    }

    public static int PickForMood(MiniEyeMood mood, int seedSalt = 0)
    {
        int count = CachedFaces.Value.Count;
        if (count == 0) return 0;

        int[] pool = MoodPools.TryGetValue(mood, out var found) ? found : IdlePool;
        int idx = pool[Math.Abs(seedSalt) % pool.Length];
        return Math.Clamp(idx, 0, count - 1);
    }

    private static List<BitmapSource> LoadAndSliceFaces()
    {
        var result = new List<BitmapSource>();
        string spritePath = ResolveSpritePath();
        if (!File.Exists(spritePath))
        {
            return result;
        }

        try
        {
            using var stream = File.OpenRead(spritePath);
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            var frame = decoder.Frames[0];
            var formatted = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);

            int width = formatted.PixelWidth;
            int height = formatted.PixelHeight;
            int stride = width * 4;
            byte[] srcPixels = new byte[height * stride];
            formatted.CopyPixels(srcPixels, stride, 0);

            // Compute luminance map & build white-on-transparent Pbgra32 pixel buffer once
            byte[] lumMap = new byte[width * height];
            byte[] whitePbgra = new byte[srcPixels.Length];

            for (int y = 0; y < height; y++)
            {
                int rowOffset = y * stride;
                int lumRowOffset = y * width;
                for (int x = 0; x < width; x++)
                {
                    int idx = rowOffset + x * 4;
                    byte b = srcPixels[idx + 0];
                    byte g = srcPixels[idx + 1];
                    byte r = srcPixels[idx + 2];

                    byte lum = (byte)((r * 299 + g * 587 + b * 114) / 1000);
                    lumMap[lumRowOffset + x] = lum;

                    // Luminance > 230 => transparent; darker ink => pure white (#FFFFFF) with smooth alpha
                    byte alpha = lum > 230 ? (byte)0 : (byte)(255 - lum);
                    whitePbgra[idx + 0] = alpha;
                    whitePbgra[idx + 1] = alpha;
                    whitePbgra[idx + 2] = alpha;
                    whitePbgra[idx + 3] = alpha;
                }
            }

            // Step 1: Detect horizontal row bands
            int[] rowInk = new int[height];
            for (int y = 0; y < height; y++)
            {
                int cnt = 0;
                int lumRow = y * width;
                for (int x = 0; x < width; x++)
                {
                    if (lumMap[lumRow + x] < 215) cnt++;
                }
                rowInk[y] = cnt;
            }

            var rowBands = new List<(int Y0, int Y1)>();
            bool inRow = false;
            int rowStart = 0;
            for (int y = 0; y < height; y++)
            {
                if (rowInk[y] > 0 && !inRow)
                {
                    inRow = true;
                    rowStart = y;
                }
                else if (rowInk[y] == 0 && inRow)
                {
                    // Merge tiny <= 6px vertical gaps inside a row
                    int probe = y;
                    while (probe < height && rowInk[probe] == 0 && (probe - y) <= 6)
                    {
                        probe++;
                    }
                    if (probe < height && rowInk[probe] > 0)
                    {
                        continue;
                    }
                    inRow = false;
                    rowBands.Add((rowStart, y - 1));
                }
            }
            if (inRow)
            {
                rowBands.Add((rowStart, height - 1));
            }

            // Step 2: Within each row band, find column segments & merge intra-face gaps <= 25px
            int mergeGapThreshold = Math.Max(22, (int)Math.Round(width * 0.034));
            foreach (var (ry0, ry1) in rowBands)
            {
                int[] colInk = new int[width];
                for (int x = 0; x < width; x++)
                {
                    int cnt = 0;
                    for (int y = ry0; y <= ry1; y++)
                    {
                        if (lumMap[y * width + x] < 215) cnt++;
                    }
                    colInk[x] = cnt;
                }

                var segments = new List<(int X0, int X1)>();
                bool inSeg = false;
                int segStart = 0;
                for (int x = 0; x < width; x++)
                {
                    if (colInk[x] > 0 && !inSeg)
                    {
                        inSeg = true;
                        segStart = x;
                    }
                    else if (colInk[x] == 0 && inSeg)
                    {
                        inSeg = false;
                        segments.Add((segStart, x - 1));
                    }
                }
                if (inSeg)
                {
                    segments.Add((segStart, width - 1));
                }

                var mergedFaces = new List<(int X0, int X1)>();
                foreach (var seg in segments)
                {
                    if (mergedFaces.Count == 0)
                    {
                        mergedFaces.Add(seg);
                        continue;
                    }

                    var prev = mergedFaces[^1];
                    int gap = seg.X0 - prev.X1 - 1;
                    if (gap <= mergeGapThreshold)
                    {
                        mergedFaces[^1] = (prev.X0, seg.X1);
                    }
                    else
                    {
                        mergedFaces.Add(seg);
                    }
                }

                // Step 3: Trim tight vertical bounds per face and copy into padded frozen BitmapSource
                foreach (var (fx0, fx1) in mergedFaces)
                {
                    int minX = fx1, maxX = fx0, minY = ry1, maxY = ry0;
                    bool anyInk = false;

                    for (int y = ry0; y <= ry1; y++)
                    {
                        int lumRow = y * width;
                        for (int x = fx0; x <= fx1; x++)
                        {
                            if (lumMap[lumRow + x] <= 230)
                            {
                                anyInk = true;
                                if (x < minX) minX = x;
                                if (x > maxX) maxX = x;
                                if (y < minY) minY = y;
                                if (y > maxY) maxY = y;
                            }
                        }
                    }

                    if (!anyInk) continue;

                    int cw = maxX - minX + 1;
                    int ch = maxY - minY + 1;
                    if (cw < 8 || ch < 6) continue;

                    const int pad = 4;
                    int side = Math.Max(cw, ch) + pad * 2;
                    int offsetX = (side - cw) / 2;
                    int offsetY = (side - ch) / 2;

                    int dstStride = side * 4;
                    byte[] cropPixels = new byte[side * dstStride];

                    for (int y = 0; y < ch; y++)
                    {
                        int srcRow = (minY + y) * stride + minX * 4;
                        int dstRow = (offsetY + y) * dstStride + offsetX * 4;
                        Buffer.BlockCopy(whitePbgra, srcRow, cropPixels, dstRow, cw * 4);
                    }

                    var bmp = new WriteableBitmap(side, side, 96, 96, PixelFormats.Pbgra32, null);
                    bmp.WritePixels(new Int32Rect(0, 0, side, side), cropPixels, dstStride, 0);
                    bmp.Freeze();
                    result.Add(bmp);
                }
            }
        }
        catch
        {
            // Return whatever sprites succeeded; caller falls back gracefully if empty.
        }

        return result;
    }

    private static string ResolveSpritePath()
    {
        string baseDir = Path.Combine(AppContext.BaseDirectory, "assets", "face.jpg");
        if (File.Exists(baseDir)) return baseDir;

        string currentDir = Path.Combine(Environment.CurrentDirectory, "assets", "face.jpg");
        return currentDir;
    }
}
