namespace GlucoseDashboard.Importer;

public static class ActivityLogParser
{
    private static readonly HashSet<string> Types = new(StringComparer.OrdinalIgnoreCase)
        { "meal", "exercise", "insulin", "note" };

    public static ParseResult Parse(string path)
    {
        using var reader = new StreamReader(path);
        var result = new ParseResult();
        using var rows = CsvReader.ReadRows(reader).GetEnumerator();
        if (!rows.MoveNext()) return result;

        var header = rows.Current.Select(h => h.Trim().ToLowerInvariant()).ToArray();
        int Col(string name) => Array.IndexOf(header, name);
        int cTime = Col("timestamp"), cType = Col("type"), cSub = Col("subtype"),
            cDesc = Col("description"), cCarbs = Col("carbs_g"), cDur = Col("duration_min");

        if (cTime < 0 || cType < 0)
            throw new InvalidDataException("Activity log needs at least 'timestamp' and 'type' columns.");

        while (rows.MoveNext())
        {
            var row = rows.Current;
            string Get(int i) => i >= 0 && i < row.Length ? row[i].Trim() : "";
            result.RowsRead++;

            string type = Get(cType).ToLowerInvariant();
            if (!TimeFormat.TryParse(Get(cTime), out var time) || !Types.Contains(type))
            {
                result.RowsRejected++;
                if (result.Warnings.Count < 20)
                    result.Warnings.Add($"log row {result.RowsRead}: bad timestamp or type ('{Get(cTime)}', '{Get(cType)}')");
                continue;
            }

            result.Activities.Add(new Activity(
                time, type,
                ClarityCsvParser.NullIfEmpty(Get(cSub)),
                ClarityCsvParser.ParseDouble(Get(cCarbs)),
                null,
                ClarityCsvParser.ParseDuration(Get(cDur)),
                ClarityCsvParser.NullIfEmpty(Get(cDesc)),
                "log"));
        }
        return result;
    }
}
