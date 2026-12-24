namespace GlucoseDashboard.Importer;

public sealed record GlucoseReading(
    DateTime Time,
    int GlucoseMgdl,
    string RawValue,
    double? TrendRate,
    string? SourceDevice);

public sealed record Activity(
    DateTime Time,
    string Type,
    string? Subtype,
    double? CarbsG,
    double? InsulinUnits,
    int? DurationMin,
    string? Description,
    string Source);

public sealed class ParseResult
{
    public List<GlucoseReading> Readings { get; } = new();
    public List<Activity> Activities { get; } = new();
    public int RowsRead { get; set; }
    public int RowsRejected { get; set; }
    public List<string> Warnings { get; } = new();
}

public static class TimeFormat
{
    public const string Db = "yyyy-MM-dd HH:mm:ss";

    private static readonly string[] Accepted =
    {
        "yyyy-MM-ddTHH:mm:ss",
        "yyyy-MM-dd HH:mm:ss",
        "yyyy-MM-ddTHH:mm",
        "yyyy-MM-dd HH:mm",
        "M/d/yyyy H:mm",
        "M/d/yyyy h:mm tt",
        "M/d/yyyy H:mm:ss",
    };

    public static bool TryParse(string text, out DateTime value) =>
        DateTime.TryParseExact(text.Trim(), Accepted,
            System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out value);

    public static string ToDb(DateTime t) => t.ToString(Db, System.Globalization.CultureInfo.InvariantCulture);
}
