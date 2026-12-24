SELECT
    a.event_time,
    a.event_type,
    a.subtype,
    a.carbs_g,
    a.duration_min,
    a.description,
    (SELECT r.glucose_mgdl FROM glucose_readings r
      WHERE r.reading_time >= datetime(a.event_time, '-150 seconds')
        AND r.reading_time <  datetime(a.event_time, '+150 seconds')
      LIMIT 1) AS glucose_at_event
FROM activity_log a
WHERE a.event_type IN ('meal', 'exercise')
  AND a.event_time >= @from
  AND a.event_time <  date(@to, '+1 day')
ORDER BY a.event_time;
