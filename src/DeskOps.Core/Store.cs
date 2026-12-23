using System.Globalization;
using Microsoft.Data.Sqlite;

namespace DeskOps.Core;

/// <summary>One file operation of a rule run. MadeFolders: how many folder levels it created. State: pending, done, failed or undone.</summary>
public sealed record JournalEntry(long Id, string Run, string Action, string From, string To, long Size, DateTime Modified, int MadeFolders, string State);

/// <summary>Everything DeskOps remembers, in one SQLite file.</summary>
public sealed class Store : IDisposable
{
    private readonly SqliteConnection _db;
    private readonly Lock _gate = new();

    public Store(string file)
    {
        _db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, ForeignKeys = true, Pooling = false }.ToString());
        _db.Open();
        try
        {
            if (Convert.ToInt32(Scalar("PRAGMA user_version")) > 1) throw new InvalidDataException("The data file was written by a newer DeskOps version.");
            Execute("""
                PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL;
                CREATE TABLE IF NOT EXISTS items(kind TEXT NOT NULL, id TEXT NOT NULL, name TEXT NOT NULL, json TEXT NOT NULL, PRIMARY KEY(kind, id)) WITHOUT ROWID;
                CREATE TABLE IF NOT EXISTS runs(id TEXT PRIMARY KEY, kind TEXT NOT NULL, name TEXT NOT NULL, trigger TEXT NOT NULL, started TEXT NOT NULL, status TEXT NOT NULL, steps TEXT NOT NULL);
                CREATE INDEX IF NOT EXISTS runs_started ON runs(started);
                CREATE TABLE IF NOT EXISTS journal(id INTEGER PRIMARY KEY, run TEXT NOT NULL REFERENCES runs(id) ON DELETE CASCADE, action TEXT NOT NULL,
                    source TEXT NOT NULL, target TEXT NOT NULL, size INTEGER NOT NULL, modified INTEGER NOT NULL, made INTEGER NOT NULL, state TEXT NOT NULL);
                CREATE INDEX IF NOT EXISTS journal_run ON journal(run);
                CREATE TABLE IF NOT EXISTS approvals(rule TEXT PRIMARY KEY, version TEXT NOT NULL);
                CREATE TABLE IF NOT EXISTS settings(key TEXT PRIMARY KEY, value TEXT NOT NULL);
                PRAGMA user_version=1;
                """);
        }
        catch { _db.Dispose(); throw; }
    }

    // ---- profiles, rules, layouts, shortcuts, schedules ------------------------------------------

    private static string Kind<T>() => typeof(T).Name;

    public List<T> All<T>() where T : IItem =>
        [.. Query("SELECT json FROM items WHERE kind=$a", r => Json.Read<T>(r.GetString(0)), Kind<T>()).OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)];
    public T? Find<T>(string id) where T : class, IItem => Query("SELECT json FROM items WHERE kind=$a AND id=$b", r => Json.Read<T>(r.GetString(0)), Kind<T>(), id).FirstOrDefault();
    public void Save<T>(T item) where T : IItem =>
        Execute("INSERT INTO items VALUES($a,$b,$c,$d) ON CONFLICT(kind,id) DO UPDATE SET name=$c, json=$d", Kind<T>(), item.Id, item.Name, Json.Write(item));
    public void Delete<T>(string id) where T : IItem => Execute("DELETE FROM items WHERE kind=$a AND id=$b; DELETE FROM approvals WHERE rule=$b", Kind<T>(), id);

    /// <summary>Several changes that happen together or not at all, used by the import.</summary>
    public void Together(Action work)
    {
        lock (_gate)
        {
            Execute("BEGIN IMMEDIATE");
            try { work(); Execute("COMMIT"); }
            catch { Execute("ROLLBACK"); throw; }
        }
    }

    // ---- approvals and settings ------------------------------------------------------------------

    public string? Approval(string rule) => Scalar("SELECT version FROM approvals WHERE rule=$a", rule) as string;
    public void SetApproval(string rule, string? version)
    {
        if (version is null) Execute("DELETE FROM approvals WHERE rule=$a", rule);
        else Execute("INSERT INTO approvals VALUES($a,$b) ON CONFLICT(rule) DO UPDATE SET version=$b", rule, version);
    }

    public string? Setting(string key) => Scalar("SELECT value FROM settings WHERE key=$a", key) as string;
    public void SetSetting(string key, string? value)
    {
        if (value is null) Execute("DELETE FROM settings WHERE key=$a", key);
        else Execute("INSERT INTO settings VALUES($a,$b) ON CONFLICT(key) DO UPDATE SET value=$b", key, value);
    }

    // ---- history ---------------------------------------------------------------------------------

    public void AddRun(string id, string kind, string name, string trigger, DateTimeOffset started, string status, List<Step> steps) =>
        Execute("INSERT INTO runs VALUES($a,$b,$c,$d,$e,$f,$g) ON CONFLICT(id) DO UPDATE SET status=$f, steps=$g",
            id, kind, name, trigger, started.ToUniversalTime().ToString("O"), status, Json.Write(steps));

    public List<Run> Runs(int limit = 300) => Query("""
        SELECT id, kind, name, trigger, started, status, steps,
               EXISTS(SELECT 1 FROM journal WHERE run=runs.id AND state='done' AND action<>'recycle')
        FROM runs ORDER BY started DESC LIMIT $a
        """, ReadRun, limit);
    public Run? FindRun(string id) => Runs(int.MaxValue).FirstOrDefault(r => r.Id == id);
    private static Run ReadRun(SqliteDataReader r) => new(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3),
        DateTimeOffset.Parse(r.GetString(4), CultureInfo.InvariantCulture), r.GetString(5), Json.Read<List<Step>>(r.GetString(6)), r.GetBoolean(7));

    public void ClearRuns() => Execute("DELETE FROM runs WHERE status<>'running'");
    /// <summary>Keeps the newest runs so that the file does not grow without limit.</summary>
    public void Prune(int keep = 1000) => Execute("DELETE FROM runs WHERE status<>'running' AND id NOT IN (SELECT id FROM runs ORDER BY started DESC LIMIT $a)", keep);

    // ---- journal of file operations --------------------------------------------------------------

    /// <summary>Written before the file is touched, so that a power cut cannot hide a move.</summary>
    public long Begin(string run, string action, string from, string to, long size, DateTime modified, int madeFolders) => (long)Scalar(
        "INSERT INTO journal(run,action,source,target,size,modified,made,state) VALUES($a,$b,$c,$d,$e,$f,$g,'pending') RETURNING id",
        run, action, from, to, size, modified.Ticks, madeFolders)!;
    public void SetState(long id, string state) => Execute("UPDATE journal SET state=$b WHERE id=$a", id, state);
    public List<JournalEntry> Journal(string run) => Query("SELECT * FROM journal WHERE run=$a ORDER BY id", ReadEntry, run);
    public List<JournalEntry> Unfinished() => Query("SELECT * FROM journal WHERE state='pending'", ReadEntry);
    private static JournalEntry ReadEntry(SqliteDataReader r) => new(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4),
        r.GetInt64(5), new DateTime(r.GetInt64(6), DateTimeKind.Utc), r.GetInt32(7), r.GetString(8));

    // ---- SQLite ----------------------------------------------------------------------------------

    private SqliteCommand Command(string sql, object?[] args)
    {
        var cmd = _db.CreateCommand();
        cmd.CommandText = sql;
        for (var i = 0; i < args.Length; i++) cmd.Parameters.AddWithValue("$" + (char)('a' + i), args[i] ?? DBNull.Value);
        return cmd;
    }
    private void Execute(string sql, params object?[] args) { lock (_gate) { using var c = Command(sql, args); c.ExecuteNonQuery(); } }
    private object? Scalar(string sql, params object?[] args) { lock (_gate) { using var c = Command(sql, args); return c.ExecuteScalar(); } }
    private List<T> Query<T>(string sql, Func<SqliteDataReader, T> map, params object?[] args)
    {
        lock (_gate)
        {
            using var c = Command(sql, args);
            using var r = c.ExecuteReader();
            var list = new List<T>();
            while (r.Read()) list.Add(map(r));
            return list;
        }
    }
    public void Dispose() { lock (_gate) _db.Dispose(); }
}
