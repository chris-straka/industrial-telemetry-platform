import type { TelemetryEvent } from '../models/telemetry';

export interface EquipmentSummary {
  equipmentId: string;
  count: number;
  lastTemperature: number;
  lastSequence: number;
  // Count forward jumps in event-time order. A lower sequence can mark a restart.
  gaps: number;
}

export function summarizeEquipment(events: TelemetryEvent[]): EquipmentSummary[] {
  const byEquipment = new Map<string, TelemetryEvent[]>();
  for (const event of events) {
    const group = byEquipment.get(event.EquipmentId);
    if (group) group.push(event);
    else byEquipment.set(event.EquipmentId, [event]);
  }

  const summaries: EquipmentSummary[] = [];
  for (const [equipmentId, readings] of byEquipment) {
    const ordered = readings.sort((a, b) =>
      Date.parse(a.OccurredAt) - Date.parse(b.OccurredAt) || a.SequenceNumber - b.SequenceNumber,
    );
    let gaps = 0;
    for (let i = 1; i < ordered.length; i++) {
      if (ordered[i].SequenceNumber - ordered[i - 1].SequenceNumber > 1) gaps++;
    }
    const last = ordered[ordered.length - 1];
    summaries.push({
      equipmentId,
      count: ordered.length,
      lastTemperature: last.EngineTemperature,
      lastSequence: last.SequenceNumber,
      gaps,
    });
  }

  summaries.sort((a, b) => a.equipmentId.localeCompare(b.equipmentId, 'en', { numeric: true }));
  return summaries;
}

// EQ-0 becomes "Site 1 engine". The daily report's display_name does the same.
export function equipmentName(equipmentId: string): string {
  const match = /^EQ-(\d+)$/.exec(equipmentId);
  return match ? `Site ${Number(match[1]) + 1} engine` : equipmentId;
}
