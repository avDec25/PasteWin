using System.Globalization;
using System.Text;
using System.Text.Json;
using PasteWin.Core;

namespace PasteWin.Storage;

public sealed record HistoryEntry(Guid Id, string Title, string Source, DateTimeOffset CopiedAt, int RepeatCount,
    Guid? BoardId, bool InHistory, string CustomTitle, string PreviewText, string FormatLabel,
    string Thumbnail = "", string SourceIcon = "", string SourceColor = "", string ImageSize = "",
    string SourceName = "", bool SourceIsInferred = false)
{
    public string DisplaySource
    {
        get
        {
            if (Source.Length == 0)
                return "Unknown source";

            var name = SourceName.Length == 0 ? Source : SourceName;
            return SourceIsInferred ? $"Likely: {name}" : name;
        }
    }
    public bool IsImage => FormatLabel == "Image";
    public bool IsFileReference => FormatLabel == "File reference";
    public bool HasSourceAppearance => SourceColor.Length != 0;
}
public sealed record Pinboard(Guid Id, string Name, string Color);
public sealed record HistoryContent(string Text, byte[]? Html, byte[]? Rtf, byte[]? Png, string[]? Paths)
{
    public bool HasFormatting => Html is not null || Rtf is not null;
}

public sealed partial class HistoryLibrary : ITextCopyStore
{
    private readonly string path;
    private readonly TimeProvider clock;
    private readonly long byteBudget;

