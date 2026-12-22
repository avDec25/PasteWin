using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace PasteWin.App;

internal sealed class RackShortcut : IDisposable
{
    private const int KeyboardLowLevel = 13;
    private const int KeyDown = 0x100;
    private const int SystemKeyDown = 0x104;
    private const int Injected = 0x10;
    private const int ControlKeys = 0b0011;
    private const int WindowsKeys = 0b1100;
    private const int Shift = 0x10;
    private const int Alt = 0x12;
    private readonly HookCallback callback;
    private readonly Dispatcher dispatcher;
    private readonly Action<nint> showRack;
    private nint hook;
    private int held;
    private bool chord;
    private bool otherKeyPressed;
    private nint previousWindow;

    public RackShortcut(Dispatcher dispatcher, Action<nint> showRack)
    {
        this.dispatcher = dispatcher;
        this.showRack = showRack;
        callback = OnKey;
        hook = SetWindowsHookEx(KeyboardLowLevel, callback, GetModuleHandle(null), 0);
    }

    public bool IsRegistered => hook != 0;

    private nint OnKey(int code, nint message, nint data)
    {
        if (code == 0 && (Marshal.ReadInt32(data, 8) & Injected) == 0)
        {
            int key = Marshal.ReadInt32(data);
            bool down = message == KeyDown || message == SystemKeyDown;
            int modifier = key switch
            {
                0xA2 => 1, // Left Ctrl
                0xA3 => 2, // Right Ctrl
                0x5B => 4, // Left Win
                0x5C => 8, // Right Win
                _ => 0,
            };

            if (modifier == 0)
            {
                if (down && held != 0)
                    otherKeyPressed = true;
            }
            else if (down)
            {
                held |= modifier;
                if (!chord && (held & ControlKeys) != 0 && (held & WindowsKeys) != 0)
                {
                    previousWindow = MainWindow.GetForegroundWindow();
                    chord = true;
                }
                otherKeyPressed |= GetAsyncKeyState(Shift) < 0 || GetAsyncKeyState(Alt) < 0;
            }
            else
            {
                held &= ~modifier;
                if (held == 0)
                {
                    if (chord && !otherKeyPressed)
                    {
                        var origin = previousWindow;
                        dispatcher.BeginInvoke(DispatcherPriority.Input, () => showRack(origin));
                    }
                    chord = otherKeyPressed = false;
                }
            }
        }

        return CallNextHookEx(hook, code, message, data);
    }

    public void Dispose()
    {
        if (hook == 0)
            return;
        UnhookWindowsHookEx(hook);
        hook = 0;
    }

    private delegate nint HookCallback(int code, nint message, nint data);

    [DllImport("user32.dll", EntryPoint = "SetWindowsHookExW")]
    private static extern nint SetWindowsHookEx(int kind, HookCallback callback, nint module, uint threadId);

    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(nint hook);

    [DllImport("user32.dll")]
    private static extern nint CallNextHookEx(nint hook, int code, nint message, nint data);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandle(string? name);
}
