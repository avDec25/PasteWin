using System.Threading.Channels;
using System.Windows.Interop;
using PasteWin.Core;
using PasteWin.Windows;

namespace PasteWin.App;

internal sealed class ClipboardMonitor : IDisposable
{
    private readonly HwndSource window;
    private readonly TextCapture capture;
    private readonly Channel<(Guid Period, uint ForegroundProcess)> updates =
        Channel.CreateBounded<(Guid, uint)>(new BoundedChannelOptions(1)
    {
        FullMode = BoundedChannelFullMode.DropOldest,
        SingleReader = true,
        SingleWriter = true,
    });

    public ClipboardMonitor(TextCapture capture, Action changed, Action failed)
    {
        this.capture = capture;
        window = new HwndSource(new HwndSourceParameters("PasteWin clipboard") { ParentWindow = new nint(-3) });
        window.AddHook(OnMessage);
        var handle = window.Handle;
        if (!WindowsClipboard.AddClipboardFormatListener(handle))
        {
            window.Dispose();
            throw new InvalidOperationException("Could not register the clipboard listener.");
        }

        _ = Task.Run(async () =>
        {
            await foreach (var update in updates.Reader.ReadAllAsync())
            {
                try
                {
                    if (WindowsClipboard.Capture(capture, update.Period, update.ForegroundProcess) is not null)
                        changed();
                }
                catch (Exception error) when (error is InvalidOperationException or TypeInitializationException or
                    System.ComponentModel.Win32Exception or System.Runtime.InteropServices.COMException or
                    NotSupportedException or ArgumentException or System.IO.IOException)
                {
                    failed();
                }
            }
        });
    }

    public void Dispose()
    {
        capture.Pause();
        WindowsClipboard.RemoveClipboardFormatListener(window.Handle);
        updates.Writer.TryComplete();
        window.Dispose();
    }

    private nint OnMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == WindowsClipboard.UpdateMessage && capture.BeginUpdate() is { } period)
            updates.Writer.TryWrite((period, WindowsClipboard.ForegroundProcessId()));

        return 0;
    }
}
