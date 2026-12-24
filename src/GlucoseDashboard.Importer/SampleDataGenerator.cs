using System.Globalization;
using System.Text;

namespace GlucoseDashboard.Importer;

public static class SampleDataGenerator
{
    private sealed record MealPlan(DateTime Time, string Slot, double Carbs, string Description, double Sensitivity, double PeakMin);
    private sealed record WorkoutPlan(DateTime Time, string Intensity, int Minutes, string Description, double Drop);

    private static readonly (string Name, int Carbs)[] Breakfasts =
    {
        ("Oatmeal with banana", 55), ("Greek yogurt + granola", 40), ("Eggs and toast", 30),
        ("Bagel with cream cheese", 60), ("Smoothie", 50), ("Pancakes", 75), ("Veggie omelette", 10),
    };
    private static readonly (string Name, int Carbs)[] Lunches =
    {
        ("Turkey sandwich", 45), ("Chicken burrito bowl", 70), ("Salad with chicken", 20),
        ("Leftover pasta", 65), ("Sushi rolls", 75), ("Soup and crackers", 35), ("Poke bowl", 60),
    };
    private static readonly (string Name, int Carbs)[] Dinners =
    {
        ("Salmon, rice, broccoli", 55), ("Spaghetti", 85), ("Steak and potatoes", 50),
        ("Chicken stir fry", 60), ("Tacos", 65), ("Burger and fries", 90), ("Chili", 40),
    };
    private static readonly (string Name, int Carbs)[] WeekendDinners =
    {
        ("Pizza", 105), ("Pad thai", 95), ("Burger and fries", 90), ("Enchiladas", 80),
    };
    private static readonly (string Name, int Carbs)[] Snacks =
    {
        ("Apple + peanut butter", 25), ("Granola bar", 28), ("Chips", 20), ("Ice cream", 35), ("Crackers and cheese", 18),
    };

    public static (int Readings, int Meals, int Workouts) Generate(
        string clarityPath, string logPath, DateTime endDate, int days, int seed)
    {
        var rng = new Random(seed);
        var start = endDate.Date.AddDays(-days + 1);
        var end = endDate.Date.AddDays(1);

        var meals = PlanMeals(rng, start, days);
        var workouts = PlanWorkouts(rng, start, days);
        var gaps = PlanGaps(rng, start, end);

        var clarity = new StringBuilder();
        clarity.AppendLine("Index,Timestamp (YYYY-MM-DDThh:mm:ss),Event Type,Event Subtype,Patient Info,Device Info,Source Device ID,Glucose Value (mg/dL),Insulin Value (u),Carb Value (grams),Duration (hh:mm:ss),Glucose Rate of Change (mg/dL/min),Transmitter Time (Long Integer),Transmitter ID");
        int index = 1;
        void Line(string ts, string type, string sub, string patient, string device, string source,
                  string glucose = "", string insulin = "", string carbs = "", string duration = "", string rate = "") =>
            clarity.AppendLine(string.Join(",", index++, ts, type, sub, patient, device, source,
                glucose, insulin, carbs, duration, rate, "", ""));

        Line("", "FirstName", "", "Sample", "", "");
        Line("", "LastName", "", "Data (synthetic)", "", "");
        Line("", "DateOfBirth", "", "", "", "");
        Line("", "Device", "", "", "Dexcom G7 Mobile App", "Android G7");
        Line("", "Alert", "High", "", "", "Android G7", "250");
        Line("", "Alert", "Low", "", "", "Android G7", "70");
        Line("", "Alert", "Urgent Low", "", "", "Android G7", "55");

        string Ts(DateTime t) => t.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);

