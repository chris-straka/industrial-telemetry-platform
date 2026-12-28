import { ChangeDetectionStrategy, Component, Input, computed, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { equipmentName } from '../../lib/equipment';
import { isPlausibleTemperature, type TelemetryEvent } from '../../models/telemetry';

export interface ChartSeries {
  equipmentId: string;
  /** [event-time millis, temperature] pairs in event-time order. */
  points: Array<[number, number]>;
}

/** One series per machine. A single series over a mixed feed draws a line that
 * jumps between devices, which looks like noise the sensors never produced. */
export function groupSeries(data: TelemetryEvent[]): ChartSeries[] {
  const byEquipment = new Map<string, Array<[number, number]>>();
  for (const reading of data) {
    const points = byEquipment.get(reading.EquipmentId) ?? [];
    points.push([Date.parse(reading.OccurredAt), reading.EngineTemperature]);
    byEquipment.set(reading.EquipmentId, points);
  }
  return [...byEquipment.entries()].map(([equipmentId, points]) => ({
    equipmentId,
    points: points.sort(([a], [b]) => a - b),
  }));
}

const WIDTH = 640;
const HEIGHT = 240;
const PAD = 28;

export interface ChartGeometry {
  paths: Array<{ equipmentId: string; d: string; color: string }>;
  start: number;
  end: number;
  faults: number;
  minTemp: number;
  maxTemp: number;
}

const PALETTE = ['#0066cc', '#b65614', '#068576', '#8045c4', '#b72f66', '#497f19'];

// Color belongs to the machine. Hiding one series must leave the others unchanged.
function seriesColor(id: string): string {
  let hash = 0;
  for (const char of id) hash = (Math.imul(hash, 31) + char.charCodeAt(0)) >>> 0;
  return PALETTE[hash % PALETTE.length];
}

/** Scales grouped series into SVG path data against event time, so readings
 * drained after an outage land where they happened rather than bunching up
 * at the moment the buffer flushed. Exported for unit tests. */
export function layoutChart(series: ChartSeries[]): ChartGeometry | null {
  const all = series.flatMap((s) => s.points);
  const times = all.map(([t]) => t);
  const temps = all.map(([, y]) => y).filter(isPlausibleTemperature);
  if (!temps.length) return null;
  const start = Math.min(...times);
  const end = Math.max(...times);
  const min = Math.min(...temps);
  const max = Math.max(...temps);
  const x = (t: number) =>
    start === end ? WIDTH / 2 : PAD + ((t - start) / (end - start)) * (WIDTH - 2 * PAD);
  const y = (v: number) =>
    min === max ? HEIGHT / 2 : HEIGHT - PAD - ((v - min) / (max - min)) * (HEIGHT - 2 * PAD);
  const paths = series.map(({ equipmentId, points }) => {
    // A disconnected probe breaks the line. Joining its neighbors would imply a measurement.
    const commands: string[] = [];
    let move = true;
    for (const [t, v] of points) {
      if (!isPlausibleTemperature(v)) {
        move = true;
        continue;
      }
      const point = `${x(t).toFixed(1)},${y(v).toFixed(1)}`;
      // A zero-length initial stroke with round caps leaves an isolated sample visible.
      commands.push(move ? `M${point}l0,0` : `L${point}`);
      move = false;
    }
    return { equipmentId, color: seriesColor(equipmentId), d: commands.join(' ') };
  });
  return { paths, minTemp: min, maxTemp: max, start, end, faults: all.length - temps.length };
}

@Component({
  selector: 'app-telemetry-chart',
  standalone: true,
  imports: [DatePipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (geometry(); as chart) {
      <figure class="chart">
        <figcaption>Engine temperature <span>°C</span></figcaption>
        <svg viewBox="0 0 640 240" role="img" aria-label="Engine temperature by event time">
          @for (p of chart.paths; track p.equipmentId) {
            <path [attr.d]="p.d" fill="none" [attr.stroke]="p.color" stroke-width="2.3" stroke-linecap="round" />
          }
        </svg>
        <div class="axis">
          <time>{{ chart.start | date:'HH:mm:ss' }}</time>
          <span>{{ chart.minTemp.toFixed(1) }} – {{ chart.maxTemp.toFixed(1) }} °C</span>
          <time>{{ chart.end | date:'HH:mm:ss' }}</time>
        </div>
        <ul class="legend">
          @for (p of chart.paths; track p.equipmentId) {
            <li><span class="swatch" [style.background]="p.color"></span>{{ name(p.equipmentId) }}</li>
          }
        </ul>
        @if (chart.faults) {
          <p class="range">{{ chart.faults }} out-of-range {{ chart.faults === 1 ? 'reading' : 'readings' }} excluded from the scale.</p>
        }
      </figure>
    } @else {
      <p class="empty">{{ dataSignal().length ? 'All visible readings are outside sensor range.' : 'Waiting for telemetry…' }}</p>
    }
  `,
  styles: [
    `
      .chart {
        margin: 0;
      }
      figcaption {
        font-weight: 600;
        margin-bottom: 8px;
      }
      .axis { display: flex; justify-content: space-between; color: #526479; font-size: 0.8rem; }
      figcaption span { font-weight: 400; color: #526479; }
      svg {
        width: 100%;
        height: auto;
        background: repeating-linear-gradient(#f6f8fb 0 19.5%, #e5ebf3 19.5% 20%);
        border-radius: 8px;
      }
      .legend {
        display: flex;
        flex-wrap: wrap;
        gap: 12px;
        list-style: none;
        margin: 8px 0 0;
        padding: 0;
        font-size: 0.85rem;
      }
      .swatch {
        display: inline-block;
        width: 12px;
        height: 12px;
        border-radius: 3px;
        margin-right: 4px;
      }
      .range {
        font-size: 0.8rem;
        opacity: 0.75;
        margin: 4px 0 0;
      }
    `,
  ],
})
export class TelemetryChartComponent {
  readonly name = equipmentName;
  readonly dataSignal = signal<TelemetryEvent[]>([]);

  @Input()
  set data(value: TelemetryEvent[]) {
    this.dataSignal.set(value);
  }

  readonly geometry = computed(() => layoutChart(groupSeries(this.dataSignal())));
}
