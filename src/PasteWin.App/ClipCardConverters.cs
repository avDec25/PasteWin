using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PasteWin.Windows;
using Binding = System.Windows.Data.Binding;

namespace PasteWin.App;

public sealed class PinboardSwatchFillConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not SolidColorBrush outline)
            return DependencyProperty.UnsetValue;

        var color = outline.Color;
        const double shade = 0.60;
        var fill = new SolidColorBrush(System.Windows.Media.Color.FromArgb(
            color.A, (byte)(color.R * shade), (byte)(color.G * shade), (byte)(color.B * shade)));
        fill.Freeze();
        return fill;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class ClipImageConverter : IValueConverter
{
    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is string { Length: > 0 } encoded ? Decode(encoded) : null;

    internal static BitmapSource? Decode(string encoded)
    {
        try
        {
            return Decode(System.Convert.FromBase64String(encoded));
        }
        catch (FormatException)
        {
            return null;
        }
    }

    internal static BitmapSource? Decode(byte[] png)
    {
        try
        {
            using var stream = new MemoryStream(png, writable: false);
            var frame = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            frame.Freeze();
            return frame;
        }
        catch (Exception error) when (error is IOException or NotSupportedException or ArgumentException or FileFormatException)
        {
            return null;
        }
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class ClipHeaderBrushConverter : IValueConverter
{
    private readonly Dictionary<string, (SolidColorBrush Background, System.Windows.Media.Brush Text)> colors =
        new(StringComparer.Ordinal);

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (SystemParameters.HighContrast)
            return parameter is string contrastRole && contrastRole == "Text" ?
                System.Windows.SystemColors.WindowTextBrush : System.Windows.SystemColors.WindowBrush;

        if (value is not string { Length: > 0 } icon)
            return DependencyProperty.UnsetValue;

        if (!colors.TryGetValue(icon, out var brushes))
        {
            if (ClipImageConverter.Decode(icon) is not { } bitmap)
                return DependencyProperty.UnsetValue;

            var hex = ApplicationIcons.DominantColor(bitmap);
            var rgb = int.Parse(hex.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
            var color = System.Windows.Media.Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
            double luminance = 0.2126 * Linearize(color.R) + 0.7152 * Linearize(color.G) + 0.0722 * Linearize(color.B);
            var background = new SolidColorBrush(color);
            background.Freeze();
            brushes = (background, luminance > 0.179 ? System.Windows.Media.Brushes.Black : System.Windows.Media.Brushes.White);
            if (colors.Count >= 64)
                colors.Clear();
            colors.Add(icon, brushes);
        }

        return parameter is string role && role == "Text" ? brushes.Text : brushes.Background;
    }

    private static double Linearize(byte channel)
    {
        var value = channel / 255.0;
        return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}
