using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Button = System.Windows.Controls.Button;
using ContextMenu = System.Windows.Controls.ContextMenu;
using Forms = System.Windows.Forms;

namespace PasteWin.App;

public partial class MainWindow
{
    private const uint NoSize = 0x0001;
    private const uint NoZOrder = 0x0004;
    private const uint NoActivate = 0x0010;
    private const int HorizontalMouseWheel = 0x020E;
    private ScrollViewer? animatedScroll;
    private double scrollStart;
    private double scrollTarget;
    private long scrollStarted;

    internal void ShowRack()
    {
        bool animate = !IsVisible || WindowState == WindowState.Minimized;
        var handle = new WindowInteropHelper(this).EnsureHandle();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;

        PositionRack(handle);
        Show();
        Activate();

        if (!animate || !SystemParameters.ClientAreaAnimation)
        {
            RackSlide.BeginAnimation(TranslateTransform.YProperty, null);
            RackSurface.BeginAnimation(OpacityProperty, null);
            RackSurface.Opacity = 1;
            return;
        }

        var motion = new DoubleAnimation(Height, 0, TimeSpan.FromMilliseconds(240))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        RackSlide.BeginAnimation(TranslateTransform.YProperty, motion);
        RackSurface.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
    }

    private static void PositionRack(nint handle)
    {
        var screen = Forms.Screen.FromPoint(Forms.Cursor.Position);
        var work = screen.WorkingArea;
        // Move onto the target monitor before measuring the window's effective DPI.
        if (Forms.Screen.FromHandle(handle).DeviceName != screen.DeviceName)
            SetWindowPos(handle, 0, work.Left, work.Bottom - 1, 0, 0, NoSize | NoZOrder | NoActivate);
        var scale = Math.Max(96u, GetDpiForWindow(handle)) / 96.0;
        var margin = (int)Math.Round(14 * scale);
        var taskbarGap = (int)Math.Round(5 * scale);
        var width = Math.Max(1, Math.Min(work.Width - 2 * margin, (int)Math.Round(960 * scale)));
        var height = Math.Max(1, Math.Min(work.Height - 2 * margin, (int)Math.Round(296 * scale)));
        SetWindowPos(handle, 0, work.Left + (work.Width - width) / 2, work.Bottom - height - taskbarGap,
            width, height, NoZOrder | NoActivate);
    }

    private void RackActionsClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button)
            return;

        var menu = new ContextMenu();
        bool hasSelection = Results.SelectedItem is not null;
        bool isHistory = SelectedBoard.Id is null;
        AddMenuItem(menu, "Copy as text", () => CopySelected(SelectedInOrder(), plainText: true),
            Results.SelectedItems.Count > 0, glyph: "\uE8D2");
        AddMenuItem(menu, "Preview", () => EditSelected(false, preview: true), hasSelection, glyph: "\uE890");
        AddMenuItem(menu, "Rename clip", () => EditSelected(true), hasSelection, glyph: "\uE8AC");
        AddMenuItem(menu, "Edit clip text", () => EditSelected(false), hasSelection, glyph: "\uE70F");
        AddMenuItem(menu, isHistory ? "Delete clip" : "Unpin selected", () =>
        {
            DeleteClick(sender, e);
            return Task.CompletedTask;
        }, hasSelection, glyph: isHistory ? "\uE74D" : "\uE77A");
        menu.Items.Add(new Separator());
        AddBoardActions(menu);
        menu.Items.Add(new Separator());
        AddMenuItem(menu, Filters.Visibility == Visibility.Visible ? "Hide filters" : "Show filters", () =>
        {
            Filters.Visibility = Filters.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            return Task.CompletedTask;
        }, glyph: "\uE71C");
        AddMenuItem(menu, Tag as string == "Compact" ? "Standard cards" : "Compact cards", () =>
        {
            Tag = Tag as string == "Compact" ? null : "Compact";
            return Task.CompletedTask;
        }, glyph: Tag as string == "Compact" ? "\uE8A9" : "\uE8FD");
        AddMenuItem(menu, "Erase history", () =>
        {
            EraseClick(sender, e);
            return Task.CompletedTask;
        }, library is not null, glyph: "\uE74D");
        OpenMenu(button, menu, PlacementMode.Top);
    }

    private void ClearFiltersClick(object sender, RoutedEventArgs e)
    {
        SourceFilter.Clear();
        SinceFilter.SelectedDate = null;
    }

    private void MinimizeRack(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void CloseRack(object sender, RoutedEventArgs e) => Close();

    private void ScrollRack(object sender, MouseWheelEventArgs e)
    {
        e.Handled = ScrollByWheel(-e.Delta);
    }

    private bool ScrollByWheel(int delta)
    {
        if (VisualTreeHelper.GetChildrenCount(Results) == 0 ||
            VisualTreeHelper.GetChild(Results, 0) is not System.Windows.Controls.Decorator container ||
            container.Child is not ScrollViewer scroll || scroll.ScrollableWidth <= 0 ||
            SystemParameters.WheelScrollLines == 0)
            return false;

        double step = SystemParameters.WheelScrollLines < 0 ? scroll.ViewportWidth : SystemParameters.WheelScrollLines * 32;
        double origin = animatedScroll == scroll ? scrollTarget : scroll.HorizontalOffset;
        double destination = Math.Clamp(origin + step * delta / Mouse.MouseWheelDeltaForOneLine, 0, scroll.ScrollableWidth);

        if (!SystemParameters.ClientAreaAnimation)
        {
            StopScrollAnimation();
            scroll.ScrollToHorizontalOffset(destination);
            return true;
        }

        if (animatedScroll != scroll)
        {
            StopScrollAnimation();
            animatedScroll = scroll;
            CompositionTarget.Rendering += AdvanceScrollAnimation;
        }

        scrollStart = scroll.HorizontalOffset;
        scrollTarget = destination;
        scrollStarted = Stopwatch.GetTimestamp();
        return true;
    }

    private void AdvanceScrollAnimation(object? sender, EventArgs e)
    {
        if (animatedScroll is not { } scroll)
            return;

        double progress = Math.Min(1, Stopwatch.GetElapsedTime(scrollStarted).TotalMilliseconds / 180);
        double easing = 1 - Math.Pow(1 - progress, 3);
        double offset = Math.Clamp(scrollStart + (scrollTarget - scrollStart) * easing, 0, scroll.ScrollableWidth);
        scroll.ScrollToHorizontalOffset(offset);
        if (progress >= 1)
            StopScrollAnimation();
    }

    private void StopScrollAnimation(object sender, MouseButtonEventArgs e) => StopScrollAnimation();

    private void StopScrollAnimation()
    {
        if (animatedScroll is null)
            return;

        CompositionTarget.Rendering -= AdvanceScrollAnimation;
        animatedScroll = null;
    }

    private nint RackWindowMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == HorizontalMouseWheel && Results.IsMouseOver)
            handled = ScrollByWheel(unchecked((short)(wParam.ToInt64() >> 16)));

        return 0;
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);
}
