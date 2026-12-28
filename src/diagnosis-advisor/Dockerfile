FROM ghcr.io/astral-sh/uv:python3.13-bookworm-slim
WORKDIR /app
COPY pyproject.toml uv.lock ./
RUN uv sync --frozen --no-dev
COPY diagnosis ./diagnosis
USER nobody
EXPOSE 8090
CMD [".venv/bin/uvicorn", "diagnosis.app:app", "--host", "0.0.0.0", "--port", "8090"]
