using System.Buffers.Binary;

namespace PasteWin.Core;

public sealed class CapturePolicy(bool skipUnknownSources, IEnumerable<string> excludedSources)
{
    public const int MaxTextBytes = 1024 * 1024;
    private const uint DropEffectMove = 2;

    private readonly HashSet<string> exclusions = new(excludedSources, StringComparer.OrdinalIgnoreCase);

    public static bool IsBoundedRichFormat(byte[] bytes) =>
        bytes.Length is > 1 and <= MaxTextBytes &&
        bytes[^1] == 0 && Array.IndexOf(bytes, (byte)0) == bytes.Length - 1;

    public bool AllowsText(ClipboardMetadata metadata)
    {
        if (metadata.IsAppWrite || metadata.ExcludesMonitoring || metadata.IsTransient)
            return false;

        if (skipUnknownSources && (metadata.SourceIsInferred || string.IsNullOrEmpty(metadata.Source)))
            return false;

        if (metadata.Source is { Length: > 0 } source && exclusions.Contains(source))
        {
            return false;
        }

        if (metadata.HistoryFlag is { } history &&
            (history.Length != sizeof(uint) || BinaryPrimitives.ReadUInt32LittleEndian(history.Span) == 0))
            return false;

        return metadata.PreferredDropEffect is not { } effect ||
            (effect.Length == sizeof(uint) &&
             (BinaryPrimitives.ReadUInt32LittleEndian(effect.Span) & DropEffectMove) == 0);
    }
}

// A null flag denotes absence. An empty flag denotes a present but unreadable value.
public sealed record ClipboardMetadata(
    string? Source,
    bool IsAppWrite = false,
    bool ExcludesMonitoring = false,
    bool IsTransient = false,
    ReadOnlyMemory<byte>? HistoryFlag = null,
    ReadOnlyMemory<byte>? PreferredDropEffect = null,
    bool SourceIsInferred = false);
