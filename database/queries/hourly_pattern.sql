SELECT
    hour_of_day,
    COUNT(*)                                                       AS readings,
    ROUND(AVG(glucose_mgdl), 1)                                    AS mean_mgdl,
    MIN(glucose_mgdl)                                              AS min_mgdl,
    MAX(glucose_mgdl)                                              AS max_mgdl,
    ROUND(100.0 * SUM(glucose_mgdl < 70)  / COUNT(*), 1)           AS pct_low,
    ROUND(100.0 * SUM(glucose_mgdl > 180) / COUNT(*), 1)           AS pct_high
FROM v_readings
WHERE reading_time >= @from
  AND reading_time <  date(@to, '+1 day')
GROUP BY hour_of_day
ORDER BY hour_of_day;
