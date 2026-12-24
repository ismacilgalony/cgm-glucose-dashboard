WITH meals AS (
    SELECT
        a.id,
        a.event_time,
        COALESCE(a.subtype,
            CASE
                WHEN CAST(strftime('%H', a.event_time) AS INTEGER) BETWEEN 5 AND 10  THEN 'breakfast'
                WHEN CAST(strftime('%H', a.event_time) AS INTEGER) BETWEEN 11 AND 15 THEN 'lunch'
                WHEN CAST(strftime('%H', a.event_time) AS INTEGER) BETWEEN 16 AND 21 THEN 'dinner'
                ELSE 'snack'
            END)                                AS meal_slot,
        a.carbs_g,
        a.description
    FROM activity_log a
    WHERE a.event_type = 'meal'
      AND a.event_time >= @from
      AND a.event_time <  date(@to, '+1 day')
),
measured AS (
    SELECT
        m.*,
        (SELECT r.glucose_mgdl FROM glucose_readings r
          WHERE r.reading_time BETWEEN datetime(m.event_time, '-15 minutes') AND m.event_time
          ORDER BY r.reading_time DESC LIMIT 1)                       AS baseline_mgdl,
        (SELECT MAX(r.glucose_mgdl) FROM glucose_readings r
          WHERE r.reading_time >  m.event_time
            AND r.reading_time <= datetime(m.event_time, '+3 hours'))  AS peak_mgdl,
        (SELECT r.reading_time FROM glucose_readings r
          WHERE r.reading_time >  m.event_time
            AND r.reading_time <= datetime(m.event_time, '+3 hours')
          ORDER BY r.glucose_mgdl DESC, r.reading_time LIMIT 1)       AS peak_time,
        (SELECT r.glucose_mgdl FROM glucose_readings r
          WHERE r.reading_time >= datetime(m.event_time, '+7050 seconds')
            AND r.reading_time <  datetime(m.event_time, '+7350 seconds')
          LIMIT 1)                                                    AS at_2h_mgdl
    FROM meals m
)
SELECT
    id,
    event_time,
    meal_slot,
    carbs_g,
    description,
    baseline_mgdl,
    peak_mgdl,
    peak_mgdl - baseline_mgdl                                              AS rise_mgdl,
    CAST(ROUND((julianday(peak_time) - julianday(event_time)) * 1440) AS INTEGER) AS minutes_to_peak,
    at_2h_mgdl,
    CASE WHEN peak_mgdl > 180 THEN 1 ELSE 0 END                            AS went_high
FROM measured
WHERE baseline_mgdl IS NOT NULL
  AND peak_mgdl     IS NOT NULL
ORDER BY event_time DESC;
