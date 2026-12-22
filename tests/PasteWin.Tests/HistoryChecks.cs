using PasteWin.Core;
using PasteWin.Storage;

internal static class HistoryChecks
{
    public static void Run()
    {
        var directory = Directory.CreateTempSubdirectory("PasteWin-tests-");
        try
        {
            var path = Path.Combine(directory.FullName, "history.db");
            var now = DateTimeOffset.UtcNow;
            var library = new HistoryLibrary(path, TimeProvider.System);
            var copy = new TextCopy("editor.exe", "sample 日本語 & clipboard", 1, now);
            Guid id;
            using (var pending = library.Prepare(copy))
                id = pending.Commit().ClipId;
            using (var pending = library.Prepare(copy with { Sequence = 2 }))
                Require(pending.Commit().RepeatCount == 2, "Re-copy increments repeat count.");
            using (library.Prepare(copy with { Text = "rolled back", Sequence = 3 })) { }

            library = new HistoryLibrary(path, TimeProvider.System);
            Require(library.Search("clip").Single().Id == id, "Prefix search after reopening.");
            Require(library.Search("本語", "editor.exe", now.AddSeconds(-1)).Single().Id == id,
                "CJK fragment, source and date filters.");
            Require(library.Search("&").Single().RepeatCount == 2, "Literal punctuation.");
            Require(library.Search("\" OR *").Count == 0, "FTS query syntax treated as text.");
            Require(library.Search("rolled back").Count == 0, "Uncommitted write rolled back.");
            Require(library.ReadText(id) == copy.Text, "Read full Unicode text.");
            Require(library.Edit(id, "Renamed", "replacement"), "Edit stored entry.");
            Require(library.Search("日本語").Count == 0 && library.Search("Renam").Single().Id == id,
                "Edit updates the index transactionally.");
            library.Delete(id);
            Require(library.ReadText(id) is null && library.Search("replacement").Count == 0,
                "Deletion removes the text and search results.");

            var html = "<b>styled</b>\0"u8.ToArray();
            var rtf = "{\\rtf1 styled}\0"u8.ToArray();
            var rich = copy with { Text = "styled", Html = html, Rtf = rtf };
            using (var pending = library.Prepare(rich))
                id = pending.Commit().ClipId;

            using (var pending = library.Prepare(rich with { Sequence = 4, Html = html.ToArray() }))
                Require(pending.Commit().RepeatCount == 2, "Equal rich representations coalesce.");
            using (var pending = library.Prepare(rich with { Sequence = 5, Html = "<i>styled</i>\0"u8.ToArray() }))
                Require(pending.Commit().ClipId != id, "Different formatting creates a separate clip.");

            library = new HistoryLibrary(path, TimeProvider.System);
            var content = library.ReadContent(id);
            Require(content is { Text: "styled", Html: not null, Rtf: not null } &&
                content.Html.SequenceEqual(html) && content.Rtf.SequenceEqual(rtf), "Rich formats survive reopen.");
            Require(library.Edit(id, "Rich title", null) && library.ReadContent(id)?.HasFormatting == true,
                "Renaming preserves formatting.");
            Require(!library.Edit(id, null, "converted"), "Rich edits require confirmed conversion.");
            Require(library.Edit(id, null, "converted", convertToPlainText: true) &&
                library.ReadContent(id) is { Text: "converted", HasFormatting: false },
                "Confirmed text edit removes formatting.");

            var image = new ClipboardImage([1, 2, 3], [4, 5], 640, 480);
            var imageCopy = copy with
            {
                Text = "",
                Source = "image-editor.exe",
                Image = image,
                Appearance = new SourceAppearance([6, 7], "#2255AA", "Image Editor"),
            };
            Guid imageId;
            using (var pending = library.Prepare(imageCopy))
                imageId = pending.Commit().ClipId;
            using (var pending = library.Prepare(imageCopy with { Sequence = 9, Image = image with { Png = [1, 2, 3] } }))
                Require(pending.Commit().RepeatCount == 2, "Identical image payloads coalesce.");
            library = new HistoryLibrary(path, TimeProvider.System);
            Require(library.Search("Image").Single(row => row.Id == imageId) is
                { IsImage: true, ImageSize: "640 × 480", DisplaySource: "Image Editor",
                  SourceColor: "#2255AA", SourceIcon: "Bgc=", Thumbnail: "BAU=" },
                "Image thumbnail and source appearance survive reopen.");
            Require(library.Search("Image", "Image Editor").Single().Id == imageId,
                "Filter supports the displayed app name.");
            Require(library.ReadContent(imageId)?.Png?.SequenceEqual(image.Png) == true &&
                library.ReadText(imageId) is null, "Image replay obtains the stored PNG.");
            Require(!library.Edit(imageId, null, "text") && library.Edit(imageId, "Landscape", null),
                "Image title can change without text conversion.");
            var inferred = imageCopy with { SourceIsInferred = true };
            using (var pending = library.Prepare(inferred))
                Require(pending.Commit().ClipId != imageId, "Inferred copy never coalesces with a confirmed source.");
            using (var pending = library.Prepare(inferred))
                Require(pending.Commit().RepeatCount == 1, "Inferred copies do not coalesce.");
            Require(library.Search("", "Image Editor").Count(row => row.DisplaySource == "Likely: Image Editor") == 2,
                "Inferred attribution remains visible after storage.");

            var file = Path.Combine(directory.FullName, "Local vacation photo.png");
            var fileCopy = copy with { Text = "", Source = "explorer.exe", Files = new FileReferences([file]) };
            Guid fileId;
            using (var pending = library.Prepare(fileCopy))
                fileId = pending.Commit().ClipId;
            using (var pending = library.Prepare(fileCopy with { Sequence = 10 }))
                Require(pending.Commit().RepeatCount == 2, "Repeating the same file list coalesces.");
            library = new HistoryLibrary(path, TimeProvider.System);
            Require(library.Search("vacation").Single() is
                { IsFileReference: true, Title: "Local vacation photo.png", Source: "explorer.exe" },
                "Search finds the local file by filename after reopening.");
            Require(library.ReadContent(fileId)?.Paths?.SequenceEqual([file]) == true &&
                library.ReadText(fileId) is null && !File.Exists(file),
                "A reference retains its path without reading or creating the original file.");
            Require(!library.Edit(fileId, null, "replacement") && library.Edit(fileId, "Photo", null),
                "Rename preserves the file reference.");
        }
        finally
        {
            directory.Delete(recursive: true);
        }

        Console.WriteLine("PASS: SQLite history, rollback, reopen, literal search, edit and deletion checks.");
    }

    private static void Require(bool condition, string scenario)
    {
        if (!condition)
            throw new InvalidOperationException(scenario);
    }
}
