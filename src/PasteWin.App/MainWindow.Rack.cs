using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Button = System.Windows.Controls.Button;
using ContextMenu = System.Windows.Controls.ContextMenu;
using Forms = System.Windows.Forms;

namespace PasteWin.App;

public partial class MainWindow
{
    private const uint NoSize = 0x0001;
    private const uint NoZOrder = 0x0004;
    private const uint NoActivate = 0x0010;
    private const uint OwnerWindow = 4;
    private const int ExtendedStyle = -20;
    private const int ToolWindow = 0x00000080;
    private const int AppWindow = 0x00040000;
    private const int HorizontalMouseWheel = 0x020E;
    private const int MouseLowLevel = 14;
    private const uint RootWindow = 2;
    private const int LeftButtonDown = 0x0201;
    private const int RightButtonDown = 0x0204;
    private const int MiddleButtonDown = 0x0207;
    private const int ExtraButtonDown = 0x020B;
    private readonly MouseHookCallback outsideClickCallback;
    private nint outsideClickHook;
    private bool dismissingRack;
    private bool returnFocusAfterDismissal;
    private nint rackReturnWindow;
    private nint slidingRack;
    private int rackLeft;
    private int rackTop;
    private int rackRestingTop;
    private int rackHiddenTop;
    private int slideStartTop;
    private int slideEndTop;
    private long slideStarted;
    private int slideDuration;
    private ScrollViewer? animatedScroll;
    private double scrollStart;
    private double scrollTarget;
    private long scrollStarted;

    internal void ShowRack(nint previousWindow)
    {
        var handle = new WindowInteropHelper(this).EnsureHandle();
        var foreground = GetForegroundWindow();
        if (foreground != handle && RackOwnsWindow(handle, foreground))
            return;

        if (previousWindow != 0 && !RackOwnsWindow(handle, previousWindow))
            rackReturnWindow = previousWindow;

        bool wasHidden = !IsVisible || WindowState == WindowState.Minimized;
        if (wasHidden)
        {
            PositionRack(handle);
            WindowState = WindowState.Normal;
        }

        dismissingRack = false;
        returnFocusAfterDismissal = false;
        Topmost = true;
        Show();
        StartWatchingOutsideClicks();
        ActivateRack(handle);
        AnimateRack(handle, rackRestingTop, 240);
    }

    private void ActivateRack(nint handle)
    {
        Activate();
        BringWindowToForeground(handle);
        FocusSelectedClip();
    }

    private static void BringWindowToForeground(nint handle)
    {
        var foreground = GetForegroundWindow();
        if (foreground == handle || SetForegroundWindow(handle))
            return;

        uint currentThread = GetCurrentThreadId();
        uint foregroundThread = GetWindowThreadProcessId(foreground, 0);
        if (foregroundThread == 0 || foregroundThread == currentThread ||
            !AttachThreadInput(currentThread, foregroundThread, true))
            return;

        try
        {
            SetForegroundWindow(handle);
        }
        finally
        {
            AttachThreadInput(currentThread, foregroundThread, false);
        }
    }

    private void DismissRack(bool returnFocus = true)
    {
        if (!IsVisible || WindowState == WindowState.Minimized)
            return;

        returnFocusAfterDismissal |= returnFocus;
        if (dismissingRack)
            return;

        dismissingRack = true;
        StopScrollAnimation();
        AnimateRack(new WindowInteropHelper(this).Handle, rackHiddenTop, 180);
    }

    private void AnimateRack(nint handle, int destination, int milliseconds)
    {
        StopRackAnimation();
        if (!SystemParameters.ClientAreaAnimation || rackTop == destination)
        {
            if (!dismissingRack)
                MoveRack(handle, destination);
            FinishRackDismissal();
            return;
        }

        slidingRack = handle;
        slideStartTop = rackTop;
        slideEndTop = destination;
        slideStarted = Stopwatch.GetTimestamp();
        slideDuration = milliseconds;
        CompositionTarget.Rendering += AdvanceRackAnimation;
    }

    private void AdvanceRackAnimation(object? sender, EventArgs e)
    {
        double progress = Math.Min(1, Stopwatch.GetElapsedTime(slideStarted).TotalMilliseconds / slideDuration);
        double easing = dismissingRack ? Math.Pow(progress, 3) : 1 - Math.Pow(1 - progress, 3);
        int top = slideStartTop + (int)Math.Round((slideEndTop - slideStartTop) * easing);
        if (top != rackTop)
            MoveRack(slidingRack, top);
        if (progress < 1)
            return;

        StopRackAnimation();
        FinishRackDismissal();
    }

    private void StopRackAnimation()
    {
        if (slidingRack == 0)
            return;

        CompositionTarget.Rendering -= AdvanceRackAnimation;
        slidingRack = 0;
    }

    private void MoveRack(nint handle, int top)
    {
        // Move the HWND so DWM moves the backdrop and frame with the WPF content.
        if (SetWindowPos(handle, 0, rackLeft, top, 0, 0, NoSize | NoZOrder | NoActivate))
            rackTop = top;
    }

    private void FinishRackDismissal()
    {
        if (!dismissingRack)
            return;
        StopWatchingOutsideClicks();
        if (IsVisible)
        {
            if (returnFocusAfterDismissal)
                RestoreRackFocus();
            Hide();
            Topmost = false;
        }
        dismissingRack = false;
        returnFocusAfterDismissal = false;
        rackReturnWindow = 0;
    }

