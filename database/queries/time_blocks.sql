WITH block_stats AS (
    SELECT
        time_block,
        MIN(hour_of_day)                                           AS sort_key,
        COUNT(*)                                                   AS readings,
        ROUND(AVG(glucose_mgdl), 1)                                AS mean_mgdl,
        ROUND(100.0 * SUM(range_bucket = 'in_range') / COUNT(*), 1) AS pct_in_range,
        ROUND(100.0 * SUM(glucose_mgdl < 70)  / COUNT(*), 1)        AS pct_low,
        ROUND(100.0 * SUM(glucose_mgdl > 180) / COUNT(*), 1)        AS pct_high
    FROM v_readings
    WHERE reading_time >= @from
      AND reading_time <  date(@to, '+1 day')
    GROUP BY time_block
),
block_events AS (
    SELECT
        CASE
            WHEN CAST(strftime('%H', start_time) AS INTEGER) <  6 THEN 'Overnight (12am-6am)'
            WHEN CAST(strftime('%H', start_time) AS INTEGER) < 12 THEN 'Morning (6am-12pm)'
            WHEN CAST(strftime('%H', start_time) AS INTEGER) < 18 THEN 'Afternoon (12pm-6pm)'
            ELSE 'Evening (6pm-12am)'
        END                         AS time_block,
        SUM(event_type = 'high')    AS high_events,
        SUM(event_type = 'low')     AS low_events
    FROM glucose_events
    WHERE start_time >= @from
      AND start_time <  date(@to, '+1 day')
    GROUP BY 1
)
SELECT
    s.time_block,
    s.readings,
    s.mean_mgdl,
    s.pct_in_range,
    s.pct_low,
    s.pct_high,
    COALESCE(e.high_events, 0) AS high_events,
    COALESCE(e.low_events, 0)  AS low_events
FROM block_stats s
LEFT JOIN block_events e ON e.time_block = s.time_block
ORDER BY s.sort_key;
