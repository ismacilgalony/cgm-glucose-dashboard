SELECT
    day_of_week,
    hour_of_day,
    COUNT(*)                                             AS readings,
    ROUND(AVG(glucose_mgdl), 1)                          AS mean_mgdl,
    ROUND(100.0 * SUM(glucose_mgdl > 180) / COUNT(*), 1) AS pct_high,
    ROUND(100.0 * SUM(glucose_mgdl < 70)  / COUNT(*), 1) AS pct_low
FROM v_readings
WHERE reading_time >= @from
  AND reading_time <  date(@to, '+1 day')
GROUP BY day_of_week, hour_of_day
ORDER BY day_of_week, hour_of_day;
