-- One row per machine for the day [start, end).
--
-- OccurredAt is the sensor's clock and ReceivedAt is the cloud's. Silence is measured on the first,
-- so readings the gateway saved during an outage and uploaded later do not count as missing.
WITH known AS (
    -- Look back a week so that a machine which sent nothing all day still gets a row.
    SELECT "EquipmentId" AS equipment_id,
           MIN("OccurredAt") AS first_seen,
           COUNT(*) FILTER (
               WHERE "IsAnomaly"
                 AND "EngineTemperature" BETWEEN %(min_celsius)s AND %(max_celsius)s
                 AND "OccurredAt" >= %(previous_start)s
                 AND "OccurredAt" < %(start)s
           ) AS alerts_day_before
    FROM "TelemetryReadings"
    WHERE "OccurredAt" >= %(start)s - INTERVAL '7 days'
      AND "OccurredAt" < %(end)s
    GROUP BY "EquipmentId"
), machines AS (
    -- A machine that is new today is only measured from its first reading.
    SELECT *, GREATEST(first_seen, %(start)s) AS watched_from
    FROM known
), readings AS (
    SELECT "EquipmentId" AS equipment_id,
           "OccurredAt" AS occurred_at,
           "ReceivedAt" - "OccurredAt" AS delay,
           "EngineTemperature" AS temperature,
           "EngineTemperature" BETWEEN %(min_celsius)s AND %(max_celsius)s AS plausible,
           "IsAnomaly" AS flagged,
           LEAD("OccurredAt", 1, %(end)s) OVER (
               PARTITION BY "EquipmentId" ORDER BY "OccurredAt"
           ) - "OccurredAt" AS gap
    FROM "TelemetryReadings"
    WHERE "OccurredAt" >= %(start)s
      AND "OccurredAt" < %(end)s
), totals AS (
    SELECT equipment_id,
           COUNT(*) AS readings,
           MIN(occurred_at) AS first_reading,
           MAX(occurred_at) AS last_reading,
           COUNT(*) FILTER (WHERE flagged AND plausible) AS temperature_alerts,
           COUNT(*) FILTER (WHERE NOT plausible) AS sensor_faults,
           COUNT(*) FILTER (WHERE delay > %(threshold)s) AS arrived_late,
           MAX(temperature) FILTER (WHERE plausible) AS peak_celsius
    FROM readings
    GROUP BY equipment_id
), gaps AS (
    SELECT equipment_id, gap FROM readings
    UNION ALL
    -- The stretch before the day's first reading, or the whole day if there was none.
    SELECT m.equipment_id, COALESCE(t.first_reading, %(end)s) - m.watched_from
    FROM machines m
    LEFT JOIN totals t USING (equipment_id)
), silence AS (
    SELECT equipment_id,
           COALESCE(SUM(gap) FILTER (WHERE gap > %(threshold)s), INTERVAL '0') AS silent,
           COUNT(*) FILTER (WHERE gap > %(threshold)s) AS silent_periods
    FROM gaps
    GROUP BY equipment_id
)
SELECT m.equipment_id,
       COALESCE(t.readings, 0) AS readings,
       COALESCE(t.temperature_alerts, 0) AS temperature_alerts,
       CASE WHEN m.first_seen < %(start)s THEN m.alerts_day_before END AS alerts_day_before,
       t.peak_celsius,
       t.last_reading,
       COALESCE(t.sensor_faults, 0) AS sensor_faults,
       COALESCE(t.arrived_late, 0) AS arrived_late,
       s.silent,
       s.silent_periods,
       ROUND(100 * (1 - EXTRACT(EPOCH FROM s.silent)
           / NULLIF(EXTRACT(EPOCH FROM %(end)s - m.watched_from), 0)), 1) AS online_percent,
       t.last_reading IS NULL OR %(end)s - t.last_reading > %(threshold)s AS silent_at_end
FROM machines m
JOIN silence s USING (equipment_id)
LEFT JOIN totals t USING (equipment_id)
-- Whatever needs a person first goes on top.
ORDER BY silent_at_end DESC, temperature_alerts DESC, s.silent DESC, sensor_faults DESC, equipment_id;
