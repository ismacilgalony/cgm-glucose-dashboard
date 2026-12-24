SELECT hour_of_day, glucose_mgdl
FROM v_readings
WHERE reading_time >= @from
  AND reading_time <  date(@to, '+1 day')
ORDER BY hour_of_day, glucose_mgdl;