    public HistoryLibrary(string path, TimeProvider clock, long byteBudget = 1L << 30)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(byteBudget);
        this.path = path;
        this.clock = clock;
        this.byteBudget = byteBudget;
        using var db = Connect();
        db.Run("PRAGMA journal_mode=WAL");
        db.Run("BEGIN IMMEDIATE");
        switch (db.Run("PRAGMA user_version")[0][0])
        {
            case "0":
                db.Run("CREATE TABLE payloads(id TEXT PRIMARY KEY, title TEXT NOT NULL DEFAULT '', text TEXT NOT NULL, revision INTEGER NOT NULL DEFAULT 1, bytes INTEGER NOT NULL)");
                db.Run("CREATE TABLE occurrences(id TEXT PRIMARY KEY REFERENCES payloads(id) ON DELETE CASCADE, source TEXT, copied INTEGER NOT NULL, repeats INTEGER NOT NULL)");
                db.Run("CREATE INDEX history_time ON occurrences(copied DESC)");
                db.Run("CREATE VIRTUAL TABLE search USING fts5(id UNINDEXED, title, text)");
                db.Run("INSERT INTO search(search, rank) VALUES('secure-delete', 1)");
                goto case "1";
            case "1":
                db.Run("ALTER TABLE payloads ADD COLUMN html TEXT");
                db.Run("ALTER TABLE payloads ADD COLUMN rtf TEXT");
                db.Run("PRAGMA user_version=2");
                goto case "2";
            case "2":
                db.Run("CREATE TABLE boards(id TEXT PRIMARY KEY, name TEXT NOT NULL COLLATE NOCASE UNIQUE, color TEXT NOT NULL, position INTEGER NOT NULL)");
                db.Run("""
                    CREATE TABLE memberships(
                        clip_id TEXT PRIMARY KEY REFERENCES payloads(id) ON DELETE CASCADE,
                        board_id TEXT NOT NULL REFERENCES boards(id) ON DELETE CASCADE,
                        source TEXT, copied INTEGER NOT NULL, repeats INTEGER NOT NULL
                    )
                    """);
                db.Run("CREATE INDEX membership_board ON memberships(board_id)");
                db.Run("PRAGMA user_version=3");
                goto case "3";
            case "3":
                db.Run("ALTER TABLE payloads ADD COLUMN png TEXT");
                db.Run("ALTER TABLE payloads ADD COLUMN thumbnail TEXT");
                db.Run("ALTER TABLE payloads ADD COLUMN width INTEGER");
                db.Run("ALTER TABLE payloads ADD COLUMN height INTEGER");
                db.Run("CREATE TABLE source_icons(source TEXT PRIMARY KEY COLLATE NOCASE, icon TEXT NOT NULL, color TEXT NOT NULL)");
                db.Run("PRAGMA user_version=4");
                goto case "4";
            case "4":
                db.Run("ALTER TABLE occurrences ADD COLUMN source_inferred INTEGER NOT NULL DEFAULT 0");
                db.Run("ALTER TABLE memberships ADD COLUMN source_inferred INTEGER NOT NULL DEFAULT 0");
                db.Run("ALTER TABLE source_icons ADD COLUMN display_name TEXT NOT NULL DEFAULT ''");
                db.Run("PRAGMA user_version=5");
                goto case "5";
            case "5":
                db.Run("ALTER TABLE payloads ADD COLUMN paths TEXT");
                db.Run("PRAGMA user_version=6");
                break;
            case "6":
                break;
            default:
                throw new InvalidOperationException("Unsupported library version.");
        }
        Prune(db);
        db.Run("COMMIT");
    }

    public IPendingTextCopy Prepare(TextCopy copy)
    {
        var db = Connect();
        try
        {
            db.Run("BEGIN IMMEDIATE");
            var latest = db.Run("""
                SELECT p.id, o.source, p.text, o.repeats, p.html, p.rtf, p.png IS NOT NULL,
                       CASE WHEN ?='1' THEN p.png END, o.source_inferred, p.paths FROM occurrences o
                JOIN payloads p ON p.id=o.id ORDER BY o.copied DESC, o.rowid DESC LIMIT 1
                """, copy.Image is null ? "0" : "1").SingleOrDefault();
            bool repeat = latest is not null && (latest[6] == "1") == (copy.Image is not null) &&
                copy.CanCoalesceWith(new TextCopy(latest[1], latest[9].Length == 0 ? latest[2] : "", 0, default,
                    DecodeFormat(latest[4]), DecodeFormat(latest[5]),
                    DecodeFormat(latest[7]) is { } existingPng ? new ClipboardImage(existingPng, [], 0, 0) : null,
                    SourceIsInferred: latest[8] == "1",
                    Files: DecodePaths(latest[9]) is { } existingPaths ? new FileReferences(existingPaths) : null));
            var id = repeat ? Guid.Parse(latest![0]) : Guid.NewGuid();
            var key = id.ToString();
            int repeats = repeat ? int.Parse(latest![3], CultureInfo.InvariantCulture) + 1 : 1;
            var time = Timestamp(copy.CopiedAt);
            if (repeat)
            {
                db.Run("UPDATE occurrences SET copied=?, repeats=? WHERE id=?", time,
                    repeats.ToString(CultureInfo.InvariantCulture), key);
                db.Run("UPDATE memberships SET copied=?, repeats=? WHERE clip_id=?", time,
                    repeats.ToString(CultureInfo.InvariantCulture), key);
            }
            else
            {
                var html = EncodeFormat(copy.Html);
                var rtf = EncodeFormat(copy.Rtf);
                var png = EncodeFormat(copy.Image?.Png);
                var thumbnail = EncodeFormat(copy.Image?.Thumbnail);
                var paths = copy.Files is null ? null : JsonSerializer.Serialize(copy.Files.Paths);
                var text = copy.Files is null ? copy.Text : string.Join("\n",
                    copy.Files.Paths.Select(path => Path.GetFileName(Path.TrimEndingDirectorySeparator(path))));
                var bytes = Encoding.UTF8.GetByteCount(text) + (html?.Length ?? 0) + (rtf?.Length ?? 0) +
                    (png?.Length ?? 0) + (thumbnail?.Length ?? 0) + (paths is null ? 0 : Encoding.UTF8.GetByteCount(paths));
                if (bytes > byteBudget - PinnedBytes(db))
                    throw new InvalidOperationException("The history budget has no room for this clip.");

                db.Run("INSERT INTO payloads(id,text,bytes,html,rtf,png,thumbnail,width,height,paths) VALUES(?,?,?,?,?,?,?,?,?,?)",
                    key, text, bytes.ToString(CultureInfo.InvariantCulture), html, rtf, png, thumbnail,
                    copy.Image?.Width.ToString(CultureInfo.InvariantCulture),
                    copy.Image?.Height.ToString(CultureInfo.InvariantCulture), paths);
                db.Run("INSERT INTO occurrences(id,source,copied,repeats,source_inferred) VALUES(?,?,?,1,?)",
                    key, copy.Source, time, copy.SourceIsInferred ? "1" : "0");
                db.Run("INSERT INTO search(id,title,text) VALUES(?,'',?)", key, SearchText(text, png is not null));
            }
            if (copy.Source is { } source && copy.Appearance is { } appearance)
                db.Run("""
                    INSERT INTO source_icons(source,icon,color,display_name) VALUES(?,?,?,?)
                    ON CONFLICT(source) DO UPDATE SET
                        icon=CASE WHEN excluded.icon='' THEN source_icons.icon ELSE excluded.icon END,
                        color=CASE WHEN excluded.color='' THEN source_icons.color ELSE excluded.color END,
                        display_name=CASE WHEN excluded.display_name='' THEN source_icons.display_name ELSE excluded.display_name END
                    WHERE source_icons.icon<>excluded.icon OR source_icons.color<>excluded.color
                       OR source_icons.display_name<>excluded.display_name
                    """, source, Convert.ToBase64String(appearance.Icon), appearance.Color, appearance.DisplayName ?? "");
            Prune(db);
            return new Pending(db, new AcceptedTextCopy(id, repeats, copy));
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }

    public IReadOnlyList<HistoryEntry> Search(string query, string source = "", DateTimeOffset? from = null,
        DateTimeOffset? until = null, Guid? boardId = null)
    {
        if (query.Length > 256 || query.Contains('\0'))
            return [];

        using var db = Connect();
        // Search literal text as a fallback for punctuation and fragments inside tokens.
        var prefix = "\"" + query.Replace("\"", "\"\"") + "\"*";
        var rows = db.Run("""
            WITH scope AS (
                SELECT o.id, o.source, o.copied, o.repeats, m.board_id, 1 AS in_history, o.source_inferred
                FROM occurrences o LEFT JOIN memberships m ON m.clip_id=o.id WHERE ? IS NULL
                UNION ALL
                SELECT m.clip_id, m.source, m.copied, m.repeats, m.board_id, o.id IS NOT NULL, m.source_inferred
                FROM memberships m LEFT JOIN occurrences o ON o.id=m.clip_id WHERE m.board_id=?
            ), recent AS (
                SELECT id FROM scope ORDER BY copied DESC, id DESC LIMIT 1000
            )
            SELECT p.id, CASE WHEN p.title<>'' THEN p.title WHEN p.png IS NOT NULL THEN 'Image ' || p.width || ' × ' || p.height
                         ELSE substr(p.text, 1, 120) END,
                   o.source, o.copied, o.repeats, o.board_id, o.in_history, p.title,
                   substr(p.text, 1, 360),
                   CASE WHEN p.paths IS NOT NULL THEN 'File reference'
                        WHEN p.png IS NOT NULL THEN 'Image'
                        WHEN p.html IS NOT NULL OR p.rtf IS NOT NULL THEN 'Rich text' ELSE 'Text' END,
                   p.thumbnail, s.icon, s.color,
                   CASE WHEN p.png IS NOT NULL THEN p.width || ' × ' || p.height END,
                   s.display_name, o.source_inferred
            FROM scope o JOIN payloads p ON p.id=o.id
            LEFT JOIN source_icons s ON s.source=o.source
            WHERE (?='' OR o.source=? COLLATE NOCASE OR s.display_name=? COLLATE NOCASE)
              AND (? IS NULL OR o.copied>=CAST(? AS INTEGER))
              AND (? IS NULL OR o.copied<CAST(? AS INTEGER))
              AND (?='' OR p.id IN (SELECT id FROM search WHERE search MATCH ?)
                   OR (p.id IN (SELECT id FROM recent) AND
                       (instr(lower(p.title),lower(?))>0 OR instr(lower(p.text),lower(?))>0)))
            ORDER BY o.copied DESC, o.id DESC LIMIT 250
            """, boardId?.ToString(), boardId?.ToString(), source, source, source,
            from is { } start ? Timestamp(start) : null,
            from is { } startAgain ? Timestamp(startAgain) : null,
            until is { } end ? Timestamp(end) : null, until is { } endAgain ? Timestamp(endAgain) : null,
            query, prefix, query, query);
        return rows.Select(row => new HistoryEntry(Guid.Parse(row[0]), row[1], row[2],
            DateTimeOffset.FromUnixTimeMilliseconds(long.Parse(row[3], CultureInfo.InvariantCulture)),
            int.Parse(row[4], CultureInfo.InvariantCulture),
            Guid.TryParse(row[5], out var pinboard) ? pinboard : null, row[6] == "1",
            row[7], row[8], row[9], row[10], row[11], row[12], row[13], row[14], row[15] == "1")).ToArray();
    }

    public string? ReadText(Guid id)
    {
        using var db = Connect();
        return db.Run("SELECT text FROM payloads WHERE id=? AND png IS NULL AND paths IS NULL", id.ToString()).SingleOrDefault()?[0];
    }

    public HistoryContent? ReadContent(Guid id)
    {
        using var db = Connect();
        var row = db.Run("SELECT text,html,rtf,png,paths FROM payloads WHERE id=?", id.ToString()).SingleOrDefault();
        return row is null ? null : new HistoryContent(row[0], DecodeFormat(row[1]), DecodeFormat(row[2]),
            DecodeFormat(row[3]), DecodePaths(row[4]));
    }

    public string? ReadSingleFilePath(Guid id)
    {
        using var db = Connect();
        var row = db.Run("SELECT paths FROM payloads WHERE id=? AND paths IS NOT NULL", id.ToString()).SingleOrDefault();
        return row is not null && DecodePaths(row[0]) is [var path] ? path : null;
    }

    public bool Edit(Guid id, string? title, string? text, bool convertToPlainText = false)
    {
        if (title?.Contains('\0') == true || title?.Length > 256 ||
            text?.Contains('\0') == true || text?.Length >= CapturePolicy.MaxTextBytes / 2)
            return false;

        using var db = Connect();
        db.Run("BEGIN IMMEDIATE");
        var key = id.ToString();
        var row = db.Run("SELECT title,text,html,rtf,png IS NOT NULL,paths IS NOT NULL FROM payloads WHERE id=?", key).SingleOrDefault();
        if (row is null || ((row[4] == "1" || row[5] == "1") && text is not null))
            return false;

        var newTitle = title ?? row[0];
        var newText = text ?? row[1];
        var textChanged = newText != row[1];
        if (textChanged && !convertToPlainText && (row[2].Length > 0 || row[3].Length > 0))
            return false;

        var newBytes = Encoding.UTF8.GetByteCount(newText);
        if (textChanged && db.Run("SELECT 1 FROM memberships WHERE clip_id=?", key).Count != 0)
        {
            var oldBytes = long.Parse(db.Run("SELECT bytes FROM payloads WHERE id=?", key)[0][0], CultureInfo.InvariantCulture);
            if (newBytes > byteBudget - (PinnedBytes(db) - oldBytes))
                return false;
        }

        if (textChanged)
            db.Run("UPDATE payloads SET title=?,text=?,bytes=?,html=NULL,rtf=NULL,revision=revision+1 WHERE id=?",
                newTitle, newText, newBytes.ToString(CultureInfo.InvariantCulture), key);
        else
            db.Run("UPDATE payloads SET title=?,revision=revision+1 WHERE id=?", newTitle, key);
        db.Run("DELETE FROM search WHERE id=?", key);
        db.Run("INSERT INTO search(id,title,text) VALUES(?,?,?)", key, newTitle, SearchText(newText, row[4] == "1"));
        Prune(db);
        db.Run("COMMIT");
        return true;
    }

    public void Delete(Guid? id)
    {
        using var db = Connect();
        db.Run("BEGIN IMMEDIATE");
        if (id is { } key)
            db.Run("DELETE FROM occurrences WHERE id=?", key.ToString());
        else
            db.Run("DELETE FROM occurrences");
        DeleteOrphans(db);
        db.Run("COMMIT");
        db.Run("PRAGMA wal_checkpoint(TRUNCATE)");
    }

    private void Prune(Sqlite db)
    {
        db.Run("DELETE FROM occurrences WHERE copied<CAST(? AS INTEGER)",
            Timestamp(clock.GetUtcNow().AddDays(-30)));
        db.Run("""
            DELETE FROM occurrences WHERE id IN (
                SELECT id FROM (
                    SELECT p.id, sum(p.bytes) OVER (ORDER BY o.copied DESC, o.rowid DESC) AS used
                    FROM payloads p JOIN occurrences o ON o.id=p.id
                    WHERE NOT EXISTS (SELECT 1 FROM memberships m WHERE m.clip_id=p.id)
                ) WHERE used>CAST(? AS INTEGER)
            )
            """, Math.Max(0, byteBudget - PinnedBytes(db)).ToString(CultureInfo.InvariantCulture));
        DeleteOrphans(db);
    }

    private static long PinnedBytes(Sqlite db) => long.Parse(db.Run("""
        SELECT coalesce(sum(p.bytes),0) FROM payloads p JOIN memberships m ON m.clip_id=p.id
        """)[0][0], CultureInfo.InvariantCulture);

    private static void DeleteOrphans(Sqlite db)
    {
        db.Run("""
            DELETE FROM payloads WHERE id NOT IN (SELECT id FROM occurrences)
                                  AND id NOT IN (SELECT clip_id FROM memberships)
            """);
        db.Run("DELETE FROM search WHERE id NOT IN (SELECT id FROM payloads)");
        db.Run("""
            DELETE FROM source_icons WHERE NOT EXISTS (SELECT 1 FROM occurrences WHERE occurrences.source=source_icons.source COLLATE NOCASE)
                                       AND NOT EXISTS (SELECT 1 FROM memberships WHERE memberships.source=source_icons.source COLLATE NOCASE)
            """);
    }

    private Sqlite Connect() => new(path);

    private static string SearchText(string text, bool isImage) => isImage ? "Image" : text;

    private static string? EncodeFormat(byte[]? bytes) =>
        bytes is { Length: > 0 } ? Convert.ToBase64String(bytes) : null;

    private static byte[]? DecodeFormat(string value) =>
        value.Length == 0 ? null : Convert.FromBase64String(value);

    private static string[]? DecodePaths(string value) =>
        value.Length == 0 ? null : JsonSerializer.Deserialize<string[]>(value);

    private static string Timestamp(DateTimeOffset value) =>
        value.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);

    private sealed class Pending(Sqlite db, AcceptedTextCopy accepted) : IPendingTextCopy
    {
        public AcceptedTextCopy Commit()
        {
            db.Run("COMMIT");
            return accepted;
        }

        public void Dispose() => db.Dispose();
    }
}

