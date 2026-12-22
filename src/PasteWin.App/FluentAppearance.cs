using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using SystemColors = System.Windows.SystemColors;

namespace PasteWin.App;

internal static class FluentAppearance
{
    private const string Personalize = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const int UseImmersiveDarkMode = 20;
    private const int WindowCornerPreference = 33;
    private const int SystemBackdropType = 38;

    internal enum Material
    {
        Acrylic = 3,
    }

    public static void Refresh(Window window, Material material)
    {
        bool contrast = SystemParameters.HighContrast;
        bool dark = !contrast && ReadPreference("AppsUseLightTheme", 1) == 0;
        bool transparency = !contrast && ReadPreference("EnableTransparency", 1) != 0;
        var handle = new WindowInteropHelper(window).Handle;
        var source = handle == 0 ? null : HwndSource.FromHwnd(handle);
        bool active = source is not null &&
            ApplyBackdrop(source, material, dark, transparency);
        var colors = window.Resources;

        if (contrast)
        {
            colors["FluentBase"] = SystemColors.WindowBrush;
            colors["FluentSurface"] = SystemColors.WindowBrush;
            colors["FluentRackStroke"] = SystemColors.WindowTextBrush;
            colors["FluentToolbar"] = SystemColors.WindowBrush;
            colors["FluentSearch"] = SystemColors.WindowBrush;
            colors["FluentSearchHover"] = SystemColors.WindowBrush;
            colors["FluentSearchStroke"] = SystemColors.WindowTextBrush;
            colors["FluentMenuSurface"] = SystemColors.MenuBrush;
            colors["FluentMenuHover"] = SystemColors.ControlBrush;
            colors["FluentMenuShadow"] = 0.0;
            colors["FluentControl"] = SystemColors.ControlBrush;
            colors["FluentHover"] = SystemColors.ControlBrush;
            colors["FluentPressed"] = SystemColors.ControlBrush;
            colors["FluentSelected"] = SystemColors.WindowBrush;
            colors["FluentCard"] = SystemColors.WindowBrush;
            colors["FluentCardHover"] = SystemColors.ControlBrush;
            colors["FluentCardSelected"] = SystemColors.WindowBrush;
            colors["FluentStroke"] = SystemColors.WindowTextBrush;
            colors["FluentText"] = SystemColors.WindowTextBrush;
            colors["FluentSecondary"] = SystemColors.WindowTextBrush;
            colors["FluentAccent"] = SystemColors.HighlightBrush;
            colors["FluentPrimary"] = SystemColors.HighlightBrush;
            colors["FluentPrimaryHover"] = SystemColors.HighlightBrush;
            colors["FluentPrimaryPressed"] = SystemColors.HighlightBrush;
            colors["FluentOnPrimary"] = SystemColors.HighlightTextBrush;
            colors["FluentDanger"] = SystemColors.HighlightBrush;
            colors["FluentDangerHover"] = SystemColors.HighlightBrush;
            colors["FluentDangerPressed"] = SystemColors.HighlightBrush;
            colors["FluentDangerText"] = SystemColors.WindowTextBrush;
            colors["FluentOnDanger"] = SystemColors.HighlightTextBrush;
            colors["FluentScrollbar"] = SystemColors.WindowTextBrush;
        }
        else
        {
            colors["FluentBase"] = Brush(dark ? "#202124" : "#EFF2F6");
            bool acrylic = active && material == Material.Acrylic;
            colors["FluentSurface"] = active ? Brushes.Transparent : colors["FluentBase"];
            colors["FluentRackStroke"] = Brush(dark ? "#36FFFFFF" : "#30000000");
            colors["FluentToolbar"] = acrylic
                ? Brush(dark ? "#18FFFFFF" : "#40FFFFFF")
                : Brush(dark ? "#30FFFFFF" : "#80FFFFFF");
            colors["FluentSearch"] = Brush(dark ? "#25272B" : "#F7F9FC");
            colors["FluentSearchHover"] = Brush(dark ? "#2D3035" : "#FFFFFF");
            colors["FluentSearchStroke"] = Brush(dark ? "#64676D" : "#BFC7D2");
            colors["FluentMenuSurface"] = transparency
                ? Brush(dark ? "#F52B2C30" : "#F5F8FAFD")
                : Brush(dark ? "#2B2C30" : "#F8FAFD");
            colors["FluentMenuHover"] = Brush(dark ? "#20FFFFFF" : "#10000000");
            colors["FluentMenuShadow"] = 0.30;
            colors["FluentControl"] = Brush(dark ? "#2D2D2D" : "#FFFFFF");
            colors["FluentHover"] = Brush(dark ? "#383838" : "#F5F5F5");
            colors["FluentPressed"] = Brush(dark ? "#414141" : "#EAEAEA");
            colors["FluentSelected"] = Brush(dark ? "#253640" : "#EAF5FC");
            colors["FluentCard"] = acrylic
                ? Brush(dark ? "#902D2D2D" : "#8CFFFFFF") : colors["FluentControl"];
            colors["FluentCardHover"] = acrylic
                ? Brush(dark ? "#CC383838" : "#D0FFFFFF") : colors["FluentHover"];
            colors["FluentCardSelected"] = acrylic
                ? Brush(dark ? "#D9253640" : "#D9EAF5FC") : colors["FluentSelected"];
            colors["FluentStroke"] = Brush(dark ? "#505050" : "#D0D0D0");
            colors["FluentText"] = Brush(dark ? "#F5F5F5" : "#1A1A1A");
            colors["FluentSecondary"] = Brush(dark ? "#C5C5C5" : "#555555");
            colors["FluentAccent"] = Brush(dark ? "#85C7F2" : "#0F6CBD");
            colors["FluentPrimary"] = Brush(dark ? "#85C7F2" : "#0F6CBD");
            colors["FluentPrimaryHover"] = Brush(dark ? "#A4D9FB" : "#115EA3");
            colors["FluentPrimaryPressed"] = Brush(dark ? "#69B5E6" : "#0C4C84");
            colors["FluentOnPrimary"] = Brush(dark ? "#102332" : "#FFFFFF");
            colors["FluentDanger"] = Brush("#B4232C");
            colors["FluentDangerHover"] = Brush("#A31B24");
            colors["FluentDangerPressed"] = Brush("#861720");
            colors["FluentDangerText"] = Brush(dark ? "#FF9B9D" : "#A31B24");
            colors["FluentOnDanger"] = Brushes.White;
            colors["FluentScrollbar"] = Brush(dark ? "#929292" : "#797979");
        }

        window.Background = active ? Brushes.Transparent : (Brush)colors["FluentBase"];
        window.Foreground = (Brush)colors["FluentText"];
        window.FontFamily = new System.Windows.Media.FontFamily("Segoe UI Variable Text, Segoe UI");
    }

