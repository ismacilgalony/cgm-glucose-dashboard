using System.Collections.Concurrent;
using Microsoft.Data.Sqlite;

namespace GlucoseDashboard.Web;

public sealed class GlucoseRepository
{
    private readonly string _connectionString;
    private readonly ConcurrentDictionary<string, string> _sqlCache = new();

    public GlucoseRepository(string dbPath)
    {
        DbPath = dbPath;
        _connectionString = $"Data Source={dbPath};Mode=ReadOnly";
    }

    public string DbPath { get; }
    public bool DatabaseExists => File.Exists(DbPath);

    public List<Dictionary<string, object?>> Query(string queryName, DateRange range)
    {
        string sql = _sqlCache.GetOrAdd(queryName, name =>
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "database", "queries", name + ".sql")));
        return Run(sql, ("@from", range.From), ("@to", range.To));
    }

    public List<Dictionary<string, object?>> Run(string sql, params (string Name, object Value)[] parameters)
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters) cmd.Parameters.AddWithValue(name, value);

        var rows = new List<Dictionary<string, object?>>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var row = new Dictionary<string, object?>(reader.FieldCount);
            for (int i = 0; i < reader.FieldCount; i++)
                row[reader.GetName(i)] = reader.IsDBNull(i) ? null : reader.GetValue(i);
            rows.Add(row);
        }
        return rows;
    }

    public DateRange FullRange()
    {
        var row = Run("SELECT date(MIN(reading_time)) AS f, date(MAX(reading_time)) AS t FROM glucose_readings").FirstOrDefault();
        var from = row?["f"] as string;
        var to = row?["t"] as string;
        return from is null || to is null ? new DateRange("1970-01-01", "1970-01-01") : new DateRange(from, to);
    }
}

public sealed record DateRange(string From, string To)
{
    public static DateRange Resolve(string? from, string? to, DateRange full)
    {
        static string? Clean(string? s) =>
            DateOnly.TryParseExact(s, "yyyy-MM-dd", out var d) ? d.ToString("yyyy-MM-dd") : null;

        var f = Clean(from) ?? full.From;
        var t = Clean(to) ?? full.To;
        return string.CompareOrdinal(f, t) <= 0 ? new DateRange(f, t) : new DateRange(t, f);
    }
}

public static class RowExtensions
{
    public static double D(this Dictionary<string, object?> row, string key) =>
        row.TryGetValue(key, out var v) && v is not null ? Convert.ToDouble(v) : 0;

    public static double? N(this Dictionary<string, object?> row, string key) =>
        row.TryGetValue(key, out var v) && v is not null ? Convert.ToDouble(v) : null;

    public static string S(this Dictionary<string, object?> row, string key) =>
        row.TryGetValue(key, out var v) && v is not null ? Convert.ToString(v) ?? "" : "";
}