    private void RestoreRackFocus()
    {
        if (rackReturnWindow != 0 && IsWindowVisible(rackReturnWindow) && !IsIconic(rackReturnWindow))
            BringWindowToForeground(rackReturnWindow);
    }

    private void StartWatchingOutsideClicks()
    {
        if (outsideClickHook == 0)
            outsideClickHook = SetWindowsHookEx(MouseLowLevel, outsideClickCallback, GetModuleHandle(null), 0);
    }

    private void StopWatchingOutsideClicks()
    {
        if (outsideClickHook == 0)
            return;

        UnhookWindowsHookEx(outsideClickHook);
        outsideClickHook = 0;
    }

    private nint OnRackMouse(int code, nint message, nint data)
    {
        // The first two fields of MSLLHOOKSTRUCT are the screen coordinates.
        if (code == 0 && message.ToInt32() is LeftButtonDown or RightButtonDown or MiddleButtonDown or ExtraButtonDown)
        {
            var point = new ScreenPoint(Marshal.ReadInt32(data), Marshal.ReadInt32(data, sizeof(int)));
            var clicked = GetAncestor(WindowFromPoint(point), RootWindow);
            var handle = new WindowInteropHelper(this).Handle;
            if (handle != 0 && !RackOwnsWindow(handle, clicked))
            {
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () =>
                {
                    if (!OwnedWindows.Cast<Window>().Any(window => window.IsVisible))
                        DismissRack();
                });
            }
        }

        return CallNextHookEx(outsideClickHook, code, message, data);
    }

    private void OnRackDeactivated(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            if (handle != 0 && !RackOwnsWindow(handle, GetForegroundWindow()))
                DismissRack(returnFocus: false);
        });
    }

    private static bool RackOwnsWindow(nint handle, nint candidate)
    {
        for (var window = candidate; window != 0; window = GetWindow(window, OwnerWindow))
        {
            if (window == handle)
                return true;
        }
        return false;
    }

    private static void ExcludeRackFromTaskSwitching(nint handle)
    {
        int style = GetWindowLong(handle, ExtendedStyle);
        SetWindowLong(handle, ExtendedStyle, (style | ToolWindow) & ~AppWindow);
    }

    private void PositionRack(nint handle)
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
        rackLeft = work.Left + (work.Width - width) / 2;
        rackRestingTop = work.Bottom - height - taskbarGap;
        rackHiddenTop = screen.Bounds.Bottom - 1;
        rackTop = SystemParameters.ClientAreaAnimation ? rackHiddenTop : rackRestingTop;
        SetWindowPos(handle, 0, rackLeft, rackTop, width, height, NoZOrder | NoActivate);
    }

    private void RackActionsClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button)
            return;

        var menu = new ContextMenu();
        ScrollViewer.SetVerticalScrollBarVisibility(menu, ScrollBarVisibility.Hidden);
        bool hasSelection = Results.SelectedItem is not null;
        bool isHistory = SelectedBoard.Id is null;
        AddMenuItem(menu, "Copy as plain text", () => CopySelected(SelectedInOrder(), plainText: true),
            Results.SelectedItems.Count > 0, glyph: "\uE8D2");
        AddMenuItem(menu, "Preview", () => EditSelected(false, preview: true), hasSelection, glyph: "\uE890");
        AddMenuItem(menu, "Rename clip", () => EditSelected(true), hasSelection, glyph: "\uE8AC");
        AddMenuItem(menu, "Edit clip text", () => EditSelected(false), hasSelection, glyph: "\uE70F");
        AddMenuItem(menu, isHistory ? "Delete clip" : "Unpin selected", () =>
        {
            DeleteClick(sender, e);
            return Task.CompletedTask;
        }, hasSelection, glyph: isHistory ? "\uE74D" : "\uE77A", destructive: isHistory);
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
        }, library is not null, glyph: "\uE74D", destructive: true);
        OpenMenu(button, menu, PlacementMode.Top);
    }

    private void ClearFiltersClick(object sender, RoutedEventArgs e)
    {
        SourceFilter.Clear();
        SinceFilter.SelectedDate = null;
    }

    private void HideRackClick(object sender, RoutedEventArgs e) => DismissRack();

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
    internal static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint hwnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hwnd, nint processId);

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint thread, uint targetThread, bool attach);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint hwnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(nint hwnd);

    [DllImport("user32.dll")]
    private static extern nint GetWindow(nint hwnd, uint command);

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct ScreenPoint(int x, int y)
    {
        public readonly int X = x;
        public readonly int Y = y;
    }

    private delegate nint MouseHookCallback(int code, nint message, nint data);

    [DllImport("user32.dll", EntryPoint = "SetWindowsHookExW")]
    private static extern nint SetWindowsHookEx(int kind, MouseHookCallback callback, nint module, uint threadId);

    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(nint hook);

    [DllImport("user32.dll")]
    private static extern nint CallNextHookEx(nint hook, int code, nint message, nint data);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandle(string? name);

    [DllImport("user32.dll")]
    private static extern nint WindowFromPoint(ScreenPoint point);

    [DllImport("user32.dll")]
    private static extern nint GetAncestor(nint hwnd, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(nint hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(nint hwnd, int index, int value);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);
}
