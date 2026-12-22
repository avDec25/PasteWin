using PasteWin.Core;
using PasteWin.Storage;

internal static class PinboardChecks
{
    public static void Run()
    {
        var directory = Directory.CreateTempSubdirectory("PasteWin-pinboards-");
        try
        {
            var path = Path.Combine(directory.FullName, "history.db");
            var clock = new TestClock();
            var library = new HistoryLibrary(path, clock, byteBudget: 12);
            var one = library.SaveBoard(null, "Work", "Blue")!.Value;
            var two = library.SaveBoard(null, "Personal", "Green")!.Value;
            Require(library.SaveBoard(null, "WORK", "Gray") is null, "Duplicate board name");
            Require(library.MoveBoard(two, -1) && library.ListBoards()[0].Id == two, "Board reorder");
            Require(library.SaveBoard(two, "Notes", "Purple") == two &&
                library.ListBoards()[0] is { Name: "Notes", Color: "Purple" }, "Board metadata persisted");

            var pinned = Add(library, clock, "pinned clips");
            Require(library.Pin(one, [pinned]) == 1, "Pin a clip");
            Require(library.Search("pinned").Single() is { BoardId: not null, InHistory: true }, "History context");

            try
            {
                Add(library, clock, "x");
                throw new Exception("Expected capture to be rejected when pins fill the budget.");
            }
            catch (InvalidOperationException)
            {
                Require(library.ReadText(pinned) == "pinned clips", "Budget rejection preserves pinned data");
            }

            clock.Advance(TimeSpan.FromDays(31));
            library = new HistoryLibrary(path, clock, byteBudget: 12);
            Require(library.Search("").Count == 0, "Pinned history occurrence expires");
            Require(library.Search("pinned", boardId: one).Single() is { InHistory: false },
                "Expired occurrence survives on its pinboard");
            Require(library.Pin(two, [pinned]) == 1 && library.Search("", boardId: one).Count == 0,
                "Moving the clip keeps only one board membership");
            library.Delete(null);
            Require(library.Search("pinned", boardId: two).Single().Id == pinned, "Erase history preserves board content");
            library.DeleteBoard(two);
            Require(library.ListBoards().All(board => board.Id != two) && library.ReadText(pinned) is null,
                "Deleting a pinboard removes the board and its exclusive clips");

            var remaining = Add(library, clock, "remaining");
            library.Pin(one, [remaining]);
            library.Unpin(one, [remaining]);
            Require(library.Search("", boardId: one).Count == 0 && library.ReadText(remaining) == "remaining",
                "Unpin preserves history");
            library.Pin(one, [remaining]);
            var unpinned = Add(library, clock, "bye");
            library.Delete(null);
            Require(library.Search("").Count == 0 && library.ReadText(unpinned) is null &&
                library.Search("", boardId: one).Single() is { InHistory: false, Title: "remaining" },
                "Erase history removes only clips without a pin");

            var historyClip = Add(library, clock, "ok");
            library.Pin(one, [historyClip]);
            library.DeleteBoard(one);
            Require(library.ListBoards().Count == 0 &&
                library.Search("ok").Single() is { BoardId: null, InHistory: true },
                "Deleting a pinboard preserves clips with a history entry");
        }
        finally
        {
            directory.Delete(recursive: true);
        }

        Console.WriteLine("PASS: pinboard membership, context, ordering, expiry, history erasure and budget checks.");
    }

    private static Guid Add(HistoryLibrary library, TestClock clock, string text)
    {
        using var pending = library.Prepare(new TextCopy("editor.exe", text, 1, clock.GetUtcNow()));
        return pending.Commit().ClipId;
    }

    private static void Require(bool condition, string scenario)
    {
        if (!condition)
            throw new InvalidOperationException(scenario);
    }

    private sealed class TestClock : TimeProvider
    {
        private DateTimeOffset now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(TimeSpan elapsed) => now += elapsed;
    }
}
