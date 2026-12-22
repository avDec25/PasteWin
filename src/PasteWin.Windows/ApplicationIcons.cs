using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PasteWin.Core;

namespace PasteWin.Windows;

public static class ApplicationIcons
{
    private static readonly Dictionary<string, SourceAppearance> Cache = new(StringComparer.OrdinalIgnoreCase);

    internal static SourceAppearance? Read(uint processId)
    {
        try
        {
            var path = ReadExecutablePath(processId);
            if (path is null || path.Length < 3 || path[1] != ':' ||
                new DriveInfo(path[..3]).DriveType != DriveType.Fixed)
                return null;

            lock (Cache)
            {
                if (Cache.TryGetValue(path, out var cached))
                    return cached;
                var description = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim();
                if (description is { Length: > 100 } || description?.Any(char.IsControl) == true)
                    description = null;

                if (ExtractIconEx(path, 0, out var icon, 0, 1) == 0 || icon == 0)
                    return new SourceAppearance([], "", description);

                try
                {
                    var bitmap = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty,
                        BitmapSizeOptions.FromWidthAndHeight(32, 32));
                    var appearance = new SourceAppearance(ClipboardImageCodec.EncodePng(bitmap), DominantColor(bitmap), description);
                    if (Cache.Count >= 64)
                        Cache.Clear();
                    Cache[path] = appearance;
                    return appearance;
                }
                finally
                {
                    DestroyIcon(icon);
                }
            }
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or IOException or
                                      NotSupportedException or UnauthorizedAccessException or FileFormatException or
                                      System.ComponentModel.Win32Exception or COMException)
        {
            return null;
        }
    }

    private static string? ReadExecutablePath(uint processId)
    {
        using var process = OpenProcess(0x1000, false, processId);
        if (process.IsInvalid)
            return null;

        var path = new StringBuilder(32768);
        int size = path.Capacity;
        return QueryFullProcessImageName(process, 0, path, ref size) ? path.ToString() : null;
    }

    public static string DominantColor(BitmapSource icon)
    {
        var image = new FormatConvertedBitmap(icon, PixelFormats.Bgra32, null, 0);
        int stride = image.PixelWidth * 4;
        var pixels = new byte[stride * image.PixelHeight];
        image.CopyPixels(pixels, stride, 0);

        // Group nearby shades and weight them by coverage across the visible icon.
        var buckets = new (int Weight, int Red, int Green, int Blue)[4096];
        int best = 0;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            int alpha = pixels[i + 3];
            if (alpha < 128)
                continue;

            int blue = pixels[i];
            int green = pixels[i + 1];
            int red = pixels[i + 2];
            int key = (red >> 4) << 8 | (green >> 4) << 4 | (blue >> 4);
            ref var bucket = ref buckets[key];
            bucket.Weight += alpha;
            bucket.Red += red * alpha;
            bucket.Green += green * alpha;
            bucket.Blue += blue * alpha;
            if (bucket.Weight > buckets[best].Weight)
                best = key;
        }

        var dominant = buckets[best];
        if (dominant.Weight == 0)
            return "#607080";

        int half = dominant.Weight / 2;
        return $"#{(dominant.Red + half) / dominant.Weight:X2}{(dominant.Green + half) / dominant.Weight:X2}{(dominant.Blue + half) / dominant.Weight:X2}";
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconEx(string file, int index, out nint large, nint small, uint count);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint icon);

    [DllImport("kernel32.dll")]
    private static extern Microsoft.Win32.SafeHandles.SafeProcessHandle OpenProcess(uint access, bool inherit, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(Microsoft.Win32.SafeHandles.SafeProcessHandle process,
        uint flags, StringBuilder path, ref int size);
}
