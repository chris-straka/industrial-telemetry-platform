import { TestBed } from '@angular/core/testing';
import { beforeEach, describe, expect, it } from 'vitest';

import { AlertsListComponent } from './alerts-list.component';
import type { TelemetryAlert } from '../../models/telemetry';

beforeEach(() => {
  TestBed.resetTestingModule();
  TestBed.configureTestingModule({ imports: [AlertsListComponent] });
});

function makeAlert(id: string, equipment = 'EQ-1'): TelemetryAlert {
  return {
    MessageId: id,
    EquipmentId: equipment,
    OccurredAt: '2026-09-04T00:00:00Z',
    EngineTemperature: 245,
    Diagnostics: 'spike suspected',
  };
}

describe('AlertsListComponent', () => {
  it('shows the empty state with no alerts', async () => {
    const fixture = TestBed.createComponent(AlertsListComponent);
    fixture.componentRef.setInput('alerts', []);
    fixture.detectChanges();
    await fixture.whenStable();
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('No alerts yet.');
  });

  it('keeps feed order and labels invalid probe values as faults', async () => {
    const fixture = TestBed.createComponent(AlertsListComponent);
    fixture.componentRef.setInput('alerts', [makeAlert('a'), { ...makeAlert('b', 'EQ-2'), EngineTemperature: -999 }]);
    fixture.detectChanges();
    await fixture.whenStable();
    const el = fixture.nativeElement as HTMLElement;
    const rows = el.querySelectorAll('article');
    expect(rows).toHaveLength(2);
    expect(rows[0].textContent).toContain('245.0 °C');
    expect(rows[1].textContent).toContain('Site 3 engine');
    expect(rows[1].textContent).toContain('Sensor fault');
    expect(rows[1].textContent).not.toContain('-999');
    expect(el.textContent).toContain('spike suspected');
  });
});
