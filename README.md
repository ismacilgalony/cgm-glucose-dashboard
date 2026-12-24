# CGM Glucose Dashboard

A personal data project that takes the raw export from a **Dexcom continuous glucose monitor (CGM)**, loads it into a **SQL database**, and turns it into an interactive **web dashboard** that charts glucose trends, flags high and low events, and finds patterns by time of day, meals, and exercise.

A Dexcom sensor records a reading every 5 minutes, which is **288 readings a day and about 17,000 over two months**. That's too many to read one at a time, so this project does the analysis for you.

**Project history:** The commits here date from December 2026, but I started this project in February 2026. I have maintained all of its files since I started working on it

![Dashboard overview](docs/dashboard-overview.png)

> Screenshots show the **synthetic sample data** included in the repo, not real health data.

---

## What it does

- **Imports Dexcom Clarity CSV exports** with a C# console app. It handles the export's metadata rows, the `Low`/`High` text values, and overlapping exports (re-importing never creates duplicates).
- **Stores everything in SQLite**: readings, meals, exercise, insulin, detected events, and an audit log of every import.
- **Detects high and low events in pure SQL** with a *gaps-and-islands* query using window functions:
  - **High** = above 180 mg/dL for 15+ minutes (Level 2 if the peak goes over 250)
  - **Low** = below 70 mg/dL for 15+ minutes (Level 2 if it drops below 54)
  - A sensor dropout breaks a run, so two separate events never get merged into one.
- **Links each event to what came before it**: the meal in the previous 3 hours and the workout in the previous 6 hours.
- **Finds patterns**:
  - by **time of day**: hourly percentile profile (AGP-style), overnight/morning/afternoon/evening comparison, and a weekday × hour heatmap
  - by **meal**: rise from the pre-meal baseline, peak, time to peak, the 2-hour value, which foods spike the most, and whether moving after a meal lowered the rise
  - by **exercise**: change during the workout, how far glucose dropped in the next 6 hours, and how often a low followed
- **Reports the standard CGM metrics**: average glucose, GMI (estimated A1C), time in range (5 buckets), standard deviation, and coefficient of variation.
- **Writes plain-English findings** for the selected date range, such as *"Evening is the hardest part of the day: 71.6% time in range…"*

![Patterns](docs/dashboard-patterns.png)
![Meals and exercise](docs/dashboard-meals-exercise.png)

---

## Architecture

```mermaid
flowchart LR
    A[Dexcom Clarity<br/>CSV export] --> B[C# importer<br/>cgm-import]
    L[Activity log CSV<br/>meals / workouts] --> B
    B -->|parameterised bulk insert<br/>one transaction| C[(SQLite<br/>glucose.db)]
    C -->|detect_events.sql<br/>gaps & islands| C
    C --> D[ASP.NET Core<br/>minimal API]
    Q[database/queries/*.sql] --> D
    D -->|JSON| E[HTML + JavaScript<br/>Chart.js dashboard]
```

