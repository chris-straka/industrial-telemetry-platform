"""The HTTP side: one endpoint for the diagnostics worker."""

import logging

from fastapi import FastAPI, HTTPException

from .advisor import Advisor, Diagnosis, Evidence, model_from_env

log = logging.getLogger("uvicorn.error")
app = FastAPI(title="diagnosis-advisor")
advisor = Advisor(model_from_env())


@app.get("/health")
def health() -> dict[str, str]:
    return {"status": "ok"}


@app.post("/diagnose")
async def diagnose(evidence: Evidence) -> Diagnosis:
    try:
        return await advisor.diagnose(evidence)
    except Exception as error:
        # Any failure is the same to the worker: it writes its rule-based text instead.
        log.warning("No diagnosis for %s: %s", evidence.equipment_id, error)
        raise HTTPException(502, "no usable diagnosis") from error
