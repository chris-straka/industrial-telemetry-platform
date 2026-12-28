FROM ghcr.io/astral-sh/uv:python3.13-bookworm-slim
WORKDIR /app
COPY pyproject.toml uv.lock ./
RUN uv sync --frozen --no-dev
COPY report ./report
USER nobody
ENTRYPOINT [".venv/bin/python", "-m", "report"]
CMD ["schedule"]
