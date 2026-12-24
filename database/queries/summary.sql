SELECT
    COUNT(*)                                                        AS reading_count,
    MIN(reading_time)                                               AS first_reading,
    MAX(reading_time)                                               AS last_reading,
    COUNT(DISTINCT reading_date)                                    AS days_covered,
    AVG(glucose_mgdl)                                               AS mean_mgdl,
    AVG(glucose_mgdl * glucose_mgdl)                                AS mean_sq,
    MIN(glucose_mgdl)                                               AS min_mgdl,
    MAX(glucose_mgdl)                                               AS max_mgdl,
    SUM(range_bucket = 'very_low')                                  AS n_very_low,
    SUM(range_bucket = 'low')                                       AS n_low,
    SUM(range_bucket = 'in_range')                                  AS n_in_range,
    SUM(range_bucket = 'high')                                      AS n_high,
    SUM(range_bucket = 'very_high')                                 AS n_very_high,
    (SELECT COUNT(*) FROM glucose_events
      WHERE event_type = 'high' AND start_time >= @from AND start_time < date(@to, '+1 day')) AS high_events,
    (SELECT COUNT(*) FROM glucose_events
      WHERE event_type = 'low'  AND start_time >= @from AND start_time < date(@to, '+1 day')) AS low_events
FROM v_readings
WHERE reading_time >= @from
  AND reading_time <  date(@to, '+1 day');
