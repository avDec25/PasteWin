using System.Buffers.Binary;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PasteWin.Core;

namespace PasteWin.Windows;

internal static class ClipboardImageCodec
{
    public static ClipboardImage? Normalize(byte[]? png, byte[]? dib)
    {
        var bitmap = (png is null ? null : DecodePng(png)) ?? (dib is null ? null : DecodeDib(dib));
        if (bitmap is null)
            return null;

        var normalized = EncodePng(bitmap);
        if (normalized.Length > ClipboardImage.MaxEncodedBytes)
            return null;

        double scale = Math.Min(1, 216.0 / Math.Max(bitmap.PixelWidth, bitmap.PixelHeight));
        var thumbnail = scale == 1 ? bitmap : new TransformedBitmap(bitmap, new ScaleTransform(scale, scale));
        return new ClipboardImage(normalized, EncodePng(thumbnail), bitmap.PixelWidth, bitmap.PixelHeight);
    }

    public static BitmapSource? DecodePng(byte[] png)
    {
        if (png.Length is < 24 or > ClipboardImage.MaxEncodedBytes ||
            !png.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) ||
            !png.AsSpan(12, 4).SequenceEqual("IHDR"u8))
            return null;

        int width = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16));
        int height = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20));
        if (!ValidSize(width, height))
            return null;

        try
        {
            using var stream = new MemoryStream(png, writable: false);
            var frame = BitmapFrame.Create(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
            if (frame.PixelWidth != width || frame.PixelHeight != height)
                return null;

            var image = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
            image.Freeze();
            return image;
        }
        catch (Exception error) when (error is IOException or ArgumentException or NotSupportedException or FileFormatException
                                      or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }

    // Clipboard DIBs have a bitmap information header but no BMP file header.
    private static BitmapSource? DecodeDib(byte[] dib)
    {
        var layout = GetDibLayout(dib);
        if (layout is not { } format)
            return null;

        var (width, height, step, stride, offset, topDown, alpha) = format;
        var pixels = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            int input = offset + (topDown ? y : height - 1 - y) * stride;
            int output = y * width * 4;
            for (int x = 0; x < width; x++, input += step, output += 4)
            {
                pixels[output] = dib[input];
                pixels[output + 1] = dib[input + 1];
                pixels[output + 2] = dib[input + 2];
                pixels[output + 3] = alpha ? dib[input + 3] : (byte)255;
            }
        }

        var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        image.Freeze();
        return image;
    }

    internal static bool SupportsDib(byte[] dib) => GetDibLayout(dib).HasValue;

    private static (int Width, int Height, int Step, int Stride, int Offset, bool TopDown, bool Alpha)? GetDibLayout(byte[] dib)
    {
        if (dib.Length < 40)
            return null;

        int header = ReadInt(dib, 0);
        int width = ReadInt(dib, 4);
        int signedHeight = ReadInt(dib, 8);
        if (header is not (40 or 52 or 56 or 108 or 124) || header > dib.Length || signedHeight == int.MinValue)
            return null;

        int height = Math.Abs(signedHeight);
        int planes = BinaryPrimitives.ReadUInt16LittleEndian(dib.AsSpan(12));
        int bits = BinaryPrimitives.ReadUInt16LittleEndian(dib.AsSpan(14));
        int compression = ReadInt(dib, 16);
        if (!ValidSize(width, height) || planes != 1 || bits is not (24 or 32) ||
            (compression != 0 && (compression != 3 || bits != 32)) || ReadInt(dib, 32) != 0)
            return null;

        // Support the standard BGR layout and the usual 8-bit RGBA bitfields.
        bool alpha = false;
        int offset = header;
        if (compression == 3)
        {
            if (dib.Length < 52 || ReadInt(dib, 40) != 0x00FF0000 ||
                ReadInt(dib, 44) != 0x0000FF00 || ReadInt(dib, 48) != 0x000000FF)
                return null;

            offset = Math.Max(header, 52);
            alpha = header >= 56 && unchecked((uint)ReadInt(dib, 52)) == 0xFF000000u;
        }

        int step = bits / 8;
        int stride = (width * step + 3) & ~3;
        if ((long)stride * height > dib.Length - offset)
            return null;

        return (width, height, step, stride, offset, signedHeight < 0, alpha);
    }

    public static byte[] EncodeDib(BitmapSource image)
    {
        var bitmap = new FormatConvertedBitmap(image, PixelFormats.Bgr24, null, 0);
        int stride = (bitmap.PixelWidth * 3 + 3) & ~3;
        var result = new byte[40 + stride * bitmap.PixelHeight];
        BinaryPrimitives.WriteInt32LittleEndian(result, 40);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(4), bitmap.PixelWidth);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(8), -bitmap.PixelHeight);
        BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(12), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(14), 24);
        bitmap.CopyPixels(new System.Windows.Int32Rect(0, 0, bitmap.PixelWidth, bitmap.PixelHeight), result, stride, 40);
        return result;
    }

    public static byte[] EncodePng(BitmapSource image)
    {
        using var stream = new MemoryStream();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        encoder.Save(stream);
        return stream.ToArray();
    }

    private static bool ValidSize(int width, int height) =>
        width > 0 && height > 0 && (long)width * height <= ClipboardImage.MaxPixels;

    private static int ReadInt(byte[] bytes, int offset) =>
        BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset));
}
