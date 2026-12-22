using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using PasteWin.Core;

namespace PasteWin.Windows;

internal static class WindowsFileDrop
{
    private const int DropFilesHeaderSize = 20;
    private const uint InvalidAttributes = uint.MaxValue;
    private const uint DirectoryAttribute = 0x10;
    private const uint UnsafeAttributes = 0x400 | 0x1000 | 0x40000 | 0x400000;

    public static string[]? Read(nint dropHandle)
    {
        if (dropHandle == 0)
            return null;

        uint count = DragQueryFile(dropHandle, uint.MaxValue, null, 0);
        if (count is 0 or > FileReferences.MaxPaths)
            return null;

        var paths = new string[count];
        long bytes = 2;
        for (uint index = 0; index < count; index++)
        {
            uint length = DragQueryFile(dropHandle, index, null, 0);
            bytes += ((long)length + 1) * sizeof(char);
            if (length == 0 || bytes > FileReferences.MaxEncodedBytes)
                return null;

            var buffer = new StringBuilder((int)length + 1);
            if (DragQueryFile(dropHandle, index, buffer, (uint)buffer.Capacity) != length)
                return null;

            paths[index] = buffer.ToString();
        }
        return paths;
    }

    public static string[] LocalPaths(IEnumerable<string> paths) =>
        paths.Select(NormalizeLocalPath).OfType<string>().Distinct(StringComparer.Ordinal).ToArray();

    public static string? NormalizeLocalPath(string path)
    {
        // Accept only drive-rooted Win32 paths. Avoid UNC, device and alternate stream syntax.
        if (path.Length < 4 || !char.IsAsciiLetter(path[0]) || path[1] != ':' ||
            path[2] != '\\' || path.AsSpan(2).IndexOf(':') >= 0 || path.Any(char.IsControl))
            return null;

        try
        {
            var normalized = Path.GetFullPath(path);
            return normalized.Length > 3 && GetDriveType(normalized[..3]) == 3 ? normalized : null;
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    // Validate each path component before looking up anything below it. A reparse
    // point or recall attribute may redirect an ostensibly local path elsewhere.
    public static bool IsAvailable(string path)
    {
        var current = path[..3];
        var parts = path[3..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < parts.Length; i++)
        {
            current = Path.Combine(current, parts[i]);
            uint attributes = GetFileAttributes(current);
            if (attributes == InvalidAttributes || (attributes & UnsafeAttributes) != 0 ||
                (i < parts.Length - 1 && (attributes & DirectoryAttribute) == 0))
                return false;
        }
        return true;
    }

    public static FileStream? OpenLocalPreview(string path)
    {
        var local = NormalizeLocalPath(path);
        if (local is null || !IsAvailable(local))
            return null;

        const uint read = 0x80000000;
        const uint shareReadDelete = 5;
        const uint openExisting = 3;
        const uint noRecallOrReparse = 0x00300000;
        var handle = CreateFile(local, read, shareReadDelete, 0, openExisting, noRecallOrReparse, 0);
        if (handle.IsInvalid)
        {
            handle.Dispose();
            return null;
        }

        try
        {
            var resolved = new StringBuilder(32768);
            uint length = GetFinalPathNameByHandle(handle, resolved, (uint)resolved.Capacity, 0);
            if (length == 0 || length >= resolved.Capacity ||
                !string.Equals(resolved.ToString(), @"\\?\" + local, StringComparison.OrdinalIgnoreCase) ||
                !GetFileInformationByHandleEx(handle, 0, out var info, (uint)Marshal.SizeOf<FileBasicInfo>()) ||
                (info.Attributes & (UnsafeAttributes | DirectoryAttribute)) != 0)
            {
                handle.Dispose();
                return null;
            }

            return new FileStream(handle, FileAccess.Read);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    public static byte[]? Encode(IReadOnlyList<string> paths)
    {
        if (paths.Count is 0 or > FileReferences.MaxPaths ||
            paths.Sum(path => (long)Encoding.Unicode.GetByteCount(path) + 2) + 2 > FileReferences.MaxEncodedBytes)
            return null;

        var list = Encoding.Unicode.GetBytes(string.Join('\0', paths) + "\0\0");
        var result = new byte[DropFilesHeaderSize + list.Length];
        BinaryPrimitives.WriteInt32LittleEndian(result, DropFilesHeaderSize);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(16), 1); // Unicode list.
        list.CopyTo(result, DropFilesHeaderSize);
        return result;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint DragQueryFile(nint drop, uint index, StringBuilder? path, uint length);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern uint GetDriveType(string root);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern uint GetFileAttributes(string path);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFile(string path, uint access, uint share, nint security,
        uint disposition, uint flags, nint template);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern uint GetFinalPathNameByHandle(SafeFileHandle file, StringBuilder path, uint length, uint flags);
    [DllImport("kernel32.dll")]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int infoClass, out FileBasicInfo info, uint size);

    [StructLayout(LayoutKind.Sequential)]
    private struct FileBasicInfo
    {
        public long CreationTime;
        public long LastAccessTime;
        public long LastWriteTime;
        public long ChangeTime;
        public uint Attributes;
    }
}
