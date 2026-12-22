using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.Toolkit.Uwp.Notifications;
using Forms = System.Windows.Forms;

namespace PasteWin.App;

public partial class App : System.Windows.Application
{
    private WindowsTrayIcon? tray;
    private Icon? trayIcon;
    private Forms.ContextMenuStrip? trayMenu;
    private RackShortcut? rackShortcut;
    private readonly System.Windows.Threading.DispatcherTimer resumeTimer = new();

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Console.CancelKeyPress += OnConsoleCancel;

        var panel = new MainWindow();
        MainWindow = panel;

        rackShortcut = new RackShortcut(Dispatcher, ShowPanel);
        trayMenu = new Forms.ContextMenuStrip();
        var version = typeof(App).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion.Split('+', 2)[0] ?? typeof(App).Assembly.GetName().Version?.ToString();
        trayMenu.Items.Add(new Forms.ToolStripMenuItem($"PasteWin {version}") { Enabled = false });
        trayMenu.Items.Add(new Forms.ToolStripSeparator());
        trayMenu.Items.Add("Pause for 15 minutes", null, (_, _) => PauseFor(panel, TimeSpan.FromMinutes(15)));
        trayMenu.Items.Add("Pause until resumed", null, (_, _) => PauseFor(panel, null));
        trayMenu.Items.Add("Resume capture", null, (_, _) => Resume(panel));
        resumeTimer.Tick += (_, _) => Resume(panel);
        trayMenu.Items.Add("Quit", null, (_, _) => Shutdown());
        using (var stream = GetResourceStream(new Uri("Assets/PasteWin.ico", UriKind.Relative)).Stream)
            trayIcon = new Icon(stream);
        tray = new WindowsTrayIcon(trayIcon, trayMenu,
            rackShortcut.IsRegistered ? "PasteWin (Ctrl+Win)" : "PasteWin: Ctrl+Win unavailable");
        bool ready = await panel.OpenLibrary();
        if (ready)
            ShowStartupNotification();
    }

    private void ShowStartupNotification()
    {
        const string title = "PasteWin is ready";
        var message = rackShortcut?.IsRegistered == true
            ? "Press Ctrl+Win to open your clipboard rack."
            : "Clipboard capture is active. Ctrl+Win is currently unavailable.";
        try
        {
            ToastNotificationManagerCompat.OnActivated += OnNotificationActivated;
            if (ToastNotificationManagerCompat.WasCurrentProcessToastActivated())
                return;

            var logo = new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "PasteWin-notification.png"));
            new ToastContentBuilder()
                .AddAppLogoOverride(logo, alternateText: "PasteWin")
                .AddText(title)
                .AddText(message)
                .Show(toast => toast.Tag = "startup");
        }
        catch (Exception exception) when (exception is COMException or InvalidOperationException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.WriteLine($"Windows could not send the PasteWin toast: {exception.Message}");
            tray?.ShowNotification(title, message);
        }
    }

    private void OnNotificationActivated(ToastNotificationActivatedEventArgsCompat args) =>
        Dispatcher.BeginInvoke(() => ShowPanel(PasteWin.App.MainWindow.GetForegroundWindow()));

    private void ShowPanel(nint previousWindow)
    {
        if (MainWindow is MainWindow rack)
            rack.ShowRack(previousWindow);
    }

    private void PauseFor(MainWindow panel, TimeSpan? duration)
    {
        resumeTimer.Stop();
        var until = duration is { } time ? DateTimeOffset.UtcNow + time : (DateTimeOffset?)null;
        panel.PauseCapture(until);
        if (tray is not null)
            tray.Text = until is { } end ? $"PasteWin paused until {end.ToLocalTime():t}" : "PasteWin paused until resumed";
        if (duration is { } interval)
        {
            resumeTimer.Interval = interval;
            resumeTimer.Start();
        }
    }

    private void Resume(MainWindow panel)
    {
        resumeTimer.Stop();
        panel.ResumeCapture();
        if (tray is not null)
            tray.Text = rackShortcut?.IsRegistered == true ? "PasteWin (Ctrl+Win)" : "PasteWin: Ctrl+Win unavailable";
    }

    private void OnConsoleCancel(object? sender, ConsoleCancelEventArgs e)
    {
        e.Cancel = true;
        Dispatcher.BeginInvoke(() =>
        {
            if (!Dispatcher.HasShutdownStarted)
                Shutdown();
        });
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Console.CancelKeyPress -= OnConsoleCancel;
        ToastNotificationManagerCompat.OnActivated -= OnNotificationActivated;
        rackShortcut?.Dispose();
        resumeTimer.Stop();
        tray?.Dispose();
        trayIcon?.Dispose();
        trayMenu?.Dispose();
        base.OnExit(e);
    }
}

