"""Compares the LangChain advisor with the worker's rules on made-up faults with known causes.

    LLM_API_KEY=... uv run python -m evals.run

A single hot reading with steady oil could be the engine or the probe, so either answer passes.
The prompt was written against these cases, so they show it works, not how often it is right.
These calls cost money, so CI does not run them. The rules' answers follow
RuleBasedDiagnosisAdvisor.cs, which sees one machine's temperatures and current oil pressure.
"""

import asyncio
import statistics
import time

from diagnosis.advisor import Advisor, Evidence, Reading, model_from_env

HEALTHY = [88, 92, 75, 101, 84, 96, 79, 105, 90, 83, 99, 77]
STEADY = [47, 45, 49, 46, 48, 44, 47, 46, 49, 45, 48, 46]


def case(
    want: str,
    temperature: float,
    oil: float,
    pattern: str,
    temps: list[float] = HEALTHY,
    oils: list[float] = STEADY,
    fleet: list[float] | None = None,
    repeats: int = 0,
) -> tuple[str, Evidence]:
    plausible = [t for t in temps if -50 <= t <= 400]
    enough = len(plausible) >= 5 and -50 <= temperature <= 400
    median = statistics.median(plausible) if enough else None
    mad = statistics.median(abs(t - median) for t in plausible) if median is not None else 0
    z = (temperature - median) / max(1.4826 * mad, 1) if median is not None else None
    count = len(temps)
    return want, Evidence(
        equipment_id="EQ-3",
        engine_temperature=temperature,
        oil_pressure=oil,
        pattern=pattern,
        baseline_median=median,
        robust_z=z,
        recent=[
            Reading(
                equipment_id="EQ-3",
                seconds_before=2 * (count - i),
                engine_temperature=t,
                oil_pressure=p,
                is_anomaly=not -50 <= t <= 400 or t > 200,
            )
            for i, (t, p) in enumerate(zip(temps, oils, strict=False))
        ],
        fleet=[
            Reading(
                equipment_id=f"EQ-{10 + i}",
                seconds_before=1,
                engine_temperature=t,
                oil_pressure=47,
                is_anomaly=t > 200,
            )
            for i, t in enumerate(fleet or [86, 94, 81, 99])
        ],
        anomalies_last24_hours=repeats,
    )


CASES = {
    "probe drops out": case("sensor_fault", -999, 46, "SensorFault"),
    "spike, steady oil": case("cooling or sensor_fault", 245, 46, "SuddenSpike"),
    "spike, low oil": case("lubrication", 245, 28, "SuddenSpike"),
    "oil sliding but not yet low": case(
        "lubrication", 245, 37, "SuddenSpike", oils=[58, 57, 57, 55, 53, 51, 49, 47, 45, 43, 41, 39]
    ),
    "whole line overheats": case(
        "shared_cause", 240, 46, "SuddenSpike", fleet=[238, 244, 231, 247]
    ),
    "whole line overheats, oil low": case(
        "shared_cause", 240, 33, "SuddenSpike", fleet=[238, 244, 231, 247]
    ),
    "steady climb, steady oil": case(
        "cooling",
        140,
        46,
        "RisingTrend",
        temps=[85, 90, 80, 88, 84, 86, 91, 97, 103, 109, 116, 124],
    ),
    "drops to room temperature": case("stopped_or_detached", 21, 46, "SuddenDrop"),
    "new machine": case("unclear", 180, 46, "InsufficientHistory", temps=[90, 95], oils=[46, 47]),
    "comes back every shift": case("cooling or sensor_fault", 245, 46, "SuddenSpike", repeats=6),
}


def rules(e: Evidence) -> str:
    if e.pattern in ("SuddenSpike", "RisingTrend"):
        low_oil = e.pattern == "SuddenSpike" and (e.oil_pressure or 99) < 35
        return "lubrication" if low_oil else "cooling"
    return {
        "SensorFault": "sensor_fault",
        "SuddenDrop": "stopped_or_detached",
        "InsufficientHistory": "unclear",
    }[e.pattern]


async def main(runs: int = 3) -> None:
    advisor = Advisor(model_from_env())
    seconds: list[float] = []
    failures = 0

    async def ask(e: Evidence) -> str:
        nonlocal failures
        start = time.perf_counter()
        try:
            return (await advisor.diagnose(e)).category
        except Exception as error:  # noqa: BLE001
            failures += 1
            return f"failed ({type(error).__name__})"
        finally:
            seconds.append(time.perf_counter() - start)

    model_right = rules_right = 0
    jobs = [ask(e) for _, e in CASES.values() for _ in range(runs)]
    answers = iter(await asyncio.gather(*jobs))
    for name, (want, evidence) in CASES.items():
        got = [next(answers) for _ in range(runs)]
        accepted = want.split(" or ")
        model_right += sum(g in accepted for g in got)
        rules_right += rules(evidence) in accepted
        print(f"{name:32} want {want:24} rules {rules(evidence):20} model {', '.join(got)}")
    total = len(CASES)
    print(f"\nrules {rules_right}/{total}; model {model_right}/{total * runs}; {failures} failed")
    print(f"median {statistics.median(seconds):.1f} s, slowest {max(seconds):.1f} s")


if __name__ == "__main__":
    asyncio.run(main())
