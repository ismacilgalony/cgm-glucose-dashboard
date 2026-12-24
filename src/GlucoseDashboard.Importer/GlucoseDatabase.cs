using Microsoft.Data.Sqlite;

namespace GlucoseDashboard.Importer;

public sealed class GlucoseDatabase : IDisposable
{
    private readonly SqliteConnection _conn;

    public GlucoseDatabase(string dbPath)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(dbPath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        _conn = new SqliteConnection($"Data Source={dbPath}");
        _conn.Open();
        Exec("PRAGMA journal_mode = WAL;");
    }

    public static string SqlPath(string fileName) =>
        Path.Combine(AppContext.BaseDirectory, "database", fileName);

    public void EnsureSchema() => Exec(File.ReadAllText(SqlPath("schema.sql")));

    public (long Highs, long Lows) DetectEvents()
    {
        Exec(File.ReadAllText(SqlPath("detect_events.sql")));
        return (Scalar("SELECT COUNT(*) FROM glucose_events WHERE event_type = 'high'"),
                Scalar("SELECT COUNT(*) FROM glucose_events WHERE event_type = 'low'"));
    }

    public sealed record ImportCounts(int ReadingsInserted, int DuplicatesSkipped, int ActivitiesInserted);

    public ImportCounts Import(string fileName, ParseResult data)
    {
        using var tx = _conn.BeginTransaction();

        long runId;
        using (var run = _conn.CreateCommand())
        {
            run.Transaction = tx;
            run.CommandText = "INSERT INTO import_runs (file_name, rows_read, rows_rejected) VALUES (@f, @n, @r) RETURNING id;";
            run.Parameters.AddWithValue("@f", fileName);
            run.Parameters.AddWithValue("@n", data.RowsRead);
            run.Parameters.AddWithValue("@r", data.RowsRejected);
            runId = (long)run.ExecuteScalar()!;
        }

        int inserted = 0;
        using (var cmd = _conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT OR IGNORE INTO glucose_readings
                    (reading_time, glucose_mgdl, raw_value, trend_rate, source_device, import_run_id)
                VALUES (@t, @g, @raw, @rate, @dev, @run);
                """;
            var pT = cmd.Parameters.AddWithValue("@t", "");
            var pG = cmd.Parameters.AddWithValue("@g", 0);
            var pRaw = cmd.Parameters.AddWithValue("@raw", "");
            var pRate = cmd.Parameters.AddWithValue("@rate", DBNull.Value);
            var pDev = cmd.Parameters.AddWithValue("@dev", DBNull.Value);
            cmd.Parameters.AddWithValue("@run", runId);

            foreach (var r in data.Readings)
            {
                pT.Value = TimeFormat.ToDb(r.Time);
                pG.Value = r.GlucoseMgdl;
                pRaw.Value = r.RawValue;
                pRate.Value = (object?)r.TrendRate ?? DBNull.Value;
                pDev.Value = (object?)r.SourceDevice ?? DBNull.Value;
                inserted += cmd.ExecuteNonQuery();
            }
        }

        int activities = 0;
        using (var cmd = _conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT OR IGNORE INTO activity_log
                    (event_time, event_type, subtype, carbs_g, insulin_units, duration_min, description, source, import_run_id)
                VALUES (@t, @type, @sub, @carbs, @ins, @dur, @desc, @src, @run)
                ON CONFLICT (event_time, event_type) DO UPDATE SET
                    subtype       = COALESCE(activity_log.subtype,       excluded.subtype),
                    carbs_g       = COALESCE(activity_log.carbs_g,       excluded.carbs_g),
                    insulin_units = COALESCE(activity_log.insulin_units, excluded.insulin_units),
                    duration_min  = COALESCE(activity_log.duration_min,  excluded.duration_min),
                    description   = COALESCE(activity_log.description,   excluded.description)
                WHERE (activity_log.subtype       IS NULL AND excluded.subtype       IS NOT NULL)
                   OR (activity_log.carbs_g       IS NULL AND excluded.carbs_g       IS NOT NULL)
                   OR (activity_log.insulin_units IS NULL AND excluded.insulin_units IS NOT NULL)
                   OR (activity_log.duration_min  IS NULL AND excluded.duration_min  IS NOT NULL)
                   OR (activity_log.description   IS NULL AND excluded.description   IS NOT NULL);
                """;
            var pT = cmd.Parameters.AddWithValue("@t", "");
            var pType = cmd.Parameters.AddWithValue("@type", "");
            var pSub = cmd.Parameters.AddWithValue("@sub", DBNull.Value);
            var pCarbs = cmd.Parameters.AddWithValue("@carbs", DBNull.Value);
            var pIns = cmd.Parameters.AddWithValue("@ins", DBNull.Value);
            var pDur = cmd.Parameters.AddWithValue("@dur", DBNull.Value);
            var pDesc = cmd.Parameters.AddWithValue("@desc", DBNull.Value);
            var pSrc = cmd.Parameters.AddWithValue("@src", "");
            cmd.Parameters.AddWithValue("@run", runId);

            foreach (var a in data.Activities)
            {
                pT.Value = TimeFormat.ToDb(a.Time);
                pType.Value = a.Type;
                pSub.Value = (object?)a.Subtype ?? DBNull.Value;
                pCarbs.Value = (object?)a.CarbsG ?? DBNull.Value;
                pIns.Value = (object?)a.InsulinUnits ?? DBNull.Value;
                pDur.Value = (object?)a.DurationMin ?? DBNull.Value;
                pDesc.Value = (object?)a.Description ?? DBNull.Value;
                pSrc.Value = a.Source;
                activities += cmd.ExecuteNonQuery();
            }
        }

        var counts = new ImportCounts(inserted, data.Readings.Count - inserted, activities);

        using (var upd = _conn.CreateCommand())
        {
            upd.Transaction = tx;
            upd.CommandText = """
                UPDATE import_runs
                   SET readings_inserted = @i, duplicates_skipped = @d, activities_inserted = @a
                 WHERE id = @id;
                """;
            upd.Parameters.AddWithValue("@i", counts.ReadingsInserted);
            upd.Parameters.AddWithValue("@d", counts.DuplicatesSkipped);
            upd.Parameters.AddWithValue("@a", counts.ActivitiesInserted);
            upd.Parameters.AddWithValue("@id", runId);
            upd.ExecuteNonQuery();
        }

        tx.Commit();
        return counts;
    }

