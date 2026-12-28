"""Builds one day's report: SQL does the counting, this file does the wording."""

import csv
import io
import re
from dataclasses import dataclass, fields
from datetime import date, datetime, time, timedelta
from pathlib import Path
from zoneinfo import ZoneInfo

import psycopg
from jinja2 import Environment, FileSystemLoader
from psycopg.rows import class_row

HERE = Path(__file__).parent
QUERY = (HERE / "daily.sql").read_text()
TEMPLATES = Environment(loader=FileSystemLoader(HERE), autoescape=True, trim_blocks=True)

# The same range the diagnostics worker uses to tell a broken probe from a hot engine.
MIN_CELSIUS, MAX_CELSIUS = -50, 400
# Sensors report every two seconds, so a minute without one is a real silence.
THRESHOLD = timedelta(minutes=1)


@dataclass(frozen=True)
class Machine:
    equipment_id: str
    readings: int
    temperature_alerts: int
    alerts_day_before: int | None
    peak_celsius: float | None
    last_reading: datetime | None
    sensor_faults: int
    arrived_late: int
    silent: timedelta
    silent_periods: int
    online_percent: float
    silent_at_end: bool

    @property
    def name(self) -> str:
        return display_name(self.equipment_id)

    @property
    def problems(self) -> list[str]:
        found = []
        if self.readings == 0:
            found.append("no readings all day")
        elif self.silent_at_end:
            found.append(f"no readings after {self.last_reading:%H:%M}")
        if self.temperature_alerts:
            found.append(
                f"{count(self.temperature_alerts, 'temperature alert')}, "
                f"peak {self.peak_celsius:.0f} °C"
            )
        if self.silent_periods and not self.silent_at_end:
            found.append(f"silent for {minutes(self.silent)}")
        if self.sensor_faults:
            found.append(count(self.sensor_faults, "bad sensor reading"))
        return found


@dataclass(frozen=True)
class Report:
    day: date
    timezone: str
    until: datetime
    complete: bool
    machines: list[Machine]

    @property
    def title(self) -> str:
        return f"Daily equipment report: {self.day:%A, %B} {self.day.day}, {self.day.year}"

    @property
    def needing_attention(self) -> list[Machine]:
        return [machine for machine in self.machines if machine.problems]

    @property
    def headline(self) -> str:
        if not self.machines:
            return "No machine has sent a reading in the past week."
        if not self.needing_attention:
            return f"Nothing to check. All {len(self.machines)} machines ran normally."
        first = self.needing_attention[0]
        return f"Check {first.name} first: {'; '.join(first.problems)}."


def display_name(equipment_id: str) -> str:
    """EQ-0 becomes "Site 1 engine". The dashboard's equipmentName does the same."""
    match = re.fullmatch(r"EQ-(\d+)", equipment_id)
    return f"Site {int(match[1]) + 1} engine" if match else equipment_id


def count(number: int, noun: str) -> str:
    return f"{number:,} {noun}{'' if number == 1 else 's'}"


def minutes(length: timedelta) -> str:
    hours, rest = divmod(round(length.total_seconds() / 60), 60)
    return f"{hours} h {rest} min" if hours else f"{rest} min"


def build(connection: psycopg.Connection, day: date, timezone: ZoneInfo, now: datetime) -> Report:
    # Local midnight to local midnight, so a daylight saving change makes a 23 or 25 hour day.
    def midnight(which: date) -> datetime:
        return datetime.combine(which, time(), timezone)

    start, tomorrow = midnight(day), midnight(day + timedelta(days=1))
    if start > now:
        raise ValueError(f"{day} has not started yet")
    end = min(tomorrow, now)
    with connection.cursor(row_factory=class_row(Machine)) as cursor:
        # Postgres then returns times in the report's timezone.
        cursor.execute("SELECT set_config('TimeZone', %s, false)", [timezone.key])
        machines = cursor.execute(
            QUERY,
            {
                "previous_start": midnight(day - timedelta(days=1)),
                "start": start,
                "end": end,
                "threshold": THRESHOLD,
                "min_celsius": MIN_CELSIUS,
                "max_celsius": MAX_CELSIUS,
            },
        ).fetchall()
    return Report(day, timezone.key, end.astimezone(timezone), end == tomorrow, machines)


def to_html(report: Report) -> str:
    return TEMPLATES.get_template("daily.html").render(report=report, minutes=minutes)


def to_text(report: Report) -> str:
    lines = [report.title, "", report.headline, ""]
    lines += [f"{m.name}: {'; '.join(m.problems) or 'normal'}" for m in report.machines]
    return "\n".join(lines) + "\n"


def to_csv(report: Report) -> str:
    buffer = io.StringIO()
    names = [field.name for field in fields(Machine) if field.name != "silent"]
    writer = csv.writer(buffer, lineterminator="\n")
    writer.writerow(["day", "machine", *names, "silent_minutes"])
    for machine in report.machines:
        silent = round(machine.silent.total_seconds() / 60, 1)
        values = [getattr(machine, name) for name in names]
        writer.writerow([report.day, machine.name, *values, silent])
    return buffer.getvalue()
