import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, Input } from '@angular/core';
import { equipmentName } from '../../lib/equipment';
import { isPlausibleTemperature, type TelemetryAlert } from '../../models/telemetry';

/** Global anomaly feed. The equipment filter affects only the chart. */
@Component({
  selector: 'app-alerts-list',
  standalone: true,
  imports: [DatePipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h2>Recent alerts</h2>
    @for (alert of alerts; track alert.MessageId) {
      <article>
        <header>
          <strong>{{ name(alert.EquipmentId) }}</strong>
          @if (plausible(alert.EngineTemperature)) {
            <span>{{ alert.EngineTemperature.toFixed(1) }} °C</span>
          } @else {
            <span class="fault">Sensor fault</span>
          }
          <time [attr.datetime]="alert.OccurredAt">{{ alert.OccurredAt | date:'HH:mm:ss' }}</time>
        </header>
        <p>{{ alert.Diagnostics }}</p>
      </article>
    } @empty {
      <p class="empty">No alerts yet.</p>
    }
  `,
  styles: [`
    h2 { margin: 0 0 12px; font-size: 1rem; }
    article { padding: 16px 0; border-top: 1px solid #e2e8f0; overflow-wrap: anywhere; }
    header { display: flex; align-items: center; flex-wrap: wrap; gap: 8px; }
    span { padding: 3px 8px; font-size: 0.8rem; border-radius: 5px; color: #902408; background: #ffebe2; }
    .fault { color: #774700; background: #fff2cd; }
    time { margin-left: auto; font-size: 0.8rem; color: #526479; font-variant-numeric: tabular-nums; }
    p { font-size: 0.9rem; color: #384860; margin: 8px 0 0; line-height: 1.5; }
  `],
})
export class AlertsListComponent {
  @Input() alerts: TelemetryAlert[] = [];
  readonly plausible = isPlausibleTemperature;
  readonly name = equipmentName;
}
