DELETE FROM glucose_events;

INSERT INTO glucose_events
    (event_type, severity, start_time, end_time, duration_min, extreme_mgdl, reading_count)
WITH flagged AS (
    SELECT
        reading_time,
        glucose_mgdl,
        julianday(reading_time) AS jd,
        CASE
            WHEN glucose_mgdl > 180 THEN 'high'
            WHEN glucose_mgdl <  70 THEN 'low'
        END AS state
    FROM glucose_readings
),
marked AS (
    SELECT
        *,
        CASE
            WHEN state IS NOT LAG(state) OVER w                     THEN 1
            WHEN (jd - LAG(jd) OVER w) * 1440.0 > 15                 THEN 1
            ELSE 0
        END AS starts_new_run
    FROM flagged
    WINDOW w AS (ORDER BY reading_time)
),
runs AS (
    SELECT
        *,
        SUM(starts_new_run) OVER (ORDER BY reading_time ROWS UNBOUNDED PRECEDING) AS run_id
    FROM marked
),
islands AS (
    SELECT
        run_id,
        state,
        MIN(reading_time)  AS start_time,
        MAX(reading_time)  AS end_time,
        COUNT(*)           AS reading_count,
        MAX(glucose_mgdl)  AS peak,
        MIN(glucose_mgdl)  AS nadir
    FROM runs
    WHERE state IS NOT NULL
    GROUP BY run_id, state
)
SELECT
    state,
    CASE
        WHEN state = 'high' AND peak  > 250 THEN 'level_2'
        WHEN state = 'low'  AND nadir <  54 THEN 'level_2'
        ELSE 'level_1'
    END,
    start_time,
    end_time,
    CAST(ROUND((julianday(end_time) - julianday(start_time)) * 1440.0) AS INTEGER) + 5,
    CASE state WHEN 'high' THEN peak ELSE nadir END,
    reading_count
FROM islands
WHERE reading_count >= 3
ORDER BY start_time;
