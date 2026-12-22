using System.Diagnostics;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using PasteWin.Core;

namespace PasteWin.Windows;

public static class WindowsClipboard
{
    private const uint UnicodeText = 13;
    private const uint Bitmap = 2;
    private const uint FileDrop = 15;
    private const uint Dib = 8;
    private const uint DibV5 = 17;
    private static readonly UnicodeEncoding TextEncoding = new(false, false, true);
    private static readonly uint Exclude = Register("ExcludeClipboardContentFromMonitorProcessing");
    private static readonly uint History = Register("CanIncludeInClipboardHistory");
    private static readonly uint DropEffect = Register("Preferred DropEffect");
    private static readonly uint AppWrite = Register("PasteWin.WriteId");
    private static readonly uint Html = Register("HTML Format");
    private static readonly uint Rtf = Register("Rich Text Format");
    private static readonly uint Png = Register("PNG");
    private static readonly uint MimePng = Register("image/png");

    public const int UpdateMessage = 0x031D;

    public static uint ForegroundProcessId()
    {
        GetWindowThreadProcessId(GetForegroundWindow(), out var pid);
        return pid == Environment.ProcessId ? 0 : pid;
    }

    public static AcceptedTextCopy? Capture(TextCapture capture, Guid period, uint foregroundProcess = 0)
    {
        if (!OpenWithRetry(0))
            return null;

        ClipboardMetadata metadata;
        byte[]? text = null;
        byte[]? html = null;
        byte[]? rtf = null;
        byte[]? png = null;
        byte[]? dib = null;
        string[]? droppedPaths = null;
        bool isFileDrop;
        uint processId;
        uint sequence;
        try
        {
            GetWindowThreadProcessId(GetClipboardOwner(), out processId);
            bool inferred = processId == 0 && foregroundProcess != 0 && foregroundProcess == ForegroundProcessId();
            if (inferred)
                processId = foregroundProcess;

            metadata = new ClipboardMetadata(ReadSource(processId), IsClipboardFormatAvailable(AppWrite),
                IsClipboardFormatAvailable(Exclude), HistoryFlag: ReadFlag(History),
                PreferredDropEffect: ReadFlag(DropEffect), SourceIsInferred: inferred);
            if (!capture.CanRead(period, metadata))
                return null;

            isFileDrop = IsClipboardFormatAvailable(FileDrop);
            if (isFileDrop)
            {
                var handle = GetClipboardData(FileDrop);
                if (handle != 0 && GlobalSize(handle) is >= 20 and <= FileReferences.MaxEncodedBytes + 20)
                    droppedPaths = WindowsFileDrop.Read(handle);
            }
            else
            {
                png = ReadAvailable(Png, ClipboardImage.MaxEncodedBytes) ??
                      ReadAvailable(MimePng, ClipboardImage.MaxEncodedBytes);
                const int maxDibBytes = ClipboardImage.MaxPixels * 4 + 4096;
                dib = ReadAvailable(DibV5, maxDibBytes);
                if (dib is null || !ClipboardImageCodec.SupportsDib(dib))
                    dib = ReadAvailable(Dib, maxDibBytes);
                if (png is null && (dib is null || !ClipboardImageCodec.SupportsDib(dib)) &&
                    IsClipboardFormatAvailable(Bitmap))
                    dib = ReadBitmapAsDib();
                text = ReadAvailable(UnicodeText, CapturePolicy.MaxTextBytes);
                html = text is null ? null : ReadRichFormat(Html);
                rtf = text is null ? null : ReadRichFormat(Rtf);
            }
            sequence = GetClipboardSequenceNumber();
        }
        finally
        {
            CloseClipboard();
        }

        if (!capture.CanRead(period, metadata))
            return null;

        var localPaths = droppedPaths is null ? [] : WindowsFileDrop.LocalPaths(droppedPaths);
        if (isFileDrop && localPaths.Length == 0)
            return null;

        var files = localPaths.Length == 0 ? null : new FileReferences(localPaths);
        var image = isFileDrop ? null : ClipboardImageCodec.Normalize(png, dib);
        if (files is null && image is null && text is null)
            return null;

        var appearance = metadata.Source is null ? null : ApplicationIcons.Read(processId);
        return capture.Accept(period, metadata, text, sequence, html, rtf, image, appearance, files);
    }

