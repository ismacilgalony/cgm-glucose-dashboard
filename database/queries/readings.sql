SELECT reading_time, glucose_mgdl
FROM glucose_readings
WHERE reading_time >= @from
  AND reading_time <  date(@to, '+1 day')
ORDER BY reading_time;
