namespace GlucoseDashboard.Web;

public static class Analytics
{
    public static object Summary(Dictionary<string, object?> s, DateRange range)
    {
        double n = s.D("reading_count");
        double mean = s.D("mean_mgdl");
        double sd = n > 1 ? Math.Sqrt(Math.Max(0, s.D("mean_sq") - mean * mean)) : 0;
        double days = s.D("days_covered");
        double Pct(string k) => n == 0 ? 0 : Math.Round(100.0 * s.D(k) / n, 1);

        return new
        {
            range.From,
            range.To,
            readingCount = (long)n,
            firstReading = s.S("first_reading"),
            lastReading = s.S("last_reading"),
            daysCovered = (int)days,
            sensorActivePct = days == 0 ? 0 : Math.Round(100.0 * n / (days * 288), 1),
            meanMgdl = Math.Round(mean, 1),
            sdMgdl = Math.Round(sd, 1),
            cvPct = mean == 0 ? 0 : Math.Round(100 * sd / mean, 1),
            gmiPct = mean == 0 ? 0 : Math.Round(3.31 + 0.02392 * mean, 1),
            minMgdl = s.N("min_mgdl"),
            maxMgdl = s.N("max_mgdl"),
            timeInRange = new
            {
                veryLow = Pct("n_very_low"),
                low = Pct("n_low"),
                inRange = Pct("n_in_range"),
                high = Pct("n_high"),
                veryHigh = Pct("n_very_high"),
            },
            highEvents = (long)s.D("high_events"),
            lowEvents = (long)s.D("low_events"),
        };
    }

    public static List<Dictionary<string, object?>> AddPercentiles(
        List<Dictionary<string, object?>> hourly, List<Dictionary<string, object?>> values)
    {
        var byHour = values
            .GroupBy(v => (int)v.D("hour_of_day"))
            .ToDictionary(g => g.Key, g => g.Select(v => v.D("glucose_mgdl")).ToArray());

        foreach (var row in hourly)
        {
            if (!byHour.TryGetValue((int)row.D("hour_of_day"), out var sorted)) continue;
            row["p10"] = Percentile(sorted, 0.10);
            row["p25"] = Percentile(sorted, 0.25);
            row["p50"] = Percentile(sorted, 0.50);
            row["p75"] = Percentile(sorted, 0.75);
            row["p90"] = Percentile(sorted, 0.90);
        }
        return hourly;
    }

    public static double Percentile(double[] sorted, double p)
    {
        if (sorted.Length == 0) return 0;
        double pos = (sorted.Length - 1) * p;
        int lo = (int)Math.Floor(pos), hi = (int)Math.Ceiling(pos);
        return Math.Round(sorted[lo] + (sorted[hi] - sorted[lo]) * (pos - lo), 1);
    }

    public sealed record MealSlotStat(string Slot, int Meals, double? AvgCarbs, double? AvgRise, double? AvgPeak, double? AvgMinutesToPeak, double PctWentHigh);
    public sealed record FoodStat(string Food, int Times, double? AvgCarbs, double? AvgRise, double? AvgPeak);
    public sealed record MealGroup(int Meals, double? AvgRise);
    public sealed record ExerciseAfterMeal(MealGroup WithExercise, MealGroup WithoutExercise);
    public sealed record MealsResult(List<MealSlotStat> BySlot, List<FoodStat> BiggestSpikes, ExerciseAfterMeal ExerciseAfterMeal, List<Dictionary<string, object?>> Meals);
    public sealed record IntensityStat(string Intensity, int Sessions, double? AvgMinutes, double? AvgChangeDuring, double? AvgDropTo6hLow, double PctFollowedByLow);
    public sealed record ExerciseResult(List<IntensityStat> ByIntensity, List<Dictionary<string, object?>> Sessions);

