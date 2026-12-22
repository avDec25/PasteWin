using System.Drawing;
using System.Runtime.InteropServices;
using Forms = System.Windows.Forms;

namespace PasteWin.App;

internal sealed class WindowsTrayIcon : Forms.NativeWindow, IDisposable
{
    private const uint Add = 0;
    private const uint Modify = 1;
    private const uint Delete = 2;
    private const uint SetVersion = 4;
    private const uint MessageFlag = 0x01;
    private const uint IconFlag = 0x02;
    private const uint TooltipFlag = 0x04;
    private const uint NotificationFlag = 0x10;
    private const uint ShowTooltipFlag = 0x80;
    private const uint UserNotificationIcon = 0x04;
    private const uint RespectQuietTime = 0x80;
    private const int TrayCallback = 0x8001;
    private const int ContextMenuMessage = 0x007B;

    private readonly int taskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private readonly Icon icon;
    private readonly Forms.ContextMenuStrip menu;
    private string tooltip;

    public WindowsTrayIcon(Icon icon, Forms.ContextMenuStrip menu, string tooltip)
    {
        this.icon = icon;
        this.menu = menu;
        this.tooltip = tooltip;
        CreateHandle(new Forms.CreateParams());
        RegisterIcon();
    }

    public string Text
    {
        set
        {
            tooltip = value;
            var data = CreateData(TooltipFlag | ShowTooltipFlag);
            ShellNotifyIcon(Modify, ref data);
        }
    }

    public void ShowNotification(string title, string message)
    {
        var data = CreateData(NotificationFlag);
        data.InfoTitle = title;
        data.Info = message;
        data.InfoFlags = UserNotificationIcon | RespectQuietTime;
        data.BalloonIcon = icon.Handle;
        ShellNotifyIcon(Modify, ref data);
    }

    protected override void WndProc(ref Forms.Message message)
    {
        if (taskbarCreated != 0 && message.Msg == taskbarCreated)
            RegisterIcon();
        else if (message.Msg == TrayCallback && (message.LParam.ToInt64() & 0xFFFF) == ContextMenuMessage)
        {
            SetForegroundWindow(Handle);
            var position = message.WParam.ToInt64();
            menu.Show(new Point(unchecked((short)position), unchecked((short)(position >> 16))));
        }

        base.WndProc(ref message);
    }

    private void RegisterIcon()
    {
        var data = CreateData(MessageFlag | IconFlag | TooltipFlag | ShowTooltipFlag);
        data.CallbackMessage = TrayCallback;
        data.Icon = icon.Handle;
        if (ShellNotifyIcon(Add, ref data))
        {
            data.TimeoutOrVersion = 4;
            ShellNotifyIcon(SetVersion, ref data);
        }
    }

    private NotifyIconData CreateData(uint flags) => new()
    {
        Size = (uint)Marshal.SizeOf<NotifyIconData>(),
        Window = Handle,
        Flags = flags,
        Tip = tooltip,
        Info = "",
        InfoTitle = "",
    };

    public void Dispose()
    {
        if (Handle == 0)
            return;
        var data = CreateData(0);
        ShellNotifyIcon(Delete, ref data);
        DestroyHandle();
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint Size;
        public nint Window;
        public uint Id;
        public uint Flags;
        public uint CallbackMessage;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State;
        public uint StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint TimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public uint InfoFlags;
        public Guid ItemGuid;
        public nint BalloonIcon;
    }

    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShellNotifyIcon(uint message, ref NotifyIconData data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegisterWindowMessage(string message);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint window);
}
