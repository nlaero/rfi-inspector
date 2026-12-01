using Microsoft.Data.Sqlite;

namespace RfiInspector.Logging;

/// <summary>
/// SQLite persistence for mitigation snapshots and applied-change history
/// (same DB file as events, separate tables).
/// </summary>
public sealed class SqliteMitigationStore : IDisposable
{
    /// <summary>Snapshots older than this are pruned on open.</summary>
    public static readonly TimeSpan Retention = TimeSpan.FromDays(14);

    private readonly SqliteConnection _connection;
    private readonly object _gate = new();
    private bool _disposed;

    public SqliteMitigationStore(string databasePath)
    {
        if (string.IsNullOrWhiteSpace(databasePath))
        {
            throw new ArgumentException("Database path is required.", nameof(databasePath));
        }

        DatabasePath = Path.GetFullPath(databasePath);
        string? dir = Path.GetDirectoryName(DatabasePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        _connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
        }.ToString());
        _connection.Open();
        EnsureSchema();
        PruneOld(Retention);
    }

    public string DatabasePath { get; }

    public void SaveSnapshot(
        string sessionId,
        string modeFamily,
        string catMode,
        IReadOnlyDictionary<string, string> controls)
    {
        ArgumentNullException.ThrowIfNull(controls);
        ObjectDisposedException.ThrowIf(_disposed, this);
        string utc = DateTimeOffset.UtcNow.ToString("O");

        lock (_gate)
        {
            using var tx = _connection.BeginTransaction();
            using (var del = _connection.CreateCommand())
            {
                del.Transaction = tx;
                del.CommandText = "DELETE FROM mitigation_snapshots WHERE session_id = $sid;";
                del.Parameters.AddWithValue("$sid", sessionId);
                del.ExecuteNonQuery();
            }

            using var insert = _connection.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText =
                """
                INSERT INTO mitigation_snapshots (utc, session_id, mode_family, cat_mode, control_name, control_value)
                VALUES ($utc, $sid, $family, $mode, $name, $value);
                """;
            var pUtc = insert.Parameters.Add("$utc", SqliteType.Text);
            var pSid = insert.Parameters.Add("$sid", SqliteType.Text);
            var pFamily = insert.Parameters.Add("$family", SqliteType.Text);
            var pMode = insert.Parameters.Add("$mode", SqliteType.Text);
            var pName = insert.Parameters.Add("$name", SqliteType.Text);
            var pValue = insert.Parameters.Add("$value", SqliteType.Text);

            foreach (var pair in controls)
            {
                pUtc.Value = utc;
                pSid.Value = sessionId;
                pFamily.Value = modeFamily;
                pMode.Value = catMode;
                pName.Value = pair.Key;
                pValue.Value = pair.Value;
                insert.ExecuteNonQuery();
            }

            tx.Commit();
        }
    }

    public long InsertAppliedChange(MitigationChangeRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        ObjectDisposedException.ThrowIf(_disposed, this);

        lock (_gate)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText =
                """
                INSERT INTO applied_changes
                    (utc, session_id, batch_id, mode_family, cat_mode, recommendation_id,
                     control_name, before_value, after_value, status, message, scaffolded)
                VALUES
                    ($utc, $sid, $bid, $family, $mode, $rid,
                     $name, $before, $after, $status, $msg, $scaffolded);
                SELECT last_insert_rowid();
                """;
            cmd.Parameters.AddWithValue("$utc", record.Utc.ToUniversalTime().ToString("O"));
            cmd.Parameters.AddWithValue("$sid", record.SessionId);
            cmd.Parameters.AddWithValue("$bid", record.BatchId);
            cmd.Parameters.AddWithValue("$family", record.ModeFamily);
            cmd.Parameters.AddWithValue("$mode", record.CatMode);
            cmd.Parameters.AddWithValue("$rid", record.RecommendationId);
            cmd.Parameters.AddWithValue("$name", record.ControlName);
            cmd.Parameters.AddWithValue("$before", record.BeforeValue);
            cmd.Parameters.AddWithValue("$after", record.AfterValue);
            cmd.Parameters.AddWithValue("$status", record.Status);
            cmd.Parameters.AddWithValue("$msg", (object?)record.Message ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$scaffolded", record.Scaffolded ? 1 : 0);
            return (long)(cmd.ExecuteScalar() ?? 0L);
        }
    }

    public void UpdateAppliedChangeStatus(string entryIdOrControl, string sessionId, string status, string? message)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_gate)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText =
                """
                UPDATE applied_changes
                SET status = $status, message = $msg
                WHERE session_id = $sid AND (control_name = $key OR recommendation_id = $key)
                  AND status = 'Applied';
                """;
            cmd.Parameters.AddWithValue("$status", status);
            cmd.Parameters.AddWithValue("$msg", (object?)message ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$sid", sessionId);
            cmd.Parameters.AddWithValue("$key", entryIdOrControl);
            cmd.ExecuteNonQuery();
        }
    }

    public IReadOnlyList<MitigationChangeRecord> GetRecentChanges(int limit = 100)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (limit <= 0)
        {
            return Array.Empty<MitigationChangeRecord>();
        }

        lock (_gate)
        {
            var list = new List<MitigationChangeRecord>();
            using var cmd = _connection.CreateCommand();
            cmd.CommandText =
                """
                SELECT id, utc, session_id, batch_id, mode_family, cat_mode, recommendation_id,
                       control_name, before_value, after_value, status, message, scaffolded
                FROM applied_changes
                ORDER BY id DESC
                LIMIT $limit;
                """;
            cmd.Parameters.AddWithValue("$limit", limit);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                list.Add(new MitigationChangeRecord
                {
                    Id = reader.GetInt64(0),
                    Utc = DateTimeOffset.Parse(reader.GetString(1), null, System.Globalization.DateTimeStyles.RoundtripKind),
                    SessionId = reader.GetString(2),
                    BatchId = reader.GetString(3),
                    ModeFamily = reader.GetString(4),
                    CatMode = reader.GetString(5),
                    RecommendationId = reader.GetString(6),
                    ControlName = reader.GetString(7),
                    BeforeValue = reader.GetString(8),
                    AfterValue = reader.GetString(9),
                    Status = reader.GetString(10),
                    Message = reader.IsDBNull(11) ? null : reader.GetString(11),
                    Scaffolded = reader.GetInt32(12) != 0,
                });
            }

            return list;
        }
    }

    public IReadOnlyDictionary<string, string> LoadSnapshot(string sessionId)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_gate)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            using var cmd = _connection.CreateCommand();
            cmd.CommandText =
                """
                SELECT control_name, control_value
                FROM mitigation_snapshots
                WHERE session_id = $sid;
                """;
            cmd.Parameters.AddWithValue("$sid", sessionId);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                map[reader.GetString(0)] = reader.GetString(1);
            }

            return map;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _connection.Dispose();
    }

    private void PruneOld(TimeSpan retention)
    {
        string cutoff = DateTimeOffset.UtcNow.Subtract(retention).ToString("O");
        lock (_gate)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText =
                """
                DELETE FROM mitigation_snapshots WHERE utc < $cutoff;
                DELETE FROM applied_changes WHERE utc < $cutoff AND status != 'Applied';
                """;
            cmd.Parameters.AddWithValue("$cutoff", cutoff);
            cmd.ExecuteNonQuery();
        }
    }

    private void EnsureSchema()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText =
            """
            CREATE TABLE IF NOT EXISTS mitigation_snapshots (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                utc TEXT NOT NULL,
                session_id TEXT NOT NULL,
                mode_family TEXT NOT NULL,
                cat_mode TEXT NOT NULL,
                control_name TEXT NOT NULL,
                control_value TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS applied_changes (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                utc TEXT NOT NULL,
                session_id TEXT NOT NULL,
                batch_id TEXT NOT NULL,
                mode_family TEXT NOT NULL,
                cat_mode TEXT NOT NULL,
                recommendation_id TEXT NOT NULL,
                control_name TEXT NOT NULL,
                before_value TEXT NOT NULL,
                after_value TEXT NOT NULL,
                status TEXT NOT NULL,
                message TEXT,
                scaffolded INTEGER NOT NULL DEFAULT 1
            );

            CREATE INDEX IF NOT EXISTS ix_mitigation_snapshots_session ON mitigation_snapshots(session_id);
            CREATE INDEX IF NOT EXISTS ix_applied_changes_session ON applied_changes(session_id);
            CREATE INDEX IF NOT EXISTS ix_applied_changes_utc ON applied_changes(utc);
            """;
        cmd.ExecuteNonQuery();
    }
}
