using System.Text;
using PasteWin.Core;

internal static class CaptureChecks
{
    public static void Run()
    {
        var policy = new CapturePolicy(true, ["excluded.exe"]);
        var allowed = new ClipboardMetadata("editor.exe");
        var text = Encoding.Unicode.GetBytes("日本語\0");

        Require(policy.AllowsText(allowed), "Known source");
        Require(!policy.AllowsText(new ClipboardMetadata(null)), "Unknown source excluded");
        Require(!policy.AllowsText(allowed with { SourceIsInferred = true }), "Inferred source remains unknown for privacy.");
        Require(new CapturePolicy(false, []).AllowsText(new ClipboardMetadata(null)), "Unknown source allowed");
        Require(!policy.AllowsText(allowed with { Source = "EXCLUDED.EXE" }), "Excluded source");
        Require(!policy.AllowsText(allowed with { IsAppWrite = true }), "App write");
        Require(!policy.AllowsText(allowed with { ExcludesMonitoring = true }), "Exclude from monitoring");
        Require(!policy.AllowsText(allowed with { IsTransient = true }), "Transient content");
        Require(!policy.AllowsText(allowed with { HistoryFlag = new byte[4] }), "History opt-out");
        Require(!policy.AllowsText(allowed with { HistoryFlag = ReadOnlyMemory<byte>.Empty }), "Unreadable flag");
        Require(!policy.AllowsText(allowed with { HistoryFlag = new byte[] { 1 } }), "Malformed history flag");
        Require(policy.AllowsText(allowed with { HistoryFlag = new byte[] { 1, 0, 0, 0 } }), "History opt-in");
        Require(!policy.AllowsText(allowed with { PreferredDropEffect = new byte[] { 3, 0, 0, 0 } }), "Cut");

        var clock = new TestClock();
        var store = new TestStore();
        var capture = new TextCapture(policy, store, clock);
        var initial = capture.BeginUpdate()!.Value;
        Require(capture.Accept(initial, allowed, new byte[CapturePolicy.MaxTextBytes + 2], 1) is null,
            "Oversized text");
        Require(capture.Accept(initial, allowed, text.AsSpan(0, text.Length - 2), 1) is null,
            "Missing terminator");
        Require(capture.Accept(initial, allowed, [0, 0xD8, 0, 0], 1) is null, "Malformed Unicode");
        Require(capture.Accept(initial, allowed with { IsAppWrite = true }, text, 1) is null,
            "Suppressed copy never stored");
        Require(store.Prepared == 0, "Rejected text never reaches the store");

        var first = capture.Accept(initial, allowed, text, 1);
        var second = capture.Accept(initial, allowed, text, 2);
        Require(first is { RepeatCount: 1 } && first.Copy.Text == "日本語", "First committed copy");
        Require(second is { RepeatCount: 2 } && second.ClipId == first!.ClipId, "Intentional repeat");
        Require(capture.Accept(initial, allowed, text, 2) is null, "Duplicate notification");
        var otherSource = capture.Accept(initial, allowed with { Source = "other.exe" }, text, 3);
        Require(otherSource is { RepeatCount: 1 } && otherSource.ClipId != first!.ClipId,
            "Separate source occurrence");
        Require(store.Committed.Count == 3, "One result per committed copy");

        store.OnPrepare = () => capture.Pause();
        Require(capture.Accept(initial, allowed, text, 4) is null, "Pause invalidates a staged write");
        Require(store.RolledBack == 1 && store.Committed.Count == 3, "Staged write rolls back");
        Require(capture.BeginUpdate() is null, "Indefinite pause");
        capture.Resume();
        var resumed = capture.BeginUpdate()!.Value;
        Require(resumed != initial && !capture.CanRead(initial, allowed), "Stale update rejected after resume");

        capture.Pause(clock.GetUtcNow().AddMinutes(1));
        Require(capture.BeginUpdate() is null, "Timed pause");
        clock.Advance(TimeSpan.FromMinutes(1));
        var afterTimer = capture.BeginUpdate()!.Value;
        Require(afterTimer != resumed, "Timed resume starts a fresh period");

        store.OnPrepare = null;
        var retry = capture.Accept(afterTimer, allowed, text, 4);
        Require(retry is not null && store.Committed.Count == 4, "Rollback did not consume the sequence");
        Require(capture.Accept(afterTimer, allowed, text, 0) is not null &&
                capture.Accept(afterTimer, allowed, text, 0) is not null, "Zero sequence is inconclusive");

        Console.WriteLine("PASS: text capture privacy, size, Unicode, repeat, duplicate and pause checks.");
    }

    private static void Require(bool condition, string scenario)
    {
        if (!condition)
            throw new InvalidOperationException(scenario);
    }

    private sealed class TestClock : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.UnixEpoch;

        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(TimeSpan duration) => now += duration;
    }

    private sealed class TestStore : ITextCopyStore
    {
        public List<AcceptedTextCopy> Committed { get; } = [];
        public int Prepared { get; private set; }
        public int RolledBack { get; private set; }
        public Action? OnPrepare { get; set; }

        public IPendingTextCopy Prepare(TextCopy copy)
        {
            Prepared++;
            OnPrepare?.Invoke();
            return new Pending(this, copy);
        }

        private sealed class Pending(TestStore store, TextCopy copy) : IPendingTextCopy
        {
            private bool committed;

            public AcceptedTextCopy Commit()
            {
                var previous = store.Committed.LastOrDefault();
                var accepted = previous is not null && copy.CanCoalesceWith(previous.Copy)
                    ? new AcceptedTextCopy(previous.ClipId, previous.RepeatCount + 1, copy)
                    : new AcceptedTextCopy(Guid.NewGuid(), 1, copy);

                store.Committed.Add(accepted);
                committed = true;
                return accepted;
            }

            public void Dispose()
            {
                if (!committed)
                    store.RolledBack++;
            }
        }
    }
}
