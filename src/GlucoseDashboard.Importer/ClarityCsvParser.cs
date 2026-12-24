using System.Globalization;

namespace GlucoseDashboard.Importer;

public static class ClarityCsvParser
{
    private const int LowSentinel = 39;
    private const int HighSentinel = 401;

    public static ParseResult Parse(string path)
    {
        using var reader = new StreamReader(path);
        return Parse(reader);
    }

    public static ParseResult Parse(TextReader reader)
    {
        var result = new ParseResult();
        using var rows = CsvReader.ReadRows(reader).GetEnumerator();

        if (!rows.MoveNext())
            throw new InvalidDataException("The file is empty.");

        var header = rows.Current.Select(h => h.Trim()).ToArray();
        int Col(string startsWith) =>
            Array.FindIndex(header, h => h.StartsWith(startsWith, StringComparison.OrdinalIgnoreCase));

        int cTime = Col("Timestamp");
        int cType = Col("Event Type");
        int cSubtype = Col("Event Subtype");
        int cDevice = Col("Source Device ID");
        int cGlucose = Col("Glucose Value");
        int cInsulin = Col("Insulin Value");
        int cCarbs = Col("Carb Value");
        int cDuration = Col("Duration");
        int cRate = Col("Glucose Rate of Change");

        if (cTime < 0 || cType < 0 || cGlucose < 0)
            throw new InvalidDataException(
                "This doesn't look like a Dexcom Clarity export: expected 'Timestamp', 'Event Type' " +
                "and 'Glucose Value' columns. Header was: " + string.Join(", ", header));

        while (rows.MoveNext())
        {
            var row = rows.Current;
            string Get(int i) => i >= 0 && i < row.Length ? row[i].Trim() : "";

            string type = Get(cType);
            string timeText = Get(cTime);

            if (timeText.Length == 0) continue;
            result.RowsRead++;

            if (!TimeFormat.TryParse(timeText, out var time))
            {
                Reject(result, $"bad timestamp '{timeText}'");
                continue;
            }

            switch (type.ToUpperInvariant())
            {
                case "EGV":
                {
                    string raw = Get(cGlucose);
                    int? value = raw.ToUpperInvariant() switch
                    {
                        "LOW" => LowSentinel,
                        "HIGH" => HighSentinel,
                        _ => int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null,
                    };
                    if (value is null || value < LowSentinel || value > HighSentinel)
                    {
                        Reject(result, $"bad glucose value '{raw}' at {timeText}");
                        continue;
                    }
                    result.Readings.Add(new GlucoseReading(
                        time, value.Value, raw, ParseDouble(Get(cRate)), NullIfEmpty(Get(cDevice))));
                    break;
                }
                case "CARBS":
                    result.Activities.Add(new Activity(time, "meal", null,
                        ParseDouble(Get(cCarbs)), null, null, null, "dexcom"));
                    break;

                case "EXERCISE":
                    result.Activities.Add(new Activity(time, "exercise", NullIfEmpty(Get(cSubtype)),
                        null, null, ParseDuration(Get(cDuration)), null, "dexcom"));
                    break;

                case "INSULIN":
                    result.Activities.Add(new Activity(time, "insulin", NullIfEmpty(Get(cSubtype)),
                        null, ParseDouble(Get(cInsulin)), null, null, "dexcom"));
                    break;

                default:
                    break;
            }
        }

        return result;
    }

    private static void Reject(ParseResult r, string why)
    {
        r.RowsRejected++;
        if (r.Warnings.Count < 20) r.Warnings.Add(why);
    }

    internal static string? NullIfEmpty(string s) => string.IsNullOrWhiteSpace(s) ? null : s;

    internal static double? ParseDouble(string s) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;

    internal static int? ParseDuration(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        if (TimeSpan.TryParse(s, CultureInfo.InvariantCulture, out var ts) && s.Contains(':'))
            return (int)Math.Round(ts.TotalMinutes);
        return int.TryParse(s, out var m) ? m : null;
    }
}