    public static MealsResult Meals(List<Dictionary<string, object?>> meals, List<Dictionary<string, object?>> activities)
    {
        string[] order = { "breakfast", "lunch", "dinner", "snack" };

        var bySlot = meals
            .GroupBy(m => m.S("meal_slot").ToLowerInvariant())
            .OrderBy(g => Array.IndexOf(order, g.Key) is var i && i < 0 ? 99 : i)
            .Select(g => new MealSlotStat(
                g.Key,
                g.Count(),
                Avg(g.Select(m => m.N("carbs_g"))),
                Avg(g.Select(m => m.N("rise_mgdl"))),
                Avg(g.Select(m => m.N("peak_mgdl"))),
                Avg(g.Select(m => m.N("minutes_to_peak"))),
                Math.Round(100.0 * g.Count(m => m.D("went_high") == 1) / g.Count(), 1)))
            .ToList();

        var biggestSpikes = meals
            .Where(m => m.S("description").Length > 0)
            .GroupBy(m => m.S("description"))
            .Where(g => g.Count() >= 2)
            .Select(g => new FoodStat(
                g.Key,
                g.Count(),
                Avg(g.Select(m => m.N("carbs_g"))),
                Avg(g.Select(m => m.N("rise_mgdl"))),
                Avg(g.Select(m => m.N("peak_mgdl")))))
            .OrderByDescending(x => x.AvgRise)
            .ToList();

        var exerciseTimes = activities
            .Where(a => a.S("event_type") == "exercise")
            .Select(a => DateTime.Parse(a.S("event_time")))
            .ToList();

        bool ActiveAfter(Dictionary<string, object?> m)
        {
            var t = DateTime.Parse(m.S("event_time"));
            return exerciseTimes.Any(e => e > t && e <= t.AddMinutes(90));
        }

        var active = meals.Where(ActiveAfter).ToList();
        var inactive = meals.Where(m => !ActiveAfter(m)).ToList();

        return new MealsResult(
            bySlot,
            biggestSpikes,
            new ExerciseAfterMeal(
                new MealGroup(active.Count, Avg(active.Select(m => m.N("rise_mgdl")))),
                new MealGroup(inactive.Count, Avg(inactive.Select(m => m.N("rise_mgdl"))))),
            meals);
    }

    public static ExerciseResult Exercise(List<Dictionary<string, object?>> sessions)
    {
        string[] order = { "Light", "Medium", "Heavy" };
        var byIntensity = sessions
            .GroupBy(s => s.S("intensity").Length > 0 ? s.S("intensity") : "Unspecified")
            .OrderBy(g => Array.IndexOf(order, g.Key) is var i && i < 0 ? 99 : i)
            .Select(g => new IntensityStat(
                g.Key,
                g.Count(),
                Avg(g.Select(s => s.N("duration_min"))),
                Avg(g.Select(s => s.N("end_mgdl") - s.N("start_mgdl"))),
                Avg(g.Select(s => s.N("start_mgdl") - s.N("min_6h_mgdl"))),
                Math.Round(100.0 * g.Count(s => s.D("low_after") == 1) / g.Count(), 1)))
            .ToList();

        return new ExerciseResult(byIntensity, sessions);
    }

