using System.IO;
using System.Windows.Media.Imaging;
using PasteWin.Core;

namespace PasteWin.Windows;

public static class LocalImagePreview
{
    public static BitmapSource? Load(string path, int maxEdge)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension is not (".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp"))
            return null;

        try
        {
            using var stream = WindowsFileDrop.OpenLocalPreview(path);
            if (stream is null || stream.Length is 0 or > ClipboardImage.MaxEncodedBytes)
                return null;

            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile,
                BitmapCacheOption.OnDemand);
            if (decoder is not (PngBitmapDecoder or JpegBitmapDecoder or GifBitmapDecoder or BmpBitmapDecoder) ||
                decoder.Frames.Count == 0)
                return null;

            var frame = decoder.Frames[0];
            int width = frame.PixelWidth;
            int height = frame.PixelHeight;
            if (width <= 0 || height <= 0 || (long)width * height > ClipboardImage.MaxPixels)
                return null;

            stream.Position = 0;
            var image = new BitmapImage();
            image.BeginInit();
            image.StreamSource = stream;
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            if (width >= height)
                image.DecodePixelWidth = Math.Min(maxEdge, width);
            else
                image.DecodePixelHeight = Math.Min(maxEdge, height);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or FileFormatException or
                                      ArgumentException or InvalidOperationException or NotSupportedException or
                                      System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }
}
