using System.Text;

namespace PasteWin.Core;

public sealed class TextCapture(CapturePolicy policy, ITextCopyStore store, TimeProvider clock)
{
    private static readonly UnicodeEncoding ClipboardEncoding = new(false, false, true);

    private readonly object stateGate = new();
    private readonly object writeGate = new();
    private Guid? period = Guid.NewGuid();
    private DateTimeOffset? resumeAt;
    private uint lastAcceptedSequence;

    // Stamp notifications when they arrive so queued work keeps its original period.
    public Guid? BeginUpdate()
    {
        lock (stateGate)
        {
            if (resumeAt is { } until && clock.GetUtcNow() >= until)
                Resume();

            return period;
        }
    }

    public void Pause(DateTimeOffset? until = null)
    {
        lock (stateGate)
        {
            period = null;
            resumeAt = until;
        }
    }

    public void Resume()
    {
        lock (stateGate)
        {
            if (period is not null)
                return;

            period = Guid.NewGuid();
            resumeAt = null;
        }
    }

    public bool CanRead(Guid updatePeriod, ClipboardMetadata metadata)
    {
        lock (stateGate)
            return period == updatePeriod && policy.AllowsText(metadata);
    }

    // Call after releasing the clipboard, with the sequence observed after reading.
    // Each non-null result represents one committed copy, including a coalesced copy.
    public AcceptedTextCopy? Accept(Guid updatePeriod, ClipboardMetadata metadata,
        ReadOnlySpan<byte> unicodeText, uint finalSequence, byte[]? html = null, byte[]? rtf = null,
        ClipboardImage? image = null, SourceAppearance? appearance = null, FileReferences? files = null)
    {
        if (unicodeText.Length > CapturePolicy.MaxTextBytes || !CanRead(updatePeriod, metadata))
            return null;

        if (image is not null && (image.Width <= 0 || image.Height <= 0 ||
            (long)image.Width * image.Height > ClipboardImage.MaxPixels ||
            image.Png.Length is 0 or > ClipboardImage.MaxEncodedBytes))
            return null;

        if (files is not null && (files.Paths.Length is 0 or > FileReferences.MaxPaths ||
            files.Paths.Sum(path => (long)Encoding.Unicode.GetByteCount(path) + 2) + 2 > FileReferences.MaxEncodedBytes))
            return null;

        bool isText = image is null && files is null;
        var text = isText ? DecodeText(unicodeText) : "";
        if (text is null)
            return null;

        if (html is not null && !CapturePolicy.IsBoundedRichFormat(html))
            html = null;
        if (rtf is not null && !CapturePolicy.IsBoundedRichFormat(rtf))
            rtf = null;

        lock (writeGate)
        {
            lock (stateGate)
            {
                if (period != updatePeriod ||
                    (finalSequence != 0 && finalSequence == lastAcceptedSequence))
                    return null;
            }

            var source = string.IsNullOrEmpty(metadata.Source) ? null : metadata.Source;
            using var pending = store.Prepare(new TextCopy(source, text, finalSequence, clock.GetUtcNow(),
                isText ? html : null, isText ? rtf : null, image, appearance, metadata.SourceIsInferred, files));
            lock (stateGate)
            {
                if (period != updatePeriod)
                    return null;

                var accepted = pending.Commit();
                lastAcceptedSequence = finalSequence;
                return accepted;
            }
        }
    }

    private static string? DecodeText(ReadOnlySpan<byte> bytes)
    {
        // Read aligned UTF-16 code units up to the required first terminator.
        for (var offset = 0; offset + 1 < bytes.Length; offset += 2)
        {
            if (bytes[offset] != 0 || bytes[offset + 1] != 0)
                continue;

            try
            {
                return ClipboardEncoding.GetString(bytes[..offset]);
            }
            catch (DecoderFallbackException)
            {
                return null;
            }
        }

        return null;
    }
}
