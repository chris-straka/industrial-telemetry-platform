import asyncio

import pytest

from diagnosis.advisor import (
    Advisor,
    Diagnosis,
    Evidence,
    Reading,
    UngroundedError,
    check_grounded,
    describe,
)

EVIDENCE = Evidence(
    equipment_id="EQ-3",
    engine_temperature=245,
    oil_pressure=31,
    pattern="SuddenSpike",
    baseline_median=90.4,
    robust_z=11.9,
    recent=[Reading(equipment_id="EQ-3", seconds_before=2, engine_temperature=95, oil_pressure=35)],
    fleet=[Reading(equipment_id="EQ-4", seconds_before=1, engine_temperature=88, oil_pressure=48)],
    anomalies_last24_hours=2,
)


def answer(cause: str) -> Diagnosis:
    return Diagnosis(
        reasoning="Oil fell first, not at 999.",
        category="lubrication",
        confidence="high",
        cause=cause,
        evidence=["Oil pressure 31.0"],
        steps=["Stop it for 10 minutes", "Check the pump", "Inspect the bearings"],
    )


class FakeModel:
    """Answers in order and keeps what it was asked."""

    def __init__(self, *answers: Diagnosis) -> None:
        self.answers = list(answers)
        self.asked: list[str] = []

    def with_structured_output(self, *_: object, **__: object) -> "FakeModel":
        return self

    async def ainvoke(self, messages: list) -> Diagnosis:
        self.asked.append(messages[-1].content)
        return self.answers.pop(0)


def test_numbers_must_come_from_the_evidence() -> None:
    given = describe(EVIDENCE)
    check_grounded(answer("EQ-3 rose from 90.4 to 245 C as oil fell to 31.0."), given)
    with pytest.raises(UngroundedError, match="312"):
        check_grounded(answer("EQ-3 reached 312 C."), given)


def test_a_made_up_number_gets_one_retry() -> None:
    model = FakeModel(answer("It reached 312 C."), answer("It reached 245.0 C."))
    result = asyncio.run(Advisor(model).diagnose(EVIDENCE))
    assert result.cause == "It reached 245.0 C."
    assert "312" in model.asked[1]


def test_a_second_made_up_number_is_an_error() -> None:
    model = FakeModel(answer("It reached 312 C."), answer("It reached 313 C."))
    with pytest.raises(UngroundedError):
        asyncio.run(Advisor(model).diagnose(EVIDENCE))
