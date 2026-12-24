using System.Diagnostics;
using GlucoseDashboard.Importer;

const string DefaultDb = "data/glucose.db";

if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
{
    PrintUsage();
    return 0;
}

var command = args[0].ToLowerInvariant();
var options = ParseOptions(args.Skip(1).ToArray(), out var positional);
string dbPath = RepoPath(options.GetValueOrDefault("db", DefaultDb));

try
{
    switch (command)
    {
        case "import":
        {
            if (positional.Count == 0 && !options.ContainsKey("log"))
            {
                Console.Error.WriteLine("import: give the path to your Dexcom Clarity CSV export.");
                return 2;
            }

            var sw = Stopwatch.StartNew();
            using var db = new GlucoseDatabase(dbPath);
            db.EnsureSchema();

            foreach (var file in positional)
            {
                Console.WriteLine($"Reading {file} ...");
                var parsed = ClarityCsvParser.Parse(file);
                var counts = db.Import(Path.GetFileName(file), parsed);
                Report(parsed, counts);
            }

            if (options.TryGetValue("log", out var logPath))
            {
                Console.WriteLine($"Reading activity log {logPath} ...");
                var parsed = ActivityLogParser.Parse(logPath);
                var counts = db.Import(Path.GetFileName(logPath), parsed);
                Report(parsed, counts);
            }

            var (highs, lows) = db.DetectEvents();
            Console.WriteLine($"Event detection: {highs} high events, {lows} low events.");
            Console.WriteLine($"Done in {sw.Elapsed.TotalSeconds:0.00}s -> {Path.GetFullPath(dbPath)}");
            Console.WriteLine();
            PrintStats(db);
            return 0;
        }

        case "detect":
        {
            using var db = new GlucoseDatabase(dbPath);
            db.EnsureSchema();
            var (highs, lows) = db.DetectEvents();
            Console.WriteLine($"Event detection: {highs} high events, {lows} low events.");
            return 0;
        }

        case "stats":
        {
            if (!File.Exists(dbPath)) { Console.Error.WriteLine($"No database at {dbPath}. Run 'import' first."); return 1; }
            using var db = new GlucoseDatabase(dbPath);
            PrintStats(db);
            return 0;
        }

        case "sample":
        {
            string outDir = options.GetValueOrDefault("out", "data/sample");
            int days = int.Parse(options.GetValueOrDefault("days", "60"));
            int seed = int.Parse(options.GetValueOrDefault("seed", "7"));
            var end = DateTime.Parse(options.GetValueOrDefault("end", "2026-11-30"));

            Directory.CreateDirectory(outDir);
            string clarity = Path.Combine(outDir, "sample_clarity_export.csv");
            string log = Path.Combine(outDir, "sample_activity_log.csv");
            var (readings, meals, workouts) = SampleDataGenerator.Generate(clarity, log, end, days, seed);

            Console.WriteLine($"Wrote SYNTHETIC data: {readings:N0} readings, {meals} meals, {workouts} workouts over {days} days.");
            Console.WriteLine($"  {clarity}");
            Console.WriteLine($"  {log}");
            Console.WriteLine();
            Console.WriteLine($"Load it with:  cgm-import import {clarity} --log {log}");
            return 0;
        }

        default:
            Console.Error.WriteLine($"Unknown command '{command}'.");
            PrintUsage();
            return 2;
    }
}
catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
                              or FormatException or Microsoft.Data.Sqlite.SqliteException)
{
    Console.Error.WriteLine($"Error: {ex.Message}");
    return 1;
}

static void Report(ParseResult parsed, GlucoseDatabase.ImportCounts counts)
{
    Console.WriteLine($"  rows read:            {parsed.RowsRead:N0}");
    Console.WriteLine($"  readings inserted:    {counts.ReadingsInserted:N0}");
    if (counts.DuplicatesSkipped > 0)
        Console.WriteLine($"  duplicates skipped:   {counts.DuplicatesSkipped:N0}  (already in the database)");
    Console.WriteLine($"  activities new/merged: {counts.ActivitiesInserted:N0}  (meals, exercise, insulin)");
    if (parsed.RowsRejected > 0)
    {
        Console.WriteLine($"  rows rejected:        {parsed.RowsRejected:N0}");
        foreach (var w in parsed.Warnings) Console.WriteLine($"    - {w}");
    }
}

static void PrintStats(GlucoseDatabase db)
{
    foreach (var (label, value) in db.Stats())
        Console.WriteLine($"  {label,-30} {value}");
}

static string RepoPath(string path)
{
    if (Path.IsPathRooted(path)) return path;
    foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "GlucoseDashboard.sln")))
                return Path.Combine(dir.FullName, path);
    return Path.GetFullPath(path);
}

static Dictionary<string, string> ParseOptions(string[] a, out List<string> positional)
{
    var opts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    positional = new List<string>();
    for (int i = 0; i < a.Length; i++)
    {
        if (a[i].StartsWith("--") && i + 1 < a.Length) opts[a[i][2..]] = a[++i];
        else positional.Add(a[i]);
    }
    return opts;
}

static void PrintUsage()
{
    Console.WriteLine("""
        cgm-import - load Dexcom Clarity CSV exports into SQLite

        Usage (run from the repository root):
          dotnet run --project src/GlucoseDashboard.Importer -- import <export.csv> [--log activity_log.csv] [--db data/glucose.db]
          dotnet run --project src/GlucoseDashboard.Importer -- detect [--db data/glucose.db]
          dotnet run --project src/GlucoseDashboard.Importer -- stats  [--db data/glucose.db]
          dotnet run --project src/GlucoseDashboard.Importer -- sample [--out data/sample] [--days 60] [--seed 7]
        """);
}