    private static byte[]? ReadRichFormat(uint format)
    {
        if (!IsClipboardFormatAvailable(format))
            return null;

        var bytes = ReadBytes(format, CapturePolicy.MaxTextBytes);
        if (bytes is null)
            return null;

        var terminator = Array.IndexOf(bytes, (byte)0);
        return terminator > 0 ? bytes[..(terminator + 1)] : null;
    }

    public static ClipboardWriteResult WriteText(nint window, string text, byte[]? html = null, byte[]? rtf = null)
    {
        if (window == 0 || text.Length >= CapturePolicy.MaxTextBytes / 2 || text.Contains('\0') ||
            (html is not null && !CapturePolicy.IsBoundedRichFormat(html)) ||
            (rtf is not null && !CapturePolicy.IsBoundedRichFormat(rtf)))
            return ClipboardWriteResult.InvalidText;

        byte[] bytes;
        try
        {
            bytes = TextEncoding.GetBytes(text + '\0');
        }
        catch (EncoderFallbackException)
        {
            return ClipboardWriteResult.InvalidText;
        }

        var formats = new List<(uint Format, byte[] Content)>(3);
        if (html is not null)
            formats.Add((Html, html));
        if (rtf is not null)
            formats.Add((Rtf, rtf));
        formats.Add((UnicodeText, bytes));
        return Publish(window, formats);
    }

    public static ClipboardWriteResult WriteImage(nint window, byte[] png)
    {
        var image = ClipboardImageCodec.DecodePng(png);
        return window == 0 || image is null ? ClipboardWriteResult.Failed :
            Publish(window, [(Png, png), (Dib, ClipboardImageCodec.EncodeDib(image))]);
    }

    public static ClipboardWriteResult WriteFiles(nint window, IReadOnlyList<string> paths)
    {
        if (window == 0)
            return ClipboardWriteResult.Failed;

        var local = WindowsFileDrop.LocalPaths(paths);
        if (local.Length != paths.Count || local.Any(path => !WindowsFileDrop.IsAvailable(path)))
            return ClipboardWriteResult.UnavailableFiles;

        var payload = WindowsFileDrop.Encode(local);
        return payload is null ? ClipboardWriteResult.UnavailableFiles :
            Publish(window, [(DropEffect, [1, 0, 0, 0]), (FileDrop, payload)]);
    }

    private static ClipboardWriteResult Publish(nint window, List<(uint Format, byte[] Content)> formats)
    {
        formats.Insert(0, (AppWrite, Guid.NewGuid().ToByteArray()));
        formats.Insert(0, (Exclude, [1]));
        var payloads = new List<(uint Format, ClipboardMemory Data)>(formats.Count);
        try
        {
            foreach (var format in formats)
            {
                var data = new ClipboardMemory(format.Content);
                payloads.Add((format.Format, data));
                if (!data.IsValid)
                    return ClipboardWriteResult.Failed;
            }
            if (!OpenWithRetry(window))
                return ClipboardWriteResult.Busy;

            try
            {
                if (!EmptyClipboard())
                    return ClipboardWriteResult.Failed;
                foreach (var payload in payloads)
                {
                    if (payload.Data.Publish(payload.Format))
                        continue;

                    EmptyClipboard();
                    return ClipboardWriteResult.Failed;
                }
                return ClipboardWriteResult.Copied;
            }
            finally
            {
                CloseClipboard();
            }
        }
        finally
        {
            foreach (var payload in payloads)
                payload.Data.Dispose();
        }
    }

