using System.Drawing;
using System.Windows;
using Forms = System.Windows.Forms;

namespace PasteWin.App;

public partial class App : System.Windows.Application
{
    private Forms.NotifyIcon? tray;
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
        trayMenu.Items.Add("Pause for 15 minutes", null, (_, _) => PauseFor(panel, TimeSpan.FromMinutes(15)));
        trayMenu.Items.Add("Pause until resumed", null, (_, _) => PauseFor(panel, null));
        trayMenu.Items.Add("Resume capture", null, (_, _) => Resume(panel));
        resumeTimer.Tick += (_, _) => Resume(panel);
        trayMenu.Items.Add("Quit", null, (_, _) => Shutdown());
        using (var stream = GetResourceStream(new Uri("Assets/PasteWin.ico", UriKind.Relative)).Stream)
            trayIcon = new Icon(stream);
        tray = new Forms.NotifyIcon
        {
            Icon = trayIcon,
            Text = rackShortcut.IsRegistered ? "PasteWin (Ctrl+Win)" : "PasteWin: Ctrl+Win unavailable",
            ContextMenuStrip = trayMenu,
            Visible = true,
        };
        await panel.OpenLibrary();
    }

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
        rackShortcut?.Dispose();
        resumeTimer.Stop();
        tray?.Dispose();
        trayIcon?.Dispose();
        trayMenu?.Dispose();
        base.OnExit(e);
    }
}

