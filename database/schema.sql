PRAGMA foreign_keys = ON;

CREATE TABLE IF NOT EXISTS glucose_readings (
    id              INTEGER PRIMARY KEY,
    reading_time    TEXT    NOT NULL UNIQUE,
    glucose_mgdl    INTEGER NOT NULL CHECK (glucose_mgdl BETWEEN 39 AND 401),
    raw_value       TEXT,
    trend_rate      REAL,
    source_device   TEXT,
    import_run_id   INTEGER REFERENCES import_runs(id)
);

CREATE INDEX IF NOT EXISTS ix_readings_time ON glucose_readings (reading_time);

CREATE TABLE IF NOT EXISTS activity_log (
    id              INTEGER PRIMARY KEY,
    event_time      TEXT    NOT NULL,
    event_type      TEXT    NOT NULL CHECK (event_type IN ('meal', 'exercise', 'insulin', 'note')),
    subtype         TEXT,
    carbs_g         REAL,
    insulin_units   REAL,
    duration_min    INTEGER,
    description     TEXT,
    source          TEXT    NOT NULL DEFAULT 'dexcom',
    import_run_id   INTEGER REFERENCES import_runs(id),
    UNIQUE (event_time, event_type)
);

CREATE INDEX IF NOT EXISTS ix_activity_time ON activity_log (event_type, event_time);

CREATE TABLE IF NOT EXISTS glucose_events (
    id              INTEGER PRIMARY KEY,
    event_type      TEXT    NOT NULL CHECK (event_type IN ('high', 'low')),
    severity        TEXT    NOT NULL CHECK (severity IN ('level_1', 'level_2')),
    start_time      TEXT    NOT NULL,
    end_time        TEXT    NOT NULL,
    duration_min    INTEGER NOT NULL,
    extreme_mgdl    INTEGER NOT NULL,
    reading_count   INTEGER NOT NULL
);

CREATE INDEX IF NOT EXISTS ix_events_start ON glucose_events (start_time);

CREATE TABLE IF NOT EXISTS import_runs (
    id                   INTEGER PRIMARY KEY,
    file_name            TEXT    NOT NULL,
    imported_at          TEXT    NOT NULL DEFAULT (datetime('now', 'localtime')),
    rows_read            INTEGER NOT NULL DEFAULT 0,
    readings_inserted    INTEGER NOT NULL DEFAULT 0,
    duplicates_skipped   INTEGER NOT NULL DEFAULT 0,
    activities_inserted  INTEGER NOT NULL DEFAULT 0,
    rows_rejected        INTEGER NOT NULL DEFAULT 0
);

DROP VIEW IF EXISTS v_readings;
CREATE VIEW v_readings AS
SELECT
    r.id,
    r.reading_time,
    date(r.reading_time)                          AS reading_date,
    CAST(strftime('%H', r.reading_time) AS INTEGER) AS hour_of_day,
    CAST(strftime('%w', r.reading_time) AS INTEGER) AS day_of_week,
    r.glucose_mgdl,
    CASE
        WHEN r.glucose_mgdl <  54 THEN 'very_low'
        WHEN r.glucose_mgdl <  70 THEN 'low'
        WHEN r.glucose_mgdl <= 180 THEN 'in_range'
        WHEN r.glucose_mgdl <= 250 THEN 'high'
        ELSE 'very_high'
    END                                           AS range_bucket,
    CASE
        WHEN CAST(strftime('%H', r.reading_time) AS INTEGER) <  6 THEN 'Overnight (12am-6am)'
        WHEN CAST(strftime('%H', r.reading_time) AS INTEGER) < 12 THEN 'Morning (6am-12pm)'
        WHEN CAST(strftime('%H', r.reading_time) AS INTEGER) < 18 THEN 'Afternoon (12pm-6pm)'
        ELSE 'Evening (6pm-12am)'
    END                                           AS time_block
FROM glucose_readings r;

DROP VIEW IF EXISTS v_event_context;
CREATE VIEW v_event_context AS
SELECT
    e.*,
    (SELECT a.event_time FROM activity_log a
      WHERE a.event_type = 'meal'
        AND a.event_time <= e.start_time
        AND a.event_time >= datetime(e.start_time, '-3 hours')
      ORDER BY a.event_time DESC LIMIT 1)          AS prior_meal_time,
    (SELECT COALESCE(a.description, a.subtype) FROM activity_log a
      WHERE a.event_type = 'meal'
        AND a.event_time <= e.start_time
        AND a.event_time >= datetime(e.start_time, '-3 hours')
      ORDER BY a.event_time DESC LIMIT 1)          AS prior_meal,
    (SELECT a.event_time FROM activity_log a
      WHERE a.event_type = 'exercise'
        AND a.event_time <= e.start_time
        AND a.event_time >= datetime(e.start_time, '-6 hours')
      ORDER BY a.event_time DESC LIMIT 1)          AS prior_exercise_time,
    (SELECT COALESCE(a.description, a.subtype) FROM activity_log a
      WHERE a.event_type = 'exercise'
        AND a.event_time <= e.start_time
        AND a.event_time >= datetime(e.start_time, '-6 hours')
      ORDER BY a.event_time DESC LIMIT 1)          AS prior_exercise
FROM glucose_events e;
