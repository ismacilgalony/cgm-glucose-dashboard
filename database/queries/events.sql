SELECT
    id,
    event_type,
    severity,
    start_time,
    end_time,
    duration_min,
    extreme_mgdl,
    prior_meal_time,
    prior_meal,
    prior_exercise_time,
    prior_exercise
FROM v_event_context
WHERE start_time >= @from
  AND start_time <  date(@to, '+1 day')
ORDER BY start_time DESC;