    public static List<string> Insights(
        List<Dictionary<string, object?>> blocks,
        List<Dictionary<string, object?>> hourly,
        List<Dictionary<string, object?>> daily,
        List<Dictionary<string, object?>> events,
        MealsResult meals,
        ExerciseResult exercise)
    {
        var list = new List<string>();
        if (blocks.Count == 0) return list;

        var worst = blocks.MinBy(b => b.D("pct_in_range"))!;
        var best = blocks.MaxBy(b => b.D("pct_in_range"))!;
        list.Add($"{Label(worst)} is the hardest part of the day: {worst.D("pct_in_range")}% time in range " +
                 $"(avg {worst.D("mean_mgdl")} mg/dL) vs {best.D("pct_in_range")}% during {Label(best).ToLowerInvariant()}.");

        var highHour = hourly.MaxBy(h => h.D("pct_high"));
        if (highHour is not null && highHour.D("pct_high") > 0)
            list.Add($"Highs cluster around {Hour((int)highHour.D("hour_of_day"))}: {highHour.D("pct_high")}% of readings in that hour are above 180.");

        var lowHour = hourly.MaxBy(h => h.D("pct_low"));
        if (lowHour is not null && lowHour.D("pct_low") > 0)
            list.Add($"Lows are most likely around {Hour((int)lowHour.D("hour_of_day"))} ({lowHour.D("pct_low")}% of readings below 70).");

        var h3 = hourly.FirstOrDefault(h => (int)h.D("hour_of_day") == 3);
        var h7 = hourly.FirstOrDefault(h => (int)h.D("hour_of_day") == 7);
        if (h3 is not null && h7 is not null && h7.D("p50") - h3.D("p50") >= 15)
            list.Add($"Possible dawn phenomenon: median glucose rises from {h3.D("p50")} at 3am to {h7.D("p50")} at 7am, before breakfast for most days.");

        var topSlot = meals.BySlot.Where(s => s.AvgRise.HasValue).MaxBy(s => s.AvgRise);
        if (topSlot is not null)
            list.Add($"{Cap(topSlot.Slot)} causes the biggest spikes: +{topSlot.AvgRise} mg/dL on average, peaking ~{topSlot.AvgMinutesToPeak:0} min after eating; {topSlot.PctWentHigh}% of {topSlot.Slot}s went above 180.");

        var spikes = meals.BiggestSpikes.Take(3).ToList();
        if (spikes.Count > 0)
            list.Add("Biggest spikers: " + string.Join(", ", spikes.Select(s => $"{s.Food} (+{s.AvgRise})")) + ".");

        var with = meals.ExerciseAfterMeal.WithExercise;
        var without = meals.ExerciseAfterMeal.WithoutExercise;
        if (with.Meals >= 5 && without.Meals >= 5 && with.AvgRise is double wr && without.AvgRise is double nr)
            list.Add(wr < nr
                ? $"Moving within 90 min of eating helped: post-meal rise was +{wr} vs +{nr} mg/dL without exercise ({with.Meals} vs {without.Meals} meals)."
                : $"Exercise within 90 min of a meal didn't lower the post-meal rise in this data (+{wr} vs +{nr} mg/dL)."); 

        var lows = events.Where(e => e.S("event_type") == "low").ToList();
        if (lows.Count > 0)
        {
            int afterExercise = lows.Count(e => e.S("prior_exercise_time").Length > 0);
            list.Add($"{afterExercise} of {lows.Count} low events ({Math.Round(100.0 * afterExercise / lows.Count)}%) started within 6 hours after exercise.");
        }

        foreach (var x in exercise.ByIntensity.Where(x => x.Sessions >= 3))
            list.Add($"{x.Intensity} exercise ({x.Sessions} sessions, ~{x.AvgMinutes} min): glucose changed {Signed(x.AvgChangeDuring)} mg/dL during the workout; {x.PctFollowedByLow}% were followed by a low within 6 h.");

        var highs = events.Where(e => e.S("event_type") == "high").ToList();
        if (highs.Count > 0)
        {
            int afterMeal = highs.Count(e => e.S("prior_meal_time").Length > 0);
            list.Add($"{afterMeal} of {highs.Count} high events ({Math.Round(100.0 * afterMeal / highs.Count)}%) began within 3 hours of a logged meal.");
        }

        if (daily.Count >= 7)
        {
            bool IsWeekend(Dictionary<string, object?> d) =>
                DateTime.Parse(d.S("reading_date")).DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
            var we = daily.Where(IsWeekend).ToList();
            var wd = daily.Where(d => !IsWeekend(d)).ToList();
            if (we.Count > 0 && wd.Count > 0)
            {
                double weTir = Math.Round(we.Average(d => d.D("pct_in_range")), 1);
                double wdTir = Math.Round(wd.Average(d => d.D("pct_in_range")), 1);
                list.Add($"Weekdays average {wdTir}% time in range vs {weTir}% on weekends.");
            }
        }

        return list;
    }

    private static double? Avg(IEnumerable<double?> xs)
    {
        var v = xs.Where(x => x.HasValue).Select(x => x!.Value).ToList();
        return v.Count == 0 ? null : Math.Round(v.Average(), 1);
    }

    private static string Label(Dictionary<string, object?> block) => block.S("time_block").Split(" (")[0];
    private static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
    private static string Signed(double? v) => v is null ? "n/a" : v >= 0 ? $"+{v}" : $"{v}";
    private static string Hour(int h) => h switch { 0 => "12am", 12 => "12pm", < 12 => $"{h}am", _ => $"{h - 12}pm" };
}