    public IReadOnlyList<(string Label, string Value)> Stats()
    {
        var list = new List<(string, string)>();
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = """
            SELECT
                COUNT(*),
                COALESCE(MIN(reading_time), '-'),
                COALESCE(MAX(reading_time), '-'),
                COALESCE(ROUND(AVG(glucose_mgdl), 1), 0),
                COALESCE(ROUND(100.0 * SUM(glucose_mgdl BETWEEN 70 AND 180) / COUNT(*), 1), 0)
            FROM glucose_readings;
            """;
        using var rdr = cmd.ExecuteReader();
        if (rdr.Read())
        {
            list.Add(("Readings in database", rdr.GetInt64(0).ToString("N0")));
            list.Add(("First reading", rdr.GetString(1)));
            list.Add(("Last reading", rdr.GetString(2)));
            list.Add(("Average glucose", $"{rdr.GetDouble(3)} mg/dL"));
            list.Add(("Time in range (70-180)", $"{rdr.GetDouble(4)}%"));
        }
        list.Add(("Meals logged", Scalar("SELECT COUNT(*) FROM activity_log WHERE event_type = 'meal'").ToString("N0")));
        list.Add(("Exercise sessions", Scalar("SELECT COUNT(*) FROM activity_log WHERE event_type = 'exercise'").ToString("N0")));
        list.Add(("High events (>180, 15+ min)", Scalar("SELECT COUNT(*) FROM glucose_events WHERE event_type = 'high'").ToString("N0")));
        list.Add(("Low events (<70, 15+ min)", Scalar("SELECT COUNT(*) FROM glucose_events WHERE event_type = 'low'").ToString("N0")));
        return list;
    }

    private void Exec(string sql)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private long Scalar(string sql)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    public void Dispose() => _conn.Dispose();
}
