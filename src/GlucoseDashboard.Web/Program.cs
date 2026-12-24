using System.Text.Json;
using GlucoseDashboard.Web;

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = PathResolver.ContentRoot(),
});

builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    o.SerializerOptions.WriteIndented = false;
});

string dbPath = PathResolver.Resolve(builder.Configuration["DatabasePath"] ?? "data/glucose.db");
builder.Services.AddSingleton(new GlucoseRepository(dbPath));

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();

app.Logger.LogInformation("Using database {Db} (exists: {Exists})", dbPath, File.Exists(dbPath));

var api = app.MapGroup("/api").AddEndpointFilter(async (ctx, next) =>
{
    var repo = ctx.HttpContext.RequestServices.GetRequiredService<GlucoseRepository>();
    if (!repo.DatabaseExists)
        return Results.Problem(
            title: "No database yet",
            detail: $"Couldn't find {repo.DbPath}. Run the importer first: " +
                    "dotnet run --project src/GlucoseDashboard.Importer -- import <your-clarity-export.csv>",
            statusCode: 503);
    return await next(ctx);
});

DateRange RangeOf(HttpRequest req, GlucoseRepository repo) =>
    DateRange.Resolve(req.Query["from"], req.Query["to"], repo.FullRange());

api.MapGet("/range", (GlucoseRepository repo) => repo.FullRange());

api.MapGet("/summary", (HttpRequest req, GlucoseRepository repo) =>
{
    var range = RangeOf(req, repo);
    var row = repo.Query("summary", range).Single();
    return Analytics.Summary(row, range);
});

api.MapGet("/readings", (HttpRequest req, GlucoseRepository repo) =>
{
    var range = RangeOf(req, repo);
    return repo.Query("readings", range).Select(r => new object?[] { r["reading_time"], r["glucose_mgdl"] });
});

api.MapGet("/activities", (HttpRequest req, GlucoseRepository repo) =>
    repo.Query("activities", RangeOf(req, repo)));

api.MapGet("/daily", (HttpRequest req, GlucoseRepository repo) =>
    repo.Query("daily", RangeOf(req, repo)));

api.MapGet("/hourly", (HttpRequest req, GlucoseRepository repo) =>
{
    var range = RangeOf(req, repo);
    return Analytics.AddPercentiles(repo.Query("hourly_pattern", range), repo.Query("hourly_values", range));
});

api.MapGet("/heatmap", (HttpRequest req, GlucoseRepository repo) =>
    repo.Query("heatmap", RangeOf(req, repo)));

api.MapGet("/time-blocks", (HttpRequest req, GlucoseRepository repo) =>
    repo.Query("time_blocks", RangeOf(req, repo)));

api.MapGet("/events", (HttpRequest req, GlucoseRepository repo, string? type) =>
{
    var rows = repo.Query("events", RangeOf(req, repo));
    return type is "high" or "low" ? rows.Where(r => r.S("event_type") == type).ToList() : rows;
});

api.MapGet("/meals", (HttpRequest req, GlucoseRepository repo) =>
{
    var range = RangeOf(req, repo);
    return Analytics.Meals(repo.Query("meal_response", range), repo.Query("activities", range));
});

api.MapGet("/exercise", (HttpRequest req, GlucoseRepository repo) =>
    Analytics.Exercise(repo.Query("exercise_response", RangeOf(req, repo))));

api.MapGet("/insights", (HttpRequest req, GlucoseRepository repo) =>
{
    var range = RangeOf(req, repo);
    var hourly = Analytics.AddPercentiles(repo.Query("hourly_pattern", range), repo.Query("hourly_values", range));
    return Analytics.Insights(
        repo.Query("time_blocks", range),
        hourly,
        repo.Query("daily", range),
        repo.Query("events", range),
        Analytics.Meals(repo.Query("meal_response", range), repo.Query("activities", range)),
        Analytics.Exercise(repo.Query("exercise_response", range)));
});

app.Run();

static class PathResolver
{
    static string? RepoRoot()
    {
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
            for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
                if (File.Exists(Path.Combine(dir.FullName, "GlucoseDashboard.sln")))
                    return dir.FullName;
        return null;
    }

    public static string Resolve(string path)
    {
        if (Path.IsPathRooted(path)) return path;
        var root = RepoRoot();
        return root is null ? Path.GetFullPath(path) : Path.Combine(root, path);
    }

    public static string ContentRoot()
    {
        var root = RepoRoot();
        var candidates = new[]
        {
            Directory.GetCurrentDirectory(),
            AppContext.BaseDirectory,
            root is null ? null : Path.Combine(root, "src", "GlucoseDashboard.Web"),
        };
        return candidates.FirstOrDefault(c => c is not null && Directory.Exists(Path.Combine(c, "wwwroot")))
               ?? Directory.GetCurrentDirectory();
    }
}
