WITH sessions AS (
    SELECT
        a.id,
        a.event_time,
        COALESCE(a.duration_min, 30)                     AS duration_min,
        COALESCE(a.description, a.subtype, 'Exercise')   AS activity,
        a.subtype                                        AS intensity
    FROM activity_log a
    WHERE a.event_type = 'exercise'
      AND a.event_time >= @from
      AND a.event_time <  date(@to, '+1 day')
)
SELECT
    s.id,
    s.event_time,
    s.activity,
    s.intensity,
    s.duration_min,
    (SELECT r.glucose_mgdl FROM glucose_readings r
      WHERE r.reading_time BETWEEN datetime(s.event_time, '-15 minutes') AND s.event_time
      ORDER BY r.reading_time DESC LIMIT 1)                                   AS start_mgdl,
    (SELECT r.glucose_mgdl FROM glucose_readings r
      WHERE r.reading_time >= datetime(s.event_time, '+' || (s.duration_min * 60 - 150) || ' seconds')
        AND r.reading_time <  datetime(s.event_time, '+' || (s.duration_min * 60 + 150) || ' seconds')
      LIMIT 1)                                                                AS end_mgdl,
    (SELECT MIN(r.glucose_mgdl) FROM glucose_readings r
      WHERE r.reading_time >  s.event_time
        AND r.reading_time <= datetime(s.event_time, '+6 hours'))             AS min_6h_mgdl,
    EXISTS (SELECT 1 FROM glucose_events e
             WHERE e.event_type = 'low'
               AND e.start_time >  s.event_time
               AND e.start_time <= datetime(s.event_time, '+6 hours'))        AS low_after
FROM sessions s
ORDER BY s.event_time DESC;
