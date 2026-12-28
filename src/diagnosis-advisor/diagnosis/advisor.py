"""Explains one flagged reading, using only the evidence the worker sends."""

import os
import re
import statistics
from enum import StrEnum
from itertools import pairwise
from typing import Literal

from langchain_core.language_models import BaseChatModel
from langchain_core.messages import BaseMessage, HumanMessage, SystemMessage
from langchain_deepseek import ChatDeepSeek
from pydantic import BaseModel, ConfigDict, Field
from pydantic.alias_generators import to_camel


class Wire(BaseModel):
    """JSON as the .NET worker writes it."""

    model_config = ConfigDict(alias_generator=to_camel, populate_by_name=True)


class Reading(Wire):
    equipment_id: str
    seconds_before: float
    engine_temperature: float
    oil_pressure: float | None = None
    is_anomaly: bool = False


class Evidence(Wire):
    equipment_id: str
    engine_temperature: float
    oil_pressure: float | None = None
    detector_p_value: float | None = None
    # What the worker's own rules found, so both advisors start from the same statistics.
    pattern: str
    baseline_median: float | None = None
    robust_z: float | None = None
    recent: list[Reading] = Field(default_factory=list, max_length=50)
    fleet: list[Reading] = Field(default_factory=list, max_length=50)
    anomalies_last24_hours: int = 0


class Category(StrEnum):
    SENSOR_FAULT = "sensor_fault"
    COOLING = "cooling"
    LUBRICATION = "lubrication"
    SHARED_CAUSE = "shared_cause"
    STOPPED_OR_DETACHED = "stopped_or_detached"
    UNCLEAR = "unclear"


class Diagnosis(BaseModel):
    """The diagnosis of one flagged reading."""

    # First, so the model works it out before it commits. It is never shown to anyone.
    reasoning: str = Field(description="Your working: weigh each sign in turn, briefly.")
    category: Category = Field(description="The kind of fault the evidence best supports.")
    confidence: Literal["low", "medium", "high"]
    cause: str = Field(max_length=500, description="The most likely cause, in one sentence.")
    evidence: list[str] = Field(
        min_length=1,
        max_length=4,
        description="The facts that support it. Copy every number exactly as given.",
    )
    steps: list[str] = Field(
        min_length=3, max_length=3, description="What the operator should do, most urgent first."
    )


class UngroundedError(ValueError):
    """The answer cited a number that is not in the evidence."""


SYSTEM = """You are a reliability engineer for rotating equipment. A detector flagged one reading.
Work out the most likely cause from the evidence below and nothing else.

Use the first of these that fits:
- A temperature marked not physically possible: sensor_fault, whatever else is going on.
- Marked as too little history to judge: unclear, low confidence.
- Several other machines unusual at the same time point to something they share, such as the
  coolant supply, ambient heat, or power: shared_cause. One unusual machine does not.
- Oil pressure that fell before or with a temperature rise points to lubrication. Compare it with
  this machine's own earlier pressure. Steady pressure points to cooling instead.
- Temperature that rose over several readings in a row is a real change, not a probe: cooling if
  oil pressure is steady, lubrication if it is falling.
- A jump within one or two readings is faster than an engine heats up. If oil pressure is off too,
  two instruments agree and it is real: judge it by the oil. If only the temperature moved, it is
  either a loose probe or a real fault. Name the likelier one with low or medium confidence, and
  have the operator protect the machine first and then check with a second instrument.
- A sudden drop towards ambient means the machine stopped or the probe came off:
  stopped_or_detached.
- Earlier faults in the last 24 hours mean it keeps coming back: say so, and make a lasting repair
  one of the steps.

Lower your confidence when signs disagree. Never invent a reading, a part number, or a history.
Write plainly for the person on shift, as conclusions. Give 1 to 4 evidence lines and exactly 3
steps, each a single action."""

# Outside this the probe is broken, not the machine. Same bounds as ModelEngine.cs.
PHYSICAL_C = (-50, 400)
ENOUGH_HISTORY = 5
STEADY_RISES = 5