    private static string? ReadSource(uint processId)
    {
        if (processId == 0)
            return null;

        try
        {
            using var process = Process.GetProcessById((int)processId);
            return process.ProcessName + ".exe";
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    private static ReadOnlyMemory<byte>? ReadFlag(uint format)
    {
        if (!IsClipboardFormatAvailable(format))
            return null;

        return ReadBytes(format, sizeof(uint)) ?? [];
    }

    private static byte[]? ReadAvailable(uint format, int limit) =>
        IsClipboardFormatAvailable(format) ? ReadBytes(format, limit) : null;

    private static byte[]? ReadBitmapAsDib() => CopyBitmapAsDib(GetClipboardData(Bitmap));

    private static byte[]? CopyBitmapAsDib(nint handle)
    {
        if (handle == 0 || GetObject(handle, Marshal.SizeOf<NativeBitmap>(), out var bitmap) == 0 ||
            bitmap.Width <= 0 || bitmap.Height <= 0 || (long)bitmap.Width * bitmap.Height > ClipboardImage.MaxPixels)
            return null;

        var context = CreateCompatibleDC(0);
        if (context == 0)
            return null;

        try
        {
            const int headerLength = 40;
            int stride = (bitmap.Width * 3 + 3) & ~3;
            var header = new byte[headerLength];
            BinaryPrimitives.WriteInt32LittleEndian(header, headerLength);
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4), bitmap.Width);
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(8), -bitmap.Height);
            BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(12), 1);
            BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(14), 24);
            var result = new byte[headerLength + stride * bitmap.Height];
            var pinned = GCHandle.Alloc(result, GCHandleType.Pinned);
            try
            {
                var pixels = pinned.AddrOfPinnedObject() + headerLength;
                if (GetDIBits(context, handle, 0, (uint)bitmap.Height, pixels, header, 0) != bitmap.Height)
                    return null;

                header.CopyTo(result, 0);
                return result;
            }
            finally
            {
                pinned.Free();
            }
        }
        finally
        {
            DeleteDC(context);
        }
    }

    private static byte[]? ReadBytes(uint format, int maximum)
    {
        var memory = GetClipboardData(format);
        if (memory == 0)
            return null;

        var size = GlobalSize(memory);
        if (size == 0 || size > (nuint)maximum)
            return null;

        var address = GlobalLock(memory);
        if (address == 0)
            return null;

        try
        {
            var bytes = new byte[(int)size];
            Marshal.Copy(address, bytes, 0, bytes.Length);
            return bytes;
        }
        finally
        {
            GlobalUnlock(memory);
        }
    }

    private static bool OpenWithRetry(nint window)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            if (OpenClipboard(window))
                return true;
            if (attempt < 4)
                Thread.Sleep(15);
        }
        return false;
    }

    private static uint Register(string name)
    {
        var format = RegisterClipboardFormat(name);
        return format != 0 ? format : throw new InvalidOperationException("Could not register clipboard formats.");
    }

    private sealed class ClipboardMemory : IDisposable
    {
        private nint handle;
        public bool IsValid => handle != 0;

        public ClipboardMemory(byte[] bytes)
        {
            handle = GlobalAlloc(2, (nuint)bytes.Length);
            if (handle == 0)
                return;

            var address = GlobalLock(handle);
            if (address == 0)
            {
                Dispose();
                return;
            }

            try
            {
                Marshal.Copy(bytes, 0, address, bytes.Length);
            }
            finally
            {
                GlobalUnlock(handle);
            }
        }

        public bool Publish(uint format)
        {
            if (SetClipboardData(format, handle) == 0)
                return false;

            handle = 0;
            return true;
        }

        public void Dispose()
        {
            if (handle != 0)
            {
                GlobalFree(handle);
                handle = 0;
            }
        }
    }

    [DllImport("user32.dll")] public static extern bool AddClipboardFormatListener(nint window);
    [DllImport("user32.dll")] public static extern bool RemoveClipboardFormatListener(nint window);
    [DllImport("user32.dll")] private static extern bool OpenClipboard(nint window);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] private static extern bool EmptyClipboard();
    [DllImport("user32.dll")] private static extern nint GetClipboardData(uint format);
    [DllImport("user32.dll")] private static extern nint SetClipboardData(uint format, nint handle);
    [DllImport("user32.dll")] private static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] private static extern nint GetClipboardOwner();
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormat(string name);
    [DllImport("kernel32.dll")] private static extern nint GlobalAlloc(uint flags, nuint bytes);
    [DllImport("kernel32.dll")] private static extern nint GlobalFree(nint handle);
    [DllImport("kernel32.dll")] private static extern nuint GlobalSize(nint handle);
    [DllImport("kernel32.dll")] private static extern nint GlobalLock(nint handle);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(nint handle);
    [DllImport("gdi32.dll", EntryPoint = "GetObjectW")] private static extern int GetObject(nint handle, int size, out NativeBitmap bitmap);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint context);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint context);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(nint context, nint bitmap, uint start, uint lines,
        nint bits, [In, Out] byte[] header, uint colorUsage);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeBitmap
    {
        public int Type;
        public int Width;
        public int Height;
        public int WidthBytes;
        public ushort Planes;
        public ushort BitsPixel;
        public nint Bits;
    }
}

public enum ClipboardWriteResult
{
    Copied,
    Busy,
    InvalidText,
    UnavailableFiles,
    Failed,
}
