using System.Text.Json;
using Cockpit.Application;
using Cockpit.Domain;
using Microsoft.Data.Sqlite;

namespace Cockpit.Infrastructure.Persistence;

// Separate source-bound audit database; never modifies the M2 history schema.
public sealed class SqliteCommandJournal : IIndexedCommandJournal, IDisposable
{
    private readonly SqliteConnection db;
    private readonly FileStream writer;
    public SqliteCommandJournal(string path, string source = "simulator")
    {
        if (source is not ("simulator" or "mqtt")) throw new ArgumentException("Invalid audit source.");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        writer = new FileStream(path + ".writer.lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        try {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "PRAGMA journal_mode=WAL; PRAGMA synchronous=FULL; CREATE TABLE IF NOT EXISTS Commands (Id TEXT PRIMARY KEY, Payload TEXT NOT NULL); CREATE TABLE IF NOT EXISTS CommandAudit (Sequence INTEGER PRIMARY KEY AUTOINCREMENT, CommandId TEXT NOT NULL, Payload TEXT NOT NULL);";
            cmd.ExecuteNonQuery();
            cmd.CommandText = "CREATE TABLE IF NOT EXISTS CommandMetadata (Id INTEGER PRIMARY KEY CHECK(Id=1), Source TEXT NOT NULL, FormatVersion INTEGER NOT NULL); INSERT OR IGNORE INTO CommandMetadata VALUES(1,$source,1); SELECT Source FROM CommandMetadata WHERE Id=1;";
            cmd.Parameters.AddWithValue("$source",source);
            if (!Equals(cmd.ExecuteScalar(),source)) throw new ArgumentException("Command audit source mismatch.");
            cmd.CommandText = """
                CREATE INDEX IF NOT EXISTS CommandsReplay ON Commands(json_extract(Payload,'$.User'),json_extract(Payload,'$.IdempotencyKey'));
                CREATE INDEX IF NOT EXISTS CommandsCreated ON Commands(julianday(json_extract(Payload,'$.CreatedUtc')));
                CREATE INDEX IF NOT EXISTS CommandsState ON Commands(json_extract(Payload,'$.State'));
                CREATE INDEX IF NOT EXISTS CommandsSent ON Commands(julianday(json_extract(Payload,'$.SentUtc')));
                SELECT EXISTS(SELECT 1 FROM Commands WHERE COALESCE(json_extract(Payload,'$.Source'),'simulator') <> $source);
                """;
            if ((long)cmd.ExecuteScalar()! != 0) throw new ArgumentException("Command audit source mismatch.");
        } catch { db.Dispose(); writer.Dispose(); throw; }
    }
    public IReadOnlyList<CommandRecord> Read() => Query("SELECT Payload FROM Commands");

    public IReadOnlyList<CommandRecord> ReadWorkingSet(DateTimeOffset now) =>
        Query("""
            SELECT Payload FROM Commands WHERE Id IN (
                SELECT Id FROM (SELECT Id FROM Commands ORDER BY julianday(json_extract(Payload,'$.CreatedUtc')) DESC LIMIT 128)
                UNION SELECT Id FROM Commands WHERE json_extract(Payload,'$.State') IN ($draft,$validated,$sent)
                UNION SELECT Id FROM Commands WHERE julianday(json_extract(Payload,'$.SentUtc')) >= julianday($cutoff)
            )
            """, ("$draft", (int)CommandState.Draft), ("$validated", (int)CommandState.Validated),
            ("$sent", (int)CommandState.Sent), ("$cutoff", now.AddSeconds(-31).ToString("O")));

    public CommandRecord? Find(Guid id) =>
        Query("SELECT Payload FROM Commands WHERE Id=$id", ("$id", id.ToString())).SingleOrDefault();

    public CommandRecord? Find(string user, Guid idempotencyKey) =>
        Query("""
            SELECT Payload FROM Commands
            WHERE json_extract(Payload,'$.User')=$user AND json_extract(Payload,'$.IdempotencyKey')=$key
            """, ("$user", user), ("$key", idempotencyKey.ToString())).SingleOrDefault();

    private IReadOnlyList<CommandRecord> Query(string sql, params (string Name, object Value)[] parameters)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters) cmd.Parameters.AddWithValue(name, value);
        using var reader = cmd.ExecuteReader(); var records = new List<CommandRecord>();
        while (reader.Read()) records.Add(JsonSerializer.Deserialize<CommandRecord>(reader.GetString(0))!);
        return records;
    }
    public void Save(CommandRecord record)
    {
        using var tx = db.BeginTransaction(); using var cmd = db.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO Commands(Id,Payload) VALUES($id,$payload) ON CONFLICT(Id) DO UPDATE SET Payload=$payload; INSERT INTO CommandAudit(CommandId,Payload) VALUES($id,$payload);";
        cmd.Parameters.AddWithValue("$id", record.Id.ToString()); cmd.Parameters.AddWithValue("$payload", JsonSerializer.Serialize(record));
        cmd.ExecuteNonQuery(); tx.Commit();
    }
    public void Dispose() { db.Dispose(); writer.Dispose(); }
}