        double noise = 0, previous = double.NaN;
        int readings = 0;
        int offsetSec = rng.Next(0, 300);
        for (var t = start.AddSeconds(offsetSec); t < end; t = t.AddMinutes(5))
        {
            double g = Baseline(t) + MealEffect(t, meals) + ExerciseEffect(t, workouts);
            noise = 0.88 * noise + Gaussian(rng) * 3.2;
            g += noise;
            int value = (int)Math.Round(Math.Clamp(g, 38, 405));

            if (gaps.Any(gp => t >= gp.Start && t < gp.End)) { previous = double.NaN; continue; }

            string glucoseText = value < 40 ? "Low" : value > 400 ? "High" : value.ToString(CultureInfo.InvariantCulture);
            string rate = double.IsNaN(previous) ? "" : ((value - previous) / 5.0).ToString("0.0", CultureInfo.InvariantCulture);
            Line(Ts(t), "EGV", "", "", "", "Android G7", glucoseText, rate: rate);
            previous = value;
            readings++;
        }

        foreach (var m in meals.Where(_ => rng.NextDouble() < 0.9))
            Line(Ts(m.Time), "Carbs", "", "", "", "Android G7", carbs: m.Carbs.ToString(CultureInfo.InvariantCulture));
        foreach (var w in workouts)
            Line(Ts(w.Time), "Exercise", w.Intensity, "", "", "Android G7",
                 duration: TimeSpan.FromMinutes(w.Minutes).ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture));

        File.WriteAllText(clarityPath, clarity.ToString());

        var log = new StringBuilder("timestamp,type,subtype,description,carbs_g,duration_min\n");
        foreach (var m in meals)
            log.AppendLine($"{m.Time:yyyy-MM-dd HH:mm:ss},meal,{m.Slot},\"{m.Description}\",{m.Carbs},");
        foreach (var w in workouts)
            log.AppendLine($"{w.Time:yyyy-MM-dd HH:mm:ss},exercise,{w.Intensity},\"{w.Description}\",,{w.Minutes}");
        File.WriteAllText(logPath, log.ToString());

        return (readings, meals.Count, workouts.Count);
    }

    private static double Baseline(DateTime t)
    {
        double h = t.TimeOfDay.TotalHours;
        double dawn = 28 * Math.Exp(-Math.Pow((h - 6.5) / 1.3, 2));
        double night = -12 * Math.Exp(-Math.Pow((h - 2.5) / 1.6, 2));
        double weekly = t.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? 6 : 0;
        return 112 + dawn + night + weekly;
    }

    private static double MealEffect(DateTime t, List<MealPlan> meals)
    {
        double total = 0;
        foreach (var m in meals)
        {
            double tau = (t - m.Time).TotalMinutes;
            if (tau <= 0 || tau > 360) continue;
            double amp = m.Carbs * m.Sensitivity;
            double x = tau / m.PeakMin;
            total += amp * x * Math.Exp(1 - x);
            total -= 0.18 * amp * Math.Exp(-Math.Pow((tau - 3.2 * m.PeakMin) / 40, 2));
        }
        return total;
    }

    private static double ExerciseEffect(DateTime t, List<WorkoutPlan> workouts)
    {
        double total = 0;
        foreach (var w in workouts)
        {
            double tau = (t - w.Time).TotalMinutes;
            if (tau <= 0 || tau > 18 * 60) continue;
            if (tau <= w.Minutes)
                total -= w.Drop * (tau / w.Minutes);
            else
                total -= w.Drop * Math.Exp(-(tau - w.Minutes) / 110.0);

            if (w.Intensity == "Heavy")
                total -= 0.75 * w.Drop * Math.Exp(-Math.Pow((tau - 8 * 60) / 75.0, 2));
        }
        return total;
    }

    private static List<MealPlan> PlanMeals(Random rng, DateTime start, int days)
    {
        var list = new List<MealPlan>();
        for (int d = 0; d < days; d++)
        {
            var day = start.AddDays(d);
            bool weekend = day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
            bool friSat = day.DayOfWeek is DayOfWeek.Friday or DayOfWeek.Saturday;

            if (rng.NextDouble() < 0.93)
            {
                var b = Pick(rng, Breakfasts);
                list.Add(new MealPlan(At(rng, day, weekend ? 8.75 : 7.1, 0.5), "breakfast", Vary(rng, b.Carbs), b.Name, 1.75, 50));
            }
            {
                var l = Pick(rng, Lunches);
                list.Add(new MealPlan(At(rng, day, 12.4, 0.6), "lunch", Vary(rng, l.Carbs), l.Name, 1.25, 55));
            }
            {
                var dn = friSat && rng.NextDouble() < 0.7 ? Pick(rng, WeekendDinners) : Pick(rng, Dinners);
                bool slow = dn.Name is "Pizza" or "Burger and fries" or "Enchiladas";
                list.Add(new MealPlan(At(rng, day, 18.9, 0.6), "dinner", Vary(rng, dn.Carbs), dn.Name, 1.45, slow ? 95 : 60));
            }
            if (rng.NextDouble() < 0.55)
            {
                var s = Pick(rng, Snacks);
                double hour = rng.NextDouble() < 0.5 ? 15.5 : 21.6;
                list.Add(new MealPlan(At(rng, day, hour, 0.5), "snack", Vary(rng, s.Carbs), s.Name, 1.5, 40));
            }
        }
        return list;
    }

    private static List<WorkoutPlan> PlanWorkouts(Random rng, DateTime start, int days)
    {
        var list = new List<WorkoutPlan>();
        for (int d = 0; d < days; d++)
        {
            var day = start.AddDays(d);
            if (rng.NextDouble() < 0.18) continue;
            switch (day.DayOfWeek)
            {
                case DayOfWeek.Monday or DayOfWeek.Wednesday or DayOfWeek.Friday:
                    list.Add(new WorkoutPlan(At(rng, day, 17.4, 0.4), "Medium", rng.Next(30, 46), "Run", rng.Next(30, 50)));
                    break;
                case DayOfWeek.Tuesday or DayOfWeek.Thursday:
                    list.Add(new WorkoutPlan(At(rng, day, 13.1, 0.3), "Light", rng.Next(20, 31), "Walk after lunch", rng.Next(18, 30)));
                    break;
                case DayOfWeek.Saturday:
                    list.Add(new WorkoutPlan(At(rng, day, 9.8, 0.4), "Heavy", rng.Next(70, 96), "Long bike ride", rng.Next(55, 75)));
                    break;
                case DayOfWeek.Sunday when rng.NextDouble() < 0.5:
                    list.Add(new WorkoutPlan(At(rng, day, 16.0, 0.5), "Heavy", rng.Next(50, 70), "Basketball", rng.Next(45, 65)));
                    break;
            }
        }
        return list;
    }

    private static List<(DateTime Start, DateTime End)> PlanGaps(Random rng, DateTime start, DateTime end)
    {
        var gaps = new List<(DateTime, DateTime)>();
        for (var s = start.AddDays(3.3); s < end; s = s.AddHours(10 * 24 + 12))
            gaps.Add((s, s.AddMinutes(30)));
        for (int i = 0; i < 9; i++)
        {
            var g = start.AddMinutes(rng.Next(0, (int)(end - start).TotalMinutes));
            gaps.Add((g, g.AddMinutes(rng.Next(20, 95))));
        }
        return gaps;
    }

    private static (string Name, int Carbs) Pick(Random rng, (string Name, int Carbs)[] items) => items[rng.Next(items.Length)];
    private static double Vary(Random rng, int carbs) => Math.Max(5, Math.Round(carbs * (0.85 + rng.NextDouble() * 0.3)));

    private static DateTime At(Random rng, DateTime day, double hour, double spreadHours)
    {
        double h = hour + Gaussian(rng) * spreadHours;
        var t = day.AddHours(Math.Clamp(h, 0, 23.9));
        return new DateTime(t.Year, t.Month, t.Day, t.Hour, t.Minute, 0);
    }

    private static double Gaussian(Random rng)
    {
        double u1 = 1.0 - rng.NextDouble(), u2 = rng.NextDouble();
        return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
    }
}
