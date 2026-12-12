using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace GameLibrary.Desktop.Imaging;

/// <summary>A decoded cover and the colour drawn from it.</summary>
internal sealed record CoverImage(Bitmap Bitmap, Color Accent);

/// <summary>
/// Decodes covers off the interface thread at the size they are shown, and keeps the most recently used
/// ones in memory. Bitmaps leaving the cache are not disposed: a view may still be drawing one, and the
/// garbage collector reclaims them once nothing does.
/// </summary>
internal static class CoverImages
{
    public const int DecodeWidth = 360;
    private const int Capacity = 400;

    private static readonly Lock Gate = new();
    private static readonly Dictionary<string, LinkedListNode<(string Path, Task<CoverImage?> Image)>> Index = new(StringComparer.OrdinalIgnoreCase);
    private static readonly LinkedList<(string Path, Task<CoverImage?> Image)> Recency = new();

    public static Task<CoverImage?> LoadAsync(string path)
    {
        lock (Gate)
        {
            if (Index.TryGetValue(path, out var node))
            {
                Recency.Remove(node);
                Recency.AddFirst(node);
                return node.Value.Image;
            }

            var task = Task.Run(() => Decode(path));
            Index[path] = Recency.AddFirst((path, task));
            while (Recency.Count > Capacity)
            {
                Index.Remove(Recency.Last!.Value.Path);
                Recency.RemoveLast();
            }

            return task;
        }
    }

    /// <summary>Forgets every decoded cover, for example after the cache on disk was cleared.</summary>
    public static void Clear()
    {
        lock (Gate)
        {
            Index.Clear();
            Recency.Clear();
        }
    }

    private static CoverImage? Decode(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            var bitmap = Bitmap.DecodeToWidth(stream, DecodeWidth, BitmapInterpolationMode.HighQuality);
            return new CoverImage(bitmap, Accents.From(bitmap));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }
}

/// <summary>
/// Draws one representative colour from an image: the most vivid of its common colours, tuned so it reads
/// as a glow against the dark canvas rather than as a block of paint.
/// </summary>
internal static class Accents
{
    private const int Sample = 32;

    public static Color From(Bitmap bitmap)
    {
        using var small = bitmap.CreateScaledBitmap(new PixelSize(Sample, Math.Max(1, (int)(Sample * bitmap.Size.Height / Math.Max(1, bitmap.Size.Width)))), BitmapInterpolationMode.MediumQuality);
        var size = small.PixelSize;
        using var target = new WriteableBitmap(size, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
        using var buffer = target.Lock();
        small.CopyPixels(buffer);

        // Rows may be padded, so copy each row's pixels into one tightly packed array.
        var pixels = new byte[size.Width * size.Height * 4];
        for (var row = 0; row < size.Height; row++)
            Marshal.Copy(buffer.Address + row * buffer.RowBytes, pixels, row * size.Width * 4, size.Width * 4);
        return Pick(pixels, bgra: true);
    }

    /// <summary>Buckets pixels by hue and returns the bucket with the most saturated, bright weight.</summary>
    internal static Color Pick(ReadOnlySpan<byte> pixels, bool bgra)
    {
        const int Buckets = 12;
        Span<double> weight = stackalloc double[Buckets];
        Span<double> red = stackalloc double[Buckets];
        Span<double> green = stackalloc double[Buckets];
        Span<double> blue = stackalloc double[Buckets];

        for (var offset = 0; offset + 3 < pixels.Length; offset += 4)
        {
            var (r, g, b, a) = bgra
                ? (pixels[offset + 2], pixels[offset + 1], pixels[offset], pixels[offset + 3])
                : (pixels[offset], pixels[offset + 1], pixels[offset + 2], pixels[offset + 3]);
            if (a < 128)
                continue;
            var hsv = new Color(255, r, g, b).ToHsv();
            if (hsv.V < 0.2 || hsv.S < 0.15)
                continue;
            var bucket = (int)(hsv.H / 360 * Buckets) % Buckets;
            var w = hsv.S * hsv.S * hsv.V;
            weight[bucket] += w;
            red[bucket] += r * w;
            green[bucket] += g * w;
            blue[bucket] += b * w;
        }

        var best = -1;
        for (var bucket = 0; bucket < Buckets; bucket++)
            if (weight[bucket] > 0 && (best < 0 || weight[bucket] > weight[best]))
                best = bucket;
        if (best < 0)
            return Design.Palette.Accent;

        var average = new Color(255, (byte)(red[best] / weight[best]), (byte)(green[best] / weight[best]), (byte)(blue[best] / weight[best])).ToHsv();
        return HsvColor.ToRgb(average.H, Math.Clamp(average.S, 0.45, 0.85), Math.Clamp(average.V, 0.7, 0.95));
    }
}
