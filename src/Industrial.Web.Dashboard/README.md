# Equipment telemetry dashboard

Angular 22 displays a live SignalR stream from the [Web API](../Industrial.Web.Api/Program.cs). The [platform demo](../../README.md#outage-demo) starts both services. To work on the UI separately, use Node 24 and provide the API origin when it runs on another port.

```sh
npm ci
VITE_API_URL=http://localhost:5090 npm run dev
```

Open [localhost:5173](http://localhost:5173). The build and dev scripts write the API origin to `assets/app-config.json`. An empty origin uses the page origin. Both application and tests use zoneless change detection.

## Reading the dashboard

- The chart shows up to 200 recent events across all machines, sorted by sensor time within each series. Out-of-range temperatures break the line. Filtering the fleet table does not suppress alerts.
- The table shows readings and sequence jumps in the visible time window. A restart can reset the sequence. A gap alone cannot locate the loss.
- The ten most recent alerts appear in delivery order, newest first. Recent ID windows suppress replays independently for readings and alerts.
- The connection retries startup and reconnects with capped backoff. The status turns stale when connected without readings or alerts for more than ten seconds. Reconnecting does not fetch history.

## Checks

```sh
npm run lint
npm test
npm run build
```

The production build goes to `dist/browser`. For a manual smoke test, use the same API origin for `npm run build`, serve that directory with `python3 -m http.server 5173 --bind 127.0.0.1 --directory dist/browser` and check the live status, equipment toggles and alert feed. Stop the dev server first.
