SELECT
    reading_date,
    COUNT(*)                                                   AS readings,
    ROUND(AVG(glucose_mgdl), 1)                                AS mean_mgdl,
    ROUND(100.0 * SUM(range_bucket = 'very_low')  / COUNT(*), 1) AS pct_very_low,
    ROUND(100.0 * SUM(range_bucket = 'low')       / COUNT(*), 1) AS pct_low,
    ROUND(100.0 * SUM(range_bucket = 'in_range')  / COUNT(*), 1) AS pct_in_range,
    ROUND(100.0 * SUM(range_bucket = 'high')      / COUNT(*), 1) AS pct_high,
    ROUND(100.0 * SUM(range_bucket = 'very_high') / COUNT(*), 1) AS pct_very_high
FROM v_readings
WHERE reading_time >= @from
  AND reading_time <  date(@to, '+1 day')
GROUP BY reading_date
ORDER BY reading_date;
