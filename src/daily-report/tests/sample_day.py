"""One made-up day for four machines, each with a different story. Used by the tests and the README."""

import random
import uuid
from datetime import datetime, timedelta
from zoneinfo import ZoneInfo

import psycopg

ZONE = ZoneInfo("America/Edmonton")
START = datetime(2026, 12, 27, tzinfo=ZONE)
STEP = timedelta(seconds=10)

# The columns the report reads, as the diagnostics worker's migrations create them.
TABLE = """
CREATE TEMP TABLE "TelemetryReadings" (
    "MessageId" uuid NOT NULL,
    "EquipmentId" text NOT NULL,
    "OccurredAt" timestamptz NOT NULL,
    "ReceivedAt" timestamptz NOT NULL,
    "EngineTemperature" double precision NOT NULL,
    "IsAnomaly" boolean NOT NULL
)
"""


def add(connection: psycopg.Connection, rows: list[tuple]) -> None:
    columns = '"MessageId", "EquipmentId", "OccurredAt", "ReceivedAt", "EngineTemperature"'
    with connection.cursor().copy(
        f'COPY "TelemetryReadings" ({columns}, "IsAnomaly") FROM STDIN'
    ) as copy:
        for row in rows:
            copy.write_row((uuid.uuid4(), *row))


def machine_day(equipment_id: str, start: datetime = START, stop_after=timedelta(days=1), **story):
    """story maps a reading's number to a temperature; "offline" is the range that arrives late."""
    chance = random.Random(equipment_id)
    temperatures, offline = story.get("temperatures", {}), story.get("offline", range(0))
    reconnected = start + STEP * offline.stop
    for number in range(int(stop_after / STEP)):
        occurred = start + STEP * number
        received = reconnected if number in offline else occurred + timedelta(milliseconds=200)
        temperature = temperatures.get(number)
        normal = temperature is None
        yield (
            equipment_id,
            occurred,
            received,
            chance.uniform(70, 110) if normal else temperature,
            not normal,
        )


def fill(connection: psycopg.Connection) -> None:
    connection.execute(TABLE)
    yesterday = START - timedelta(days=1)
    for equipment_id in ("EQ-0", "EQ-1", "EQ-2", "EQ-3"):
        hot = {100: 245.0, 200: 240.0} if equipment_id == "EQ-1" else {}
        add(connection, list(machine_day(equipment_id, yesterday, temperatures=hot)))

    # Lost its connection for 40 minutes. The gateway kept every reading and sent them afterwards.
    add(connection, list(machine_day("EQ-0", offline=range(3000, 3240))))
    # Overheated nine times in the afternoon.
    overheats = {5000 + 60 * n: 231.0 + n for n in range(9)}
    add(connection, list(machine_day("EQ-1", temperatures=overheats)))
    # A loose probe.
    add(connection, list(machine_day("EQ-2", temperatures={n: -999.0 for n in range(400, 431)})))
    # Went quiet at 21:30.
    add(connection, list(machine_day("EQ-3", stop_after=timedelta(hours=21, minutes=30))))
