"""
python -m report schedule            email yesterday's report every morning
python -m report send [--date D]     email one now (today so far by default)
python -m report save DIR [--date D] write the HTML and CSV files instead
"""

import argparse
import logging
import os
import smtplib
import time
from datetime import date, datetime, timedelta
from email.message import EmailMessage
from pathlib import Path
from zoneinfo import ZoneInfo

import psycopg

from .daily import Report, build, to_csv, to_html, to_text

log = logging.getLogger("daily-report")
RETRY_SECONDS = 300


def load(day: date, timezone: ZoneInfo) -> Report:
    with psycopg.connect(os.environ["DATABASE_URL"]) as connection:
        return build(connection, day, timezone, datetime.now(timezone))


def to_email(report: Report) -> EmailMessage:
    message = EmailMessage()
    message["Subject"] = report.title
    message["From"] = os.environ["REPORT_FROM"]
    message["To"] = os.environ["REPORT_TO"]
    message.set_content(to_text(report))
    message.add_alternative(to_html(report), subtype="html")
    message.add_attachment(to_csv(report), subtype="csv", filename=f"{report.day}.csv")
    return message


def send(day: date, timezone: ZoneInfo) -> None:
    message = to_email(load(day, timezone))
    with smtplib.SMTP(os.environ["SMTP_HOST"], int(os.environ["SMTP_PORT"]), timeout=30) as smtp:
        smtp.send_message(message)
    log.info("Sent %s", message["Subject"])


def next_run(now: datetime, hour: int) -> datetime:
    today = now.replace(hour=hour, minute=0, second=0, microsecond=0)
    return today if today > now else today + timedelta(days=1)


def schedule(timezone: ZoneInfo) -> None:
    hour = int(os.environ["REPORT_HOUR"])
    while True:
        due = next_run(datetime.now(timezone), hour)
        log.info("Next report at %s", due.isoformat())
        # Compare timestamps: subtracting two local times ignores a daylight saving change.
        while (wait := due.timestamp() - time.time()) > 0:
            time.sleep(min(wait, 60))
        while True:
            try:
                send(due.date() - timedelta(days=1), timezone)
                break
            except (psycopg.Error, OSError, smtplib.SMTPException):
                log.exception("Report failed; trying again in %s seconds", RETRY_SECONDS)
                time.sleep(RETRY_SECONDS)


def main() -> None:
    logging.basicConfig(level=logging.INFO, format="%(asctime)s %(message)s")
    timezone = ZoneInfo(os.environ["REPORT_TIMEZONE"])
    parser = argparse.ArgumentParser(prog="report")
    commands = parser.add_subparsers(dest="command", required=True)
    commands.add_parser("schedule")
    one_off = argparse.ArgumentParser(add_help=False)
    one_off.add_argument("--date", type=date.fromisoformat, default=datetime.now(timezone).date())
    commands.add_parser("send", parents=[one_off])
    commands.add_parser("save", parents=[one_off]).add_argument("directory", type=Path)
    options = parser.parse_args()

    if options.command == "schedule":
        schedule(timezone)
    elif options.command == "send":
        send(options.date, timezone)
    else:
        report = load(options.date, timezone)
        for suffix, content in (("html", to_html(report)), ("csv", to_csv(report))):
            path = options.directory / f"{report.day}.{suffix}"
            path.write_text(content)
            print(path)


if __name__ == "__main__":
    main()