| Layer | Tech | Where |
|---|---|---|
| Import / ETL | C# (.NET 8 console app), Microsoft.Data.Sqlite | `src/GlucoseDashboard.Importer` |
| Database | SQLite: schema, views, window functions, CTEs | `database/` |
| API | ASP.NET Core minimal API (C#) | `src/GlucoseDashboard.Web` |
| Dashboard | HTML, CSS, vanilla JavaScript, Chart.js | `src/GlucoseDashboard.Web/wwwroot` |

All of the analysis SQL lives in plain `.sql` files. The API loads and runs them, so you can open any query in a SQL tool and run it on its own.

---

## Quick start

**Requirements:** [.NET 8 SDK](https://dotnet.microsoft.com/download). Nothing else is needed: SQLite is embedded, and the charts load from a CDN.

```bash
git clone https://github.com/ismacilgalony/cgm-glucose-dashboard.git
cd cgm-glucose-dashboard

# 1. Load data: either the included synthetic sample...
dotnet run --project src/GlucoseDashboard.Importer -- import data/sample/sample_clarity_export.csv --log data/sample/sample_activity_log.csv

# ...or your own Dexcom export (see below)
dotnet run --project src/GlucoseDashboard.Importer -- import data/clarity_export.csv

# 2. Start the dashboard
dotnet run --project src/GlucoseDashboard.Web
# open http://localhost:5080
```

Example importer output:

```
Reading data/sample/sample_clarity_export.csv ...
  rows read:            17,366
  readings inserted:    17,125
  activities new/merged: 241  (meals, exercise, insulin)
Event detection: 117 high events, 13 low events.
Done in 0.32s -> data/glucose.db
```

### Getting your own Dexcom data

1. Sign in at **clarity.dexcom.com**.
2. Click the **export** icon (top right), pick a date range (for example, the last 60 days), and download the CSV.
3. Save it in `data/`. Everything in `data/` except the sample folder is git-ignored, so your health data never gets committed.
4. Run the `import` command above. You can import several exports, and overlapping dates are skipped.

### Logging meals and workouts

Carbs and exercise you log in the Dexcom app come through automatically. If you want food names in the meal analysis, or you track meals somewhere else, add a simple CSV and pass it with `--log`:

```csv
timestamp,type,subtype,description,carbs_g,duration_min
2026-10-03 07:45,meal,breakfast,Oatmeal with banana,55,
2026-10-03 17:30,exercise,Medium,5k run,,32
```

`type` is `meal`, `exercise`, `insulin`, or `note`. When the same meal is in both Dexcom and your log, the two are merged into one row, not duplicated.

### Other importer commands

```bash
dotnet run --project src/GlucoseDashboard.Importer -- stats                 # summary of what's in the DB
dotnet run --project src/GlucoseDashboard.Importer -- detect                # re-run event detection
dotnet run --project src/GlucoseDashboard.Importer -- sample --days 60      # regenerate synthetic data
```

---

## SQL highlights

**Event detection with gaps and islands** (`database/detect_events.sql`). Each reading is labelled high, low, or neither. `LAG()` marks where a new run starts, either because the state changed or because there's a gap of more than 15 minutes in the data. A running `SUM()` over those markers gives every run an ID, and grouping by that ID turns each run into one event:

```sql
marked AS (
    SELECT *,
        CASE
            WHEN state IS NOT LAG(state) OVER w             THEN 1
            WHEN (jd - LAG(jd) OVER w) * 1440.0 > 15         THEN 1
            ELSE 0
        END AS starts_new_run
    FROM flagged
    WINDOW w AS (ORDER BY reading_time)
),
runs AS (
    SELECT *, SUM(starts_new_run) OVER (ORDER BY reading_time ROWS UNBOUNDED PRECEDING) AS run_id
    FROM marked
)
```

**Post-meal response** (`database/queries/meal_response.sql`) uses correlated subqueries to get the baseline reading before each meal, the peak in the next 3 hours, the time to that peak, and the 2-hour value.

**Timestamps** are stored as `YYYY-MM-DD HH:MM:SS`, which is the format SQLite's `datetime()` returns. That means text comparison is the same as time comparison, and expressions like `datetime(event_time, '+3 hours')` can be used straight in `WHERE` clauses (and they use the index).

| File | What it answers |
|---|---|
| `schema.sql` | Tables, indexes, the `v_readings` view (range buckets, time-of-day blocks), and `v_event_context` |
| `detect_events.sql` | High/low event detection |
| `queries/summary.sql` | Headline metrics for a date range |
| `queries/hourly_pattern.sql` | Glucose by hour of day |
| `queries/heatmap.sql` | Weekday × hour grid |
| `queries/time_blocks.sql` | Overnight / morning / afternoon / evening comparison |
| `queries/meal_response.sql` | Rise, peak, and time to peak for every meal |
| `queries/exercise_response.sql` | Glucose during and after each workout |
| `queries/events.sql` | Events with the preceding meal or exercise |
| `queries/daily.sql` | Daily average and time in range |

---

## API

Every endpoint accepts optional `?from=YYYY-MM-DD&to=YYYY-MM-DD` and defaults to all the data.

| Endpoint | Returns |
|---|---|
| `GET /api/range` | First and last day with data |
| `GET /api/summary` | Average, SD, CV, GMI, time in range, event counts |
| `GET /api/readings` | `[time, mg/dL]` pairs for the trend chart |
| `GET /api/activities` | Meal and exercise markers |
| `GET /api/hourly` | Hourly stats plus 10/25/50/75/90th percentiles |
| `GET /api/heatmap` | Weekday × hour averages |
| `GET /api/time-blocks` | Time-of-day comparison |
| `GET /api/daily` | Per-day time in range |
| `GET /api/events?type=high\|low` | High/low events with context |
| `GET /api/meals` | Meal responses, by meal type, by food, and the exercise-after-meal comparison |
| `GET /api/exercise` | Workout responses by intensity |
| `GET /api/insights` | Plain-English pattern findings |

---

## Metric definitions

| Metric | Definition |
|---|---|
| Time in range | % of readings 70–180 mg/dL. Also reports <54, 54–69, 181–250, and >250 (International Consensus on Time in Range, 2019) |
| GMI | Glucose Management Indicator = 3.31 + 0.02392 × mean glucose (mg/dL), an estimate of A1C |
| CV | Coefficient of variation = SD ÷ mean. 36% or less is considered stable |
| High / low event | 15+ consecutive minutes above 180 or below 70 mg/dL |
| Meal rise | Peak within 3 h after the meal minus the last reading in the 15 min before it |

---

## Project structure

```
cgm-glucose-dashboard/
├── GlucoseDashboard.sln
├── database/
│   ├── schema.sql
│   ├── detect_events.sql
│   └── queries/                     # one file per dashboard query
├── src/
│   ├── GlucoseDashboard.Importer/   # C# console app: CSV -> SQLite
│   │   ├── Program.cs               # commands: import, detect, stats, sample
│   │   ├── ClarityCsvParser.cs      # Dexcom Clarity export parser
│   │   ├── ActivityLogParser.cs     # optional meals/workouts CSV
│   │   ├── CsvReader.cs             # small RFC 4180 CSV reader
│   │   ├── GlucoseDatabase.cs       # schema, bulk insert, event detection
│   │   └── SampleDataGenerator.cs   # synthetic demo data
│   └── GlucoseDashboard.Web/        # ASP.NET Core API + dashboard
│       ├── Program.cs               # endpoints
│       ├── GlucoseRepository.cs     # runs the .sql files
│       ├── Analytics.cs             # percentiles, SD/CV/GMI, pattern findings
│       └── wwwroot/                 # index.html, css/, js/app.js
├── data/
│   └── sample/                      # synthetic data (your real data is git-ignored)
└── docs/                            # screenshots
```

---

## Privacy

Glucose data is health data. `.gitignore` excludes `data/*.db` and `data/*.csv`, so your database and Dexcom exports stay on your computer. Only the **synthetic** files in `data/sample/` are committed. Run `git status` before your first push to make sure.

## Disclaimer

This is a personal data-analysis project, not a medical device, and it is not medical advice. Talk to your care team about treatment decisions.

## License

MIT
