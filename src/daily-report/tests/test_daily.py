import csv
import io
import os
from datetime import datetime, timedelta

import psycopg
import pytest
from sample_day import START, ZONE, add, fill, machine_day

from report.__main__ import next_run, to_email
from report.daily import build, to_csv, to_html

AFTERWARDS = START + timedelta(days=2)


@pytest.fixture
def connection():
    # Temporary tables only, so any Postgres will do and nothing is left behind.
    with psycopg.connect(os.environ["TEST_DATABASE_URL"]) as opened:
        fill(opened)
        yield opened


def test_each_machine_is_counted_and_the_worst_comes_first(connection):
    report = build(connection, START.date(), ZONE, AFTERWARDS)
    quiet, hot, loose, _ = report.machines

    assert report.complete
    assert [m.name for m in report.machines] == [
        "Site 4 engine",
        "Site 2 engine",
        "Site 3 engine",
        "Site 1 engine",
    ]
    assert report.headline == "Check Site 4 engine first: no readings after 21:29."
    assert (quiet.silent_periods, float(quiet.online_percent)) == (1, 89.6)
    assert (hot.temperature_alerts, hot.alerts_day_before, hot.peak_celsius) == (9, 2, 239)
    assert (loose.sensor_faults, loose.temperature_alerts) == (31, 0)
    assert loose.peak_celsius < 111


def test_readings_saved_during_an_outage_are_late_not_missing(connection):
    offline = build(connection, START.date(), ZONE, AFTERWARDS).machines[-1]

    # Everything but the last minute before reconnecting was over a minute late.
    assert offline.arrived_late == 234
    assert offline.readings == 8640
    assert offline.silent == timedelta(0)
    assert offline.problems == []


def test_silent_and_new_machines_are_measured_fairly(connection):
    add(connection, list(machine_day("EQ-8", START - timedelta(days=3))))
    add(connection, list(machine_day("EQ-9", START + timedelta(hours=12), timedelta(hours=12))))
    machines = {
        m.equipment_id: m for m in build(connection, START.date(), ZONE, AFTERWARDS).machines
    }

    assert machines["EQ-8"].problems == ["no readings all day"]
    assert (machines["EQ-8"].online_percent, machines["EQ-8"].silent) == (0, timedelta(days=1))
    # Installed at noon: the morning before it existed is not downtime.
    assert (machines["EQ-9"].online_percent, machines["EQ-9"].problems) == (100, [])
    assert machines["EQ-9"].alerts_day_before is None


def test_todays_report_stops_at_now(connection):
    report = build(connection, START.date(), ZONE, START + timedelta(hours=6))

    assert not report.complete
    assert not any(m.silent_at_end for m in report.machines)
    assert "Partial day, up to 06:00" in to_html(report)


def test_email_carries_the_page_and_a_spreadsheet(connection, monkeypatch):
    monkeypatch.setenv("REPORT_FROM", "reports@example.test")
    monkeypatch.setenv("REPORT_TO", "operations@example.test")
    report = build(connection, START.date(), ZONE, AFTERWARDS)
    message = to_email(report)

    assert message["Subject"] == "Daily equipment report: Sunday, December 27, 2026"
    assert "Site 2 engine" in message.get_body(("html",)).get_content()
    (attachment,) = message.iter_attachments()
    assert attachment.get_filename() == "2026-12-27.csv"
    rows = list(csv.DictReader(io.StringIO(to_csv(report))))
    assert [row["temperature_alerts"] for row in rows] == ["0", "9", "0", "0"]
    assert rows[0]["silent_minutes"] == "150.2"


def test_next_run_is_today_or_tomorrow_morning():
    assert next_run(datetime(2026, 12, 27, 5, 59, tzinfo=ZONE), 6).day == 27
    assert next_run(datetime(2026, 12, 27, 6, 0, tzinfo=ZONE), 6).day == 28