    public static void AttachDialog(Window dialog)
    {
        dialog.ShowInTaskbar = false;
        Refresh(dialog, Material.Acrylic);
        dialog.SourceInitialized += (_, _) => Refresh(dialog, Material.Acrylic);
    }

    public static void StyleTextField(System.Windows.Controls.TextBox box)
    {
        box.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, "FluentControl");
        box.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty, "FluentText");
        box.SetResourceReference(System.Windows.Controls.Control.BorderBrushProperty, "FluentStroke");
    }

    private static bool ApplyBackdrop(HwndSource source, Material material, bool dark, bool transparency)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621) || source.CompositionTarget is not { } target)
            return false;

        int darkMode = dark ? 1 : 0;
        int rounded = 2;
        int backdrop = transparency ? (int)material : 1;
        DwmSetWindowAttribute(source.Handle, UseImmersiveDarkMode, ref darkMode, sizeof(int));
        DwmSetWindowAttribute(source.Handle, WindowCornerPreference, ref rounded, sizeof(int));
        bool backdropSet = DwmSetWindowAttribute(source.Handle, SystemBackdropType, ref backdrop, sizeof(int)) >= 0;
        var frame = new Margins(transparency && backdropSet ? -1 : 0);
        bool active = DwmExtendFrameIntoClientArea(source.Handle, ref frame) >= 0 && transparency && backdropSet;
        target.BackgroundColor = active ? Colors.Transparent : (dark ? Colors.Black : Colors.White);
        return active;
    }

    private static int ReadPreference(string name, int fallback)
    {
        try
        {
            return Registry.GetValue(Personalize, name, fallback) is int value ? value : fallback;
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or System.Security.SecurityException)
        {
            return fallback;
        }
    }

    private static SolidColorBrush Brush(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze();
        return brush;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Margins(int value)
    {
        public int Left = value;
        public int Right = value;
        public int Top = value;
        public int Bottom = value;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(nint window, ref Margins margins);
}
