namespace PasteWin.Storage;

public static class PinboardPalette
{
    public static IReadOnlyDictionary<string, string> Colors { get; } =
        new System.Collections.ObjectModel.ReadOnlyDictionary<string, string>(
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["Red"] = "#FF383C",
                ["Orange"] = "#FF8D28",
                ["Yellow"] = "#FFCC00",
                ["Green"] = "#34C759",
                ["Mint"] = "#00C8B3",
                ["Teal"] = "#00C3D0",
                ["Cyan"] = "#00C0E8",
                ["Blue"] = "#0088FF",
                ["Purple"] = "#CB30E0",
                ["Pink"] = "#FF2D55",
                ["Gray"] = "#8E8E93",
            });
}

public sealed partial class HistoryLibrary
{
    public IReadOnlyList<Pinboard> ListBoards()
    {
        using var db = Connect();
        return ReadBoards(db);
    }

    public Guid? SaveBoard(Guid? id, string name, string color)
    {
        name = name.Trim();
        if (name.Length is 0 or > 64 || name.Any(char.IsControl) ||
            color is null || !PinboardPalette.Colors.ContainsKey(color))
            return null;

        using var db = Connect();
        db.Run("BEGIN IMMEDIATE");
        var key = id?.ToString() ?? Guid.NewGuid().ToString();
        if (db.Run("SELECT 1 FROM boards WHERE name=? AND id<>?", name, key).Count != 0)
            return null;

        if (id is null)
            db.Run("INSERT INTO boards VALUES(?,?,?,(SELECT coalesce(max(position),0)+1 FROM boards))",
                key, name, color);
        else if (db.Run("UPDATE boards SET name=?,color=? WHERE id=? RETURNING id", name, color, key).Count == 0)
            return null;

        db.Run("COMMIT");
        return Guid.Parse(key);
    }

    public bool MoveBoard(Guid id, int direction)
    {
        if (direction is not (-1 or 1))
            return false;

        using var db = Connect();
        db.Run("BEGIN IMMEDIATE");
        var boards = ReadBoards(db);
        var index = Array.FindIndex(boards, board => board.Id == id);
        var neighbor = index + direction;
        if (index < 0 || neighbor < 0 || neighbor >= boards.Length)
            return false;

        var key = id.ToString();
        var neighborKey = boards[neighbor].Id.ToString();
        var position = db.Run("SELECT position FROM boards WHERE id=?", key)[0][0];
        var neighborPosition = db.Run("SELECT position FROM boards WHERE id=?", neighborKey)[0][0];
        db.Run("UPDATE boards SET position=? WHERE id=?", neighborPosition, key);
        db.Run("UPDATE boards SET position=? WHERE id=?", position, neighborKey);
        db.Run("COMMIT");
        return true;
    }

    public int Pin(Guid boardId, IReadOnlyList<Guid> ids)
    {
        using var db = Connect();
        db.Run("BEGIN IMMEDIATE");
        if (db.Run("SELECT 1 FROM boards WHERE id=?", boardId.ToString()).Count == 0)
            return 0;

        var count = 0;
        foreach (var id in ids.Distinct())
        {
            count += db.Run("""
                INSERT INTO memberships (clip_id,board_id,source,copied,repeats,source_inferred)
                SELECT p.id, ?, coalesce(o.source,m.source), coalesce(o.copied,m.copied),
                       coalesce(o.repeats,m.repeats), coalesce(o.source_inferred,m.source_inferred)
                FROM payloads p LEFT JOIN occurrences o ON o.id=p.id
                LEFT JOIN memberships m ON m.clip_id=p.id
                WHERE p.id=? AND (o.id IS NOT NULL OR m.clip_id IS NOT NULL)
                ON CONFLICT(clip_id) DO UPDATE SET board_id=excluded.board_id
                RETURNING clip_id
                """, boardId.ToString(), id.ToString()).Count;
        }
        db.Run("COMMIT");
        return count;
    }

    public void Unpin(Guid boardId, IReadOnlyList<Guid> ids)
    {
        using var db = Connect();
        db.Run("BEGIN IMMEDIATE");
        foreach (var id in ids)
            db.Run("DELETE FROM memberships WHERE clip_id=? AND board_id=?", id.ToString(), boardId.ToString());
        DeleteOrphans(db);
        db.Run("COMMIT");
        db.Run("PRAGMA wal_checkpoint(TRUNCATE)");
    }

    public void DeleteBoard(Guid id)
    {
        using var db = Connect();
        db.Run("BEGIN IMMEDIATE");
        db.Run("DELETE FROM boards WHERE id=?", id.ToString());
        DeleteOrphans(db);
        db.Run("COMMIT");
        db.Run("PRAGMA wal_checkpoint(TRUNCATE)");
    }

    private static Pinboard[] ReadBoards(Sqlite db) => db.Run(
        "SELECT id,name,color FROM boards ORDER BY position,id")
        .Select(row => new Pinboard(Guid.Parse(row[0]), row[1], row[2])).ToArray();
}
