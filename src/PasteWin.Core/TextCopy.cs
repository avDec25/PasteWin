namespace PasteWin.Core;

public sealed record ClipboardImage(byte[] Png, byte[] Thumbnail, int Width, int Height)
{
    public const int MaxEncodedBytes = 25 * 1024 * 1024;
    public const int MaxPixels = 20_000_000;
}

public sealed record SourceAppearance(byte[] Icon, string Color, string? DisplayName = null);

public sealed record FileReferences(string[] Paths)
{
    public const int MaxPaths = 100;
    public const int MaxEncodedBytes = 256 * 1024;
}

public sealed record TextCopy(string? Source, string Text, uint Sequence, DateTimeOffset CopiedAt,
    byte[]? Html = null, byte[]? Rtf = null, ClipboardImage? Image = null, SourceAppearance? Appearance = null,
    bool SourceIsInferred = false, FileReferences? Files = null)
{
    public bool CanCoalesceWith(TextCopy previous) =>
        !SourceIsInferred && !previous.SourceIsInferred && !string.IsNullOrEmpty(Source) &&
        string.Equals(Source, previous.Source, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(Text, previous.Text, StringComparison.Ordinal) &&
        SameFormat(Html, previous.Html) && SameFormat(Rtf, previous.Rtf) &&
        SameFormat(Image?.Png, previous.Image?.Png) &&
        (Files is null ? previous.Files is null :
            previous.Files is { } files && Files.Paths.AsSpan().SequenceEqual(files.Paths));

    private static bool SameFormat(byte[]? left, byte[]? right) =>
        left is null ? right is null : right is not null && left.AsSpan().SequenceEqual(right);
}

public interface ITextCopyStore
{
    // Prepare stages an uncommitted write. Disposal rolls it back unless Commit succeeded.
    IPendingTextCopy Prepare(TextCopy copy);
}

public interface IPendingTextCopy : IDisposable
{
    AcceptedTextCopy Commit();
}

public sealed record AcceptedTextCopy(Guid ClipId, int RepeatCount, TextCopy Copy);
