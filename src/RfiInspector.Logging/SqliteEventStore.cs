using Microsoft.Data.Sqlite;

namespace RfiInspector.Logging;

/// <summary>
/// SQLite-backed event store (<c>events</c>, <c>detections</c>, <c>user_labels</c>).
/// </summary>
public sealed class SqliteEventStore : IEventStore
{
    private readonly SqliteConnection _connection;
    private readonly object _gate = new();
    private bool _disposed;

    public SqliteEventStore(string databasePath)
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

        using (var pragma = _connection.CreateCommand())
        {
            pragma.CommandText = "PRAGMA foreign_keys = ON;";
            pragma.ExecuteNonQuery();
        }

        EnsureSchema();
    }

    public string DatabasePath { get; }

    /// <summary>
    /// Default DB under LocalApplicationData/RfiInspector/events.db.
    /// </summary>
    public static string DefaultDatabasePath
    {
        get
        {
            string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(root))
            {
                root = Path.Combine(Path.GetTempPath(), "RfiInspector");
            }

            return Path.Combine(root, "RfiInspector", "events.db");
        }
    }

    public long InsertEvent(NewLogEvent evt)
    {
        ArgumentNullException.ThrowIfNull(evt);
        ObjectDisposedException.ThrowIf(_disposed, this);

        lock (_gate)
        {
            using var tx = _connection.BeginTransaction();
            long eventId;
            using (var insertEvent = _connection.CreateCommand())
            {
                insertEvent.Transaction = tx;
                insertEvent.CommandText =
                    """
                    INSERT INTO events (utc, radio_hz, mode, interferer_count, notes, clip_path)
                    VALUES ($utc, $radio_hz, $mode, $interferer_count, $notes, $clip_path);
                    SELECT last_insert_rowid();
                    """;
                insertEvent.Parameters.AddWithValue("$utc", evt.Utc.ToUniversalTime().ToString("O"));
                insertEvent.Parameters.AddWithValue("$radio_hz", evt.RadioHz);
                insertEvent.Parameters.AddWithValue("$mode", string.IsNullOrWhiteSpace(evt.Mode) ? "UNK" : evt.Mode.Trim());
                insertEvent.Parameters.AddWithValue("$interferer_count", evt.InterfererCount);
                insertEvent.Parameters.AddWithValue("$notes", (object?)evt.Notes ?? DBNull.Value);
                insertEvent.Parameters.AddWithValue("$clip_path", (object?)evt.ClipPath ?? DBNull.Value);
                eventId = (long)(insertEvent.ExecuteScalar() ?? 0L);
            }

            if (evt.Detections is { Count: > 0 })
            {
                using var insertDet = _connection.CreateCommand();
                insertDet.Transaction = tx;
                insertDet.CommandText =
                    """
                    INSERT INTO detections (event_id, audio_hz, snr_db, classification, duration_ms, track_id, source_key, family_id, clip_path)
                    VALUES ($event_id, $audio_hz, $snr_db, $classification, $duration_ms, $track_id, $source_key, $family_id, $clip_path);
                    """;
                var pEvent = insertDet.Parameters.Add("$event_id", SqliteType.Integer);
                var pAudio = insertDet.Parameters.Add("$audio_hz", SqliteType.Real);
                var pSnr = insertDet.Parameters.Add("$snr_db", SqliteType.Real);
                var pClass = insertDet.Parameters.Add("$classification", SqliteType.Text);
                var pDur = insertDet.Parameters.Add("$duration_ms", SqliteType.Integer);
                var pTrack = insertDet.Parameters.Add("$track_id", SqliteType.Integer);
                var pSource = insertDet.Parameters.Add("$source_key", SqliteType.Integer);
                var pFamily = insertDet.Parameters.Add("$family_id", SqliteType.Integer);
                var pClip = insertDet.Parameters.Add("$clip_path", SqliteType.Text);

                foreach (var d in evt.Detections)
                {
                    pEvent.Value = eventId;
                    pAudio.Value = d.AudioHz;
                    pSnr.Value = d.SnrDb;
                    pClass.Value = string.IsNullOrWhiteSpace(d.Classification) ? "Unknown" : d.Classification.Trim();
                    pDur.Value = Math.Max(0, d.DurationMs);
                    pTrack.Value = d.TrackId;
                    pSource.Value = d.SourceKey;
                    pFamily.Value = d.FamilyId is int fid ? fid : DBNull.Value;
                    pClip.Value = (object?)d.ClipPath ?? DBNull.Value;
                    insertDet.ExecuteNonQuery();
                }
            }

            tx.Commit();
            return eventId;
        }
    }

    public void UpdateEventClipPath(long eventId, string clipPath)
    {
        if (string.IsNullOrWhiteSpace(clipPath))
        {
            throw new ArgumentException("Clip path is required.", nameof(clipPath));
        }

        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_gate)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "UPDATE events SET clip_path = $clip_path WHERE id = $id;";
            cmd.Parameters.AddWithValue("$clip_path", clipPath);
            cmd.Parameters.AddWithValue("$id", eventId);
            cmd.ExecuteNonQuery();
        }
    }

    public void UpdateDetectionClipPath(long eventId, int trackId, string clipPath)
    {
        if (string.IsNullOrWhiteSpace(clipPath))
        {
            throw new ArgumentException("Clip path is required.", nameof(clipPath));
        }

        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_gate)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText =
                """
                UPDATE detections
                SET clip_path = $clip_path
                WHERE event_id = $event_id AND track_id = $track_id;
                """;
            cmd.Parameters.AddWithValue("$clip_path", clipPath);
            cmd.Parameters.AddWithValue("$event_id", eventId);
            cmd.Parameters.AddWithValue("$track_id", trackId);
            cmd.ExecuteNonQuery();
        }
    }

    public void UpsertSourceLabel(int sourceKey, string label, DateTimeOffset utc, long? detectionId = null)
    {
        if (sourceKey <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sourceKey));
        }

        if (string.IsNullOrWhiteSpace(label))
        {
            throw new ArgumentException("Label is required.", nameof(label));
        }

        ObjectDisposedException.ThrowIf(_disposed, this);
        string trimmed = label.Trim();
        if (trimmed.Length > 120)
        {
            trimmed = trimmed[..120];
        }

        lock (_gate)
        {
            using var update = _connection.CreateCommand();
            update.CommandText =
                """
                UPDATE user_labels
                SET label = $label, utc = $utc, detection_id = COALESCE($detection_id, detection_id)
                WHERE source_key = $source_key;
                """;
            update.Parameters.AddWithValue("$label", trimmed);
            update.Parameters.AddWithValue("$utc", utc.ToUniversalTime().ToString("O"));
            update.Parameters.AddWithValue("$detection_id", detectionId is long id ? id : DBNull.Value);
            update.Parameters.AddWithValue("$source_key", sourceKey);
            int changed = update.ExecuteNonQuery();
            if (changed > 0)
            {
                return;
            }

            using var insert = _connection.CreateCommand();
            insert.CommandText =
                """
                INSERT INTO user_labels (detection_id, source_key, label, utc)
                VALUES ($detection_id, $source_key, $label, $utc);
                """;
            insert.Parameters.AddWithValue("$detection_id", detectionId is long did ? did : DBNull.Value);
            insert.Parameters.AddWithValue("$source_key", sourceKey);
            insert.Parameters.AddWithValue("$label", trimmed);
            insert.Parameters.AddWithValue("$utc", utc.ToUniversalTime().ToString("O"));
            insert.ExecuteNonQuery();
        }
    }

    public string? GetSourceLabel(int sourceKey)
    {
        if (sourceKey <= 0)
        {
            return null;
        }

        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_gate)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText =
                """
                SELECT label FROM user_labels
                WHERE source_key = $source_key
                ORDER BY id DESC
                LIMIT 1;
                """;
            cmd.Parameters.AddWithValue("$source_key", sourceKey);
            return cmd.ExecuteScalar() as string;
        }
    }

    public IReadOnlyDictionary<int, string> GetAllSourceLabels()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_gate)
        {
            var map = new Dictionary<int, string>();
            using var cmd = _connection.CreateCommand();
            cmd.CommandText =
                """
                SELECT source_key, label FROM user_labels
                WHERE source_key IS NOT NULL AND source_key > 0
                ORDER BY id ASC;
                """;
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                // Later rows win (ascending id).
                map[reader.GetInt32(0)] = reader.GetString(1);
            }

            return map;
        }
    }

    public IReadOnlyList<LogEvent> GetRecentEvents(int limit = 100)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (limit <= 0)
        {
            return Array.Empty<LogEvent>();
        }

        lock (_gate)
        {
            var headers = new List<LogEvent>();
            using (var cmd = _connection.CreateCommand())
            {
                cmd.CommandText =
                    """
                    SELECT id, utc, radio_hz, mode, interferer_count, notes, clip_path
                    FROM events
                    ORDER BY id DESC
                    LIMIT $limit;
                    """;
                cmd.Parameters.AddWithValue("$limit", limit);
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    headers.Add(ReadEventHeader(reader));
                }
            }

            return AttachDetections(headers);
        }
    }

    public IReadOnlyList<LogEvent> GetEventsBetween(DateTimeOffset fromUtc, DateTimeOffset toUtcInclusive)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_gate)
        {
            var headers = new List<LogEvent>();
            using (var cmd = _connection.CreateCommand())
            {
                cmd.CommandText =
                    """
                    SELECT id, utc, radio_hz, mode, interferer_count, notes, clip_path
                    FROM events
                    WHERE utc >= $from AND utc <= $to
                    ORDER BY id ASC;
                    """;
                cmd.Parameters.AddWithValue("$from", fromUtc.ToUniversalTime().ToString("O"));
                cmd.Parameters.AddWithValue("$to", toUtcInclusive.ToUniversalTime().ToString("O"));
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    headers.Add(ReadEventHeader(reader));
                }
            }

            return AttachDetections(headers);
        }
    }

    public int CountEvents()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_gate)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM events;";
            return Convert.ToInt32(cmd.ExecuteScalar());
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

    private IReadOnlyList<LogEvent> AttachDetections(List<LogEvent> headers)
    {
        if (headers.Count == 0)
        {
            return headers;
        }

        var labels = LoadLabelMapUnlocked();
        var byId = headers.ToDictionary(e => e.Id, e => new List<LogDetection>());
        long minId = headers.Min(e => e.Id);
        long maxId = headers.Max(e => e.Id);

        using (var cmd = _connection.CreateCommand())
        {
            cmd.CommandText =
                """
                SELECT id, event_id, audio_hz, snr_db, classification, duration_ms, track_id, clip_path, source_key, family_id
                FROM detections
                WHERE event_id >= $min AND event_id <= $max
                ORDER BY event_id ASC, id ASC;
                """;
            cmd.Parameters.AddWithValue("$min", minId);
            cmd.Parameters.AddWithValue("$max", maxId);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                int sourceKey = reader.FieldCount > 8 && !reader.IsDBNull(8) ? reader.GetInt32(8) : 0;
                int? familyId = reader.FieldCount > 9 && !reader.IsDBNull(9) ? reader.GetInt32(9) : null;
                string? userLabel = sourceKey > 0 && labels.TryGetValue(sourceKey, out var lbl) ? lbl : null;
                var det = new LogDetection
                {
                    Id = reader.GetInt64(0),
                    EventId = reader.GetInt64(1),
                    AudioHz = reader.GetDouble(2),
                    SnrDb = reader.GetFloat(3),
                    Classification = reader.GetString(4),
                    DurationMs = reader.GetInt32(5),
                    TrackId = reader.GetInt32(6),
                    ClipPath = reader.FieldCount > 7 && !reader.IsDBNull(7) ? reader.GetString(7) : null,
                    SourceKey = sourceKey,
                    FamilyId = familyId,
                    UserLabel = userLabel,
                };
                if (byId.TryGetValue(det.EventId, out var list))
                {
                    list.Add(det);
                }
            }
        }

        return headers
            .Select(h => new LogEvent
            {
                Id = h.Id,
                Utc = h.Utc,
                RadioHz = h.RadioHz,
                Mode = h.Mode,
                InterfererCount = h.InterfererCount,
                Notes = h.Notes,
                ClipPath = h.ClipPath,
                Detections = byId[h.Id],
            })
            .ToList();
    }

    private Dictionary<int, string> LoadLabelMapUnlocked()
    {
        var map = new Dictionary<int, string>();
        using var cmd = _connection.CreateCommand();
        cmd.CommandText =
            """
            SELECT source_key, label FROM user_labels
            WHERE source_key IS NOT NULL AND source_key > 0
            ORDER BY id ASC;
            """;
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            map[reader.GetInt32(0)] = reader.GetString(1);
        }

        return map;
    }

    private static LogEvent ReadEventHeader(SqliteDataReader reader) =>
        new()
        {
            Id = reader.GetInt64(0),
            Utc = DateTimeOffset.Parse(reader.GetString(1), null, System.Globalization.DateTimeStyles.RoundtripKind),
            RadioHz = reader.GetInt64(2),
            Mode = reader.GetString(3),
            InterfererCount = reader.GetInt32(4),
            Notes = reader.IsDBNull(5) ? null : reader.GetString(5),
            ClipPath = reader.FieldCount > 6 && !reader.IsDBNull(6) ? reader.GetString(6) : null,
        };

    private void EnsureSchema()
    {
        using (var cmd = _connection.CreateCommand())
        {
            cmd.CommandText =
                """
                CREATE TABLE IF NOT EXISTS events (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    utc TEXT NOT NULL,
                    radio_hz INTEGER NOT NULL,
                    mode TEXT NOT NULL,
                    interferer_count INTEGER NOT NULL,
                    notes TEXT,
                    clip_path TEXT
                );

                CREATE TABLE IF NOT EXISTS detections (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    event_id INTEGER NOT NULL,
                    audio_hz REAL NOT NULL,
                    snr_db REAL NOT NULL,
                    classification TEXT NOT NULL,
                    duration_ms INTEGER NOT NULL,
                    track_id INTEGER NOT NULL,
                    clip_path TEXT,
                    source_key INTEGER NOT NULL DEFAULT 0,
                    family_id INTEGER,
                    FOREIGN KEY (event_id) REFERENCES events(id) ON DELETE CASCADE
                );

                CREATE TABLE IF NOT EXISTS user_labels (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    detection_id INTEGER,
                    source_key INTEGER,
                    label TEXT NOT NULL,
                    utc TEXT NOT NULL,
                    FOREIGN KEY (detection_id) REFERENCES detections(id) ON DELETE SET NULL
                );

                CREATE INDEX IF NOT EXISTS ix_events_utc ON events(utc);
                CREATE INDEX IF NOT EXISTS ix_detections_event_id ON detections(event_id);
                CREATE INDEX IF NOT EXISTS ix_user_labels_detection_id ON user_labels(detection_id);
                CREATE INDEX IF NOT EXISTS ix_user_labels_source_key ON user_labels(source_key);
                CREATE INDEX IF NOT EXISTS ix_detections_source_key ON detections(source_key);
                """;
            cmd.ExecuteNonQuery();
        }

        // Migrate older DBs that lack newer columns.
        EnsureColumn("events", "clip_path", "TEXT");
        EnsureColumn("detections", "clip_path", "TEXT");
        EnsureColumn("detections", "source_key", "INTEGER NOT NULL DEFAULT 0");
        EnsureColumn("detections", "family_id", "INTEGER");
        EnsureColumn("user_labels", "source_key", "INTEGER");
        EnsureUserLabelsDetectionIdNullable();
    }

    /// <summary>
    /// Legacy stub required <c>detection_id NOT NULL</c>; rebuild so source-only labels work.
    /// Safe when the table is empty (production observation: 0 rows) or rows already have source_key.
    /// </summary>
    private void EnsureUserLabelsDetectionIdNullable()
    {
        bool detectionIdNotNull = false;
        using (var probe = _connection.CreateCommand())
        {
            probe.CommandText = "PRAGMA table_info(user_labels);";
            using var reader = probe.ExecuteReader();
            while (reader.Read())
            {
                // cid, name, type, notnull, dflt_value, pk
                if (string.Equals(reader.GetString(1), "detection_id", StringComparison.OrdinalIgnoreCase)
                    && reader.GetInt32(3) == 1)
                {
                    detectionIdNotNull = true;
                    break;
                }
            }
        }

        if (!detectionIdNotNull)
        {
            return;
        }

        bool hasSourceKey = ColumnExists("user_labels", "source_key");
        using var tx = _connection.BeginTransaction();
        using (var rebuild = _connection.CreateCommand())
        {
            rebuild.Transaction = tx;
            rebuild.CommandText = hasSourceKey
                ? """
                  CREATE TABLE user_labels_new (
                      id INTEGER PRIMARY KEY AUTOINCREMENT,
                      detection_id INTEGER,
                      source_key INTEGER,
                      label TEXT NOT NULL,
                      utc TEXT NOT NULL,
                      FOREIGN KEY (detection_id) REFERENCES detections(id) ON DELETE SET NULL
                  );
                  INSERT INTO user_labels_new (id, detection_id, source_key, label, utc)
                  SELECT id, detection_id, source_key, label, utc FROM user_labels;
                  DROP TABLE user_labels;
                  ALTER TABLE user_labels_new RENAME TO user_labels;
                  CREATE INDEX IF NOT EXISTS ix_user_labels_detection_id ON user_labels(detection_id);
                  CREATE INDEX IF NOT EXISTS ix_user_labels_source_key ON user_labels(source_key);
                  """
                : """
                  CREATE TABLE user_labels_new (
                      id INTEGER PRIMARY KEY AUTOINCREMENT,
                      detection_id INTEGER,
                      source_key INTEGER,
                      label TEXT NOT NULL,
                      utc TEXT NOT NULL,
                      FOREIGN KEY (detection_id) REFERENCES detections(id) ON DELETE SET NULL
                  );
                  INSERT INTO user_labels_new (id, detection_id, label, utc)
                  SELECT id, detection_id, label, utc FROM user_labels;
                  DROP TABLE user_labels;
                  ALTER TABLE user_labels_new RENAME TO user_labels;
                  CREATE INDEX IF NOT EXISTS ix_user_labels_detection_id ON user_labels(detection_id);
                  CREATE INDEX IF NOT EXISTS ix_user_labels_source_key ON user_labels(source_key);
                  """;
            rebuild.ExecuteNonQuery();
        }

        tx.Commit();
    }

    private bool ColumnExists(string table, string column)
    {
        using var probe = _connection.CreateCommand();
        probe.CommandText = $"PRAGMA table_info({table});";
        using var reader = probe.ExecuteReader();
        while (reader.Read())
        {
            if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private void EnsureColumn(string table, string column, string typeSql)
    {
        if (ColumnExists(table, column))
        {
            return;
        }

        using var alter = _connection.CreateCommand();
        alter.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} {typeSql};";
        alter.ExecuteNonQuery();
    }
}