def describe(e: Evidence) -> str:
    """The evidence as the model reads it. Answers are checked against this same text."""

    def pressure(value: float | None) -> str:
        return "unknown" if value is None else f"{value:.1f}"

    def line(r: Reading, name: str = "") -> str:
        flag = " (flagged)" if r.is_anomaly else ""
        return (
            f"- {name}{r.seconds_before:.0f} s before: {r.engine_temperature:.1f} C, "
            f"oil {pressure(r.oil_pressure)}{flag}"
        )

    out = [
        (
            f"Machine {e.equipment_id} read {e.engine_temperature:.1f} C, "
            f"oil pressure {pressure(e.oil_pressure)}."
        ),
        f"Pattern found by the rules: {e.pattern}.",
    ]
    if e.baseline_median is not None and e.robust_z is not None:
        change = e.engine_temperature - e.baseline_median
        out.append(
            f"Its recent median is {e.baseline_median:.1f} C, so this is {change:+.1f} C away "
            f"(robust z {e.robust_z:.1f})."
        )
    if e.detector_p_value is not None:
        out.append(f"Detector p-value {e.detector_p_value:.4f}.")
    # Arithmetic is done here: models misread a drop from 46 to 28 as "steady at 28".
    low, high = PHYSICAL_C
    possible = low <= e.engine_temperature <= high
    out.append(f"That temperature is {'' if possible else 'not '}physically possible.")
    if len(e.recent) < ENOUGH_HISTORY:
        out.append("There is too little history to judge.")
    if e.recent:
        temperatures = [*(r.engine_temperature for r in e.recent), e.engine_temperature]
        rises = 0
        for before, after in pairwise(reversed(temperatures)):
            if after >= before:
                break
            rises += 1
        if rises >= STEADY_RISES:
            out.append(f"It has risen {rises} readings in a row.")
        last = e.recent[-1]
        jump = e.engine_temperature - last.engine_temperature
        out.append(
            f"Temperature change since the reading {last.seconds_before:.0f} s before: {jump:+.1f} C."
        )
    oils = [r.oil_pressure for r in e.recent if r.oil_pressure is not None]
    if oils and e.oil_pressure is not None:
        usual = statistics.median(oils)
        out.append(
            f"Oil pressure is {e.oil_pressure - usual:+.1f} from its recent median of {usual:.1f}, "
            f"and its earlier readings ran from {oils[0]:.1f} to {oils[-1]:.1f}."
        )
    out.append(f"Earlier faults on this machine in the last 24 hours: {e.anomalies_last24_hours}.")
    out.append(f"\nThis machine's {len(e.recent)} earlier readings, oldest first:")
    out += [line(r) for r in e.recent] or ["- none"]
    flagged = sum(r.is_anomaly for r in e.fleet)
    out.append(f"\nThe {len(e.fleet)} other machines, latest reading each, {flagged} flagged:")
    out += [line(r, f"{r.equipment_id}, ") for r in e.fleet] or ["- none reporting"]
    return "\n".join(out)


_NUMBER = re.compile(r"(?<![\w.])[-+]?\d+(?:\.\d+)?")


def check_grounded(answer: Diagnosis, given: str) -> None:
    """Rejects a cause or evidence line with a number the model was not given.

    Steps are left out: "wait 10 minutes" is advice, not a claim about the machine.
    """
    known = {abs(float(n)) for n in _NUMBER.findall(given)}
    known |= {float(round(n)) for n in known}
    claims = " ".join([answer.cause, *answer.evidence])
    unknown = [n for n in _NUMBER.findall(claims) if abs(float(n)) not in known]
    if unknown:
        raise UngroundedError(f"not in the evidence: {', '.join(unknown)}")


class Advisor:
    def __init__(self, model: BaseChatModel) -> None:
        self._chain = model.with_structured_output(Diagnosis, method="function_calling")

    async def diagnose(self, evidence: Evidence) -> Diagnosis:
        """One answer, with one chance to correct a made-up number or an incomplete reply.

        Raises when the second is no better, and the worker falls back to its rules.
        """
        given = describe(evidence)
        messages: list[BaseMessage] = [SystemMessage(SYSTEM), HumanMessage(given)]
        try:
            return await self._ask(messages, given)
        except ValueError as problem:  # Pydantic's ValidationError is one too.
            messages.append(
                HumanMessage(
                    f"Your last answer was rejected: {problem}\nAnswer again. Fill in every field "
                    "and use only numbers that appear in the evidence, exactly as written."
                )
            )
            return await self._ask(messages, given)

    async def _ask(self, messages: list[BaseMessage], given: str) -> Diagnosis:
        answer = Diagnosis.model_validate(await self._chain.ainvoke(messages))
        check_grounded(answer, given)
        return answer


def model_from_env() -> BaseChatModel:
    """DeepSeek, or any OpenAI-compatible server named by LLM_BASE_URL."""
    return ChatDeepSeek(
        model=os.environ.get("LLM_MODEL") or "deepseek-chat",
        api_base=os.environ.get("LLM_BASE_URL") or "https://api.deepseek.com",
        # A local proxy that adds its own key still needs something here.
        api_key=os.environ.get("LLM_API_KEY") or "not-set",
        temperature=0,
        timeout=15,
        max_retries=1,
        # Forced tool calls are not allowed while thinking, and an alert should not wait for it.
        extra_body={"thinking": {"type": "disabled"}},
    )
